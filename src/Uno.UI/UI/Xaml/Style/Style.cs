#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.DataBinding;

namespace Microsoft.UI.Xaml
{
	[Markup.ContentProperty(Name = "Setters")]
	public partial class Style : IMultiParentShareableDependencyObject
	{
		private static Logger _logger = typeof(Style).Log();

		public delegate Style StyleProviderHandler();

		private readonly static Dictionary<Type, StyleProviderHandler> _lookup = new(Uno.Core.Comparison.FastTypeComparer.Default);
		private readonly static Dictionary<Type, Style> _defaultStyleCache = new(Uno.Core.Comparison.FastTypeComparer.Default);

		// Both Generic.xaml caches also hold misses, and are dropped when a dictionary gets registered.
		private readonly static Dictionary<Assembly, ResourceDictionary?> _genericXamlStylesCache = new();
		private readonly static Dictionary<Type, Style?> _genericXamlStyleCache = new(Uno.Core.Comparison.FastTypeComparer.Default);
		private static int _genericXamlCachesVersion;

		/// <summary>
		/// Removes entries from the style caches whose Type key belongs to a non-default ALC.
		/// These caches rebuild on demand, so the sweep may safely cover ALL non-default contexts.
		/// </summary>
		internal static void ClearCachesForNonDefaultAlc()
		{
			var removed = Uno.UI.Helpers.AlcCacheSweep.RemoveNonDefaultAlcEntries(_lookup)
				+ Uno.UI.Helpers.AlcCacheSweep.RemoveNonDefaultAlcEntries(_defaultStyleCache)
				+ Uno.UI.Helpers.AlcCacheSweep.RemoveNonDefaultAlcEntries(_genericXamlStyleCache);

			var nonDefaultAlcAssemblies = _genericXamlStylesCache.Keys
				.Where(assembly => AssemblyLoadContext.GetLoadContext(assembly) is { } alc && alc != AssemblyLoadContext.Default)
				.ToArray();

			foreach (var assembly in nonDefaultAlcAssemblies)
			{
				_genericXamlStylesCache.Remove(assembly);
				removed++;
			}

			if (removed > 0 && _logger.IsEnabled(LogLevel.Debug))
			{
				_logger.Debug($"[ALC-CLEANUP] Style caches: removed {removed} non-default-ALC entrie(s).");
			}
		}

		/// <summary>
		/// The xaml scope in force at the time the Style was created.
		/// </summary>
		private readonly XamlScope _xamlScope;
		private Dictionary<object, DeclaredSetter>? _settersMap;
		private DeclaredSetter[]? _flattenedSetters;

		/// <summary>
		/// A setter of the flattened hierarchy, with the style that declares it.
		/// </summary>
		private readonly struct DeclaredSetter(SetterBase setter, Style owner)
		{
			public SetterBase Setter { get; } = setter;

			public Style Owner { get; } = owner;
		}

		public Style()
		{
			_xamlScope = ResourceResolver.CurrentScope;
		}

		public Style(Type targetType) : this()
		{
			if (targetType == null)
			{
				throw new ArgumentNullException(nameof(targetType));
			}

			TargetType = targetType;
		}

		public Type? TargetType { get; set; }

		public Style? BasedOn { get; set; }

		public SetterBaseCollection Setters { get; } = new SetterBaseCollection();

		public bool IsSealed
		{
			get; private set;
		}

		public void Seal()
		{
			IsSealed = true;
			Setters.Seal();

			BasedOn?.Seal();
		}

		private bool TryGetAdjustedSetter(DependencyPropertyValuePrecedences baseValueSource, DependencyObject dependencyObject, SetterBase originalSetter, out DeclaredSetter adjustedSetter)
		{
			if (originalSetter is not Setter { Property: { } property })
			{
				adjustedSetter = default;
				return false;
			}

			// Replicates CDependencyObject::InvalidateProperty from WinUI
			if (property == Control.TemplateProperty)
			{
				var oldBaseValueSource = dependencyObject.GetBaseValueSource(property);
				// Uno docs: In WinUI code, this condition is `baseValueSource < oldBaseValueSource`
				// In Uno, we use >= instead because our precedence enum is opposite order of WinUI's one.
				if (baseValueSource >= oldBaseValueSource)
				{
					adjustedSetter = default;
					return false;
				}
			}

			// On WinUI, when default style is applied and there is an explicit
			// style that contains a setter for the same DP, the value from that explicit style is used.
			// Note that having two different precedences isn't sufficient to handle this case.
			// The setter application could be throwing an exception, and in this case we don't
			// want the value from the default style to take effect.
			// This bit of code isn't ported from WinUI, but is the equivalent of the following call chain:
			// OnStyleChanged -> InvalidateProperty -> UpdateEffectiveValue -> EvaluateEffectiveValue -> EvaluateBaseValue -> GetValueFromSetter
			// In DependencyObject::EvaluateBaseValue (DependencyObject.cpp file), the value is updated to that returned from GetValueFromStyle
			// Then, baseValueSource is updated from BaseValueSourceBuiltInStyle to BaseValueSourceStyle
			// The OverrideLocalPrecedence call below is the equivalent of the baseValueSource update.
			if (baseValueSource == DependencyPropertyValuePrecedences.BuiltInStyle &&
				dependencyObject is FrameworkElement fe &&
				fe.GetActiveStyle() is { } activeStyle &&
				// Make sure to only consider active style if it was explicit.
				fe.Style == activeStyle &&
				activeStyle != this &&
				activeStyle.EnsureSetterMap().TryGetValue(property, out var setter))
			{
				adjustedSetter = setter;
				return true;
			}

			adjustedSetter = default;
			return false;
		}

		/// <summary>
		/// Applies a setter in the XAML scope of the style that declares it, so its resource keys resolve where that style
		/// is declared (as WinUI resolves them when it parses the style), not in the scope of the style applying it:
		/// an explicit style's setter applied by the built-in style, or a BasedOn style's setter from another dictionary.
		/// </summary>
		private void ApplySetter(in DeclaredSetter declared, DependencyObject o)
		{
			if (declared.Owner == this)
			{
				declared.Setter.ApplyTo(o);
				return;
			}

			ResourceResolver.PushNewScope(declared.Owner._xamlScope);
			try
			{
				declared.Setter.ApplyTo(o);
			}
			finally
			{
				ResourceResolver.PopScope();
			}
		}

		internal void ApplyTo(DependencyObject o, DependencyPropertyValuePrecedences precedence)
		{
			if (o == null)
			{
				this.Log().Warn("Style.ApplyTo - Applied to null object - Skipping");
				return;
			}

			Debug.Assert(precedence is DependencyPropertyValuePrecedences.BuiltInStyle or DependencyPropertyValuePrecedences.Style);

			IDisposable? localPrecedenceDisposable = null;

			EnsureSetterMap();

			try
			{
				/// <remarks>
				/// This method runs in a separate method in order to workaround for the following issue:
				/// https://github.com/dotnet/runtime/issues/111281
				/// which prevents AOT on WebAssembly when try/catch/finally are found in the same method.
				/// </remarks>
				IDisposable? InnerApplyTo(DependencyObject o, DependencyPropertyValuePrecedences precedence)
				{
					IDisposable? localPrecedenceDisposable;
					ResourceResolver.PushNewScope(_xamlScope);
					localPrecedenceDisposable = DependencyObjectExtensions.OverrideLocalPrecedence(o, precedence);

					if (_flattenedSetters != null)
					{
						for (var i = 0; i < _flattenedSetters.Length; i++)
						{
							try
							{
								if (TryGetAdjustedSetter(precedence, o, _flattenedSetters[i].Setter, out var adjustedSetter))
								{
									using (o.OverrideLocalPrecedence(DependencyPropertyValuePrecedences.Style))
									{
										ApplySetter(adjustedSetter, o);
									}
								}
								else
								{
									ApplySetter(_flattenedSetters[i], o);
								}
							}
							catch (Exception ex)
							{
								// This empty catch is to keep parity with WinUI's IGNOREHR in
								// https://github.com/microsoft/microsoft-ui-xaml/blob/93742a178db8f625ba9299f62c21f656e0b195ad/dxaml/xcp/core/core/elements/framework.cpp#L790
								if (this.Log().IsEnabled(LogLevel.Debug))
								{
									this.Log().LogDebug($"An exception occurred while applying style setter. {ex}");
								}
							}
						}
					}

					localPrecedenceDisposable?.Dispose();
					localPrecedenceDisposable = null;

					// Check tree for resource binding values, since some Setters may have set ThemeResource-backed values
					(o as DependencyObject)!.UpdateResourceBindings(ResourceUpdateReason.ResolvedOnLoading);
					return localPrecedenceDisposable;
				}

				localPrecedenceDisposable = InnerApplyTo(o, precedence);
			}
			finally
			{
				localPrecedenceDisposable?.Dispose();
				ResourceResolver.PopScope();
			}
		}

		/// <summary>
		/// Clear properties from the current Style that are not set by the incoming Style. (The remaining properties will be overwritten
		/// when the incoming Style is applied.)
		/// </summary>
		internal void ClearInvalidProperties(DependencyObject dependencyObject, Style incomingStyle, DependencyPropertyValuePrecedences precedence)
		{
			var oldSetters = EnsureSetterMap();
			var newSetters = incomingStyle?.EnsureSetterMap();
			foreach (var kvp in oldSetters)
			{
				if (kvp.Key is DependencyProperty dp)
				{
					if (newSetters == null || !newSetters.ContainsKey(dp))
					{
						DependencyObjectExtensions.ClearValue(dependencyObject, dp, precedence);
					}
				}
			}
		}

		internal bool TryGetPropertyValue(DependencyProperty dp, DependencyObject target, out object? value)
		{
			if (EnsureSetterMap().TryGetValue(dp, out var declared) && TryGetSetterValue(declared, target, out value) && value != DependencyProperty.UnsetValue)
			{
				return true;
			}

			value = null;
			return false;
		}

		/// <summary>
		/// Reads a setter's value as applying it to <paramref name="target"/> resolves it.
		/// </summary>
		/// <remarks>
		/// A {ThemeResource} setter's value comes from the target's tree once applied (the resource bindings walk that
		/// <see cref="ApplyTo"/> ends with, as WinUI resolves it), so it is read the same way. Anything else is read in
		/// the declaring style's scope, which is always pushed: the ambient scope of a read is not the declaring one, even
		/// when the setter is this style's own.
		/// </remarks>
		private static bool TryGetSetterValue(in DeclaredSetter declared, DependencyObject target, out object? value)
		{
			if (declared.Setter is Setter { ThemeResourceKey: { } key, Property: { } property } setter
				&& (setter.ResourceBindingUpdateReason & ResourceUpdateReason.ThemeResource) != 0
				&& target is FrameworkElement element
				&& ResourceResolver.TryElementTreeRetrieval(key, setter.ThemeResourceContext, element, out var resolved))
			{
				value = BindingPropertyHelper.Convert(property.Type, resolved);
				return true;
			}

			ResourceResolver.PushNewScope(declared.Owner._xamlScope);
			try
			{
				return declared.Setter.TryGetSetterValue(out value);
			}
			finally
			{
				ResourceResolver.PopScope();
			}
		}

		/// <summary>
		/// Creates a flattened list of setter methods for the whole hierarchy of
		/// styles.
		/// </summary>
		private Dictionary<object, DeclaredSetter> EnsureSetterMap()
		{
			if (_settersMap == null)
			{
				_settersMap = new Dictionary<object, DeclaredSetter>();

				EnumerateSetters(this, _settersMap);

				_flattenedSetters = _settersMap.Values.ToArray();
			}

			return _settersMap;
		}

		/// <summary>
		/// Enumerates all the styles for the complete hierarchy.
		/// </summary>
		private static void EnumerateSetters(Style style, Dictionary<object, DeclaredSetter> map)
		{
			style.Seal();

			if (style.BasedOn != null)
			{
				EnumerateSetters(style.BasedOn, map);
			}

			if (style.Setters != null)
			{
				for (var i = 0; i < style.Setters.Count; i++)
				{
					var setter = style.Setters[i];

					if (setter is Setter s)
					{
						if (s.Property == null)
						{
							throw new InvalidOperationException("Property must be set on Setter used in Style"); // TODO: We should also support Setter.Target inside Style https://docs.microsoft.com/en-us/uwp/api/windows.ui.xaml.setter#remarks
						}
						map[s.Property] = new(setter, style);
					}
				}
			}
		}

		/// <summary>
		///  Register lazy default style provider for the nominated type.
		/// </summary>
		/// <param name="type">The type to which the style applies</param>
		/// <param name="dictionaryProvider">Provides the dictionary in which the style is defined.</param>
		/// <remarks>This is an Uno-specific method, normally only called from Xaml-generated code.</remarks>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void RegisterDefaultStyleForType(Type type, IXamlResourceDictionaryProvider dictionaryProvider)
		{
			_lookup[type] = ProvideStyle;

			Style ProvideStyle()
			{
				var styleSource = dictionaryProvider.GetResourceDictionary();
				if (styleSource.TryGetValue(type, out var style, shouldCheckSystem: false))
				{
					return (Style)style;
				}

				throw new InvalidOperationException($"{styleSource} was registered as style provider for {type} but doesn't contain matching style.");
			}
		}

		/// <summary>
		/// Binary-compat shim for XAML-generated code in libraries compiled before the native-style
		/// registry was removed; native registrations are ignored.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void RegisterDefaultStyleForType(Type type, IXamlResourceDictionaryProvider dictionaryProvider, bool isNative)
		{
			if (!isNative)
			{
				RegisterDefaultStyleForType(type, dictionaryProvider);
			}
		}

		/// <summary>
		/// Returns the default Style for given type.
		/// </summary>
		internal static Style? GetDefaultStyleForType(Type type) => GetDefaultStyleForType(type, null);

		internal static Style? GetDefaultStyleForInstance(FrameworkElement instance, Type type) => GetDefaultStyleForType(type, instance);

		private static Style? GetDefaultStyleForType(Type type, FrameworkElement? instance)
		{
			if (type == null)
			{
				return null;
			}

			if (!_defaultStyleCache.TryGetValue(type, out Style? style))
			{
				if (_lookup.TryGetValue(type, out var styleProvider))
				{
					style = styleProvider();

					_defaultStyleCache[type] = style;

					_lookup.Remove(type); // The lookup won't be used again now that the style itself is cached
				}
			}

			if (style is null)
			{
				// As in StyleCache::GetStyles (DefaultStyles.cpp), a resolved DefaultStyleResourceUri ends the search,
				// so it is checked ahead of the per-type Generic.xaml cache.
				style = TryGetStylesFromResourceUri(instance, out var uriStyles)
					? ResolveStyle(type, uriStyles)
					: GetGenericXamlStyle(type);
			}

			if (_logger.IsEnabled(LogLevel.Debug))
			{
				if (style != null)
				{
					_logger.LogDebug($"Returning default style {style} for type {type}");
				}
				else
				{
					_logger.LogDebug($"No default style found for type {type}");
				}
			}

			return style;
		}

		private static Style? ResolveStyle(Type type, ResourceDictionary? styles)
			=> styles is not null && styles.TryGetValue(type, out var value, shouldCheckSystem: false) ? value as Style : null;

		private static bool TryGetStylesFromResourceUri(FrameworkElement? instance, [NotNullWhen(true)] out ResourceDictionary? styles)
		{
			styles = null;

			if (instance is not Control { DefaultStyleResourceUri: { } defaultStyleResourceUri })
			{
				return false;
			}

			if (ResourceResolver.TryRetrieveDictionaryForSource(defaultStyleResourceUri, out styles))
			{
				return true;
			}

			// WinUI fails with AG_E_RUNTIME_STYLE_DEFAULTSTYLERESOURCEURI_NOT_FOUND here, Uno keeps looking in Generic.xaml.
			if (_logger.IsEnabled(LogLevel.Debug))
			{
				_logger.LogDebug($"DefaultStyleResourceUri '{defaultStyleResourceUri}' of {instance.GetType()} doesn't match any registered ResourceDictionary");
			}

			return false;
		}

		/// <summary>
		/// Gets the default style from the Themes/Generic.xaml of the type's library, falling back to the app's own Themes/Generic.xaml.
		/// </summary>
		/// <remarks>Port of the library and app-styles steps of StyleCache::GetStyles (DefaultStyles.cpp).</remarks>
		private static Style? GetGenericXamlStyle(Type type)
		{
			var assembly = type.Assembly;

			// Framework types only get styles from the framework styles.
			if (assembly == typeof(Style).Assembly)
			{
				return null;
			}

			// Unlike WinUI, dictionaries can be registered after the first lookup, which can turn a cached miss into a hit.
			var version = ResourceResolver.RegisteredDictionariesVersion;
			if (_genericXamlCachesVersion != version)
			{
				_genericXamlStylesCache.Clear();
				_genericXamlStyleCache.Clear();
				_genericXamlCachesVersion = version;
			}

			if (!_genericXamlStyleCache.TryGetValue(type, out var style))
			{
				if (!_genericXamlStylesCache.TryGetValue(assembly, out var styles))
				{
					_genericXamlStylesCache[assembly] = styles = FindGenericXamlStyles(assembly);
				}

				_genericXamlStyleCache[type] = style = ResolveStyle(type, styles);
			}

			return style;
		}

		private static ResourceDictionary? FindGenericXamlStyles(Assembly assembly)
		{
			// A type from a secondary ALC only gets the dictionaries registered from that ALC, never the host app's.
			var alc = AssemblyLoadContext.GetLoadContext(assembly);

			// look for generic.xaml in the resource map associated with the assembly name
			if (!ResourceResolver.TryRetrieveDictionaryForSource($"ms-appx:///{assembly.GetName().Name}/Themes/Generic.xaml", alc, out var styles))
			{
				// last resort: fall back to app styles
				ResourceResolver.TryRetrieveDictionaryForSource("ms-appx:///Themes/Generic.xaml", alc, out styles);
			}

			return styles;
		}
	}
}
