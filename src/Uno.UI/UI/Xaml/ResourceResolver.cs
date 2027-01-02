using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

using Uno.Diagnostics.Eventing;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.UI.DataBinding;
using Uno.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Resources;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Loader;
using Windows.UI;
using Uno.UI.Xaml.Core;

namespace Uno.UI
{
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static partial class ResourceResolver
	{
		/// <summary>
		/// The ambient ALC context for resource resolution. Set during App.xaml initialization
		/// to ensure that resource dictionary lookups (including fallback paths like
		/// <see cref="RetrieveDictionaryForSource(string, string)"/>) can find resources
		/// registered in the correct ALC-scoped registry.
		/// </summary>
		[ThreadStatic]
		private static AssemblyLoadContext _currentResolutionAlc;

		/// <summary>
		/// Gets the current ambient ALC context for resource resolution.
		/// </summary>
		internal static AssemblyLoadContext CurrentResolutionAlc => _currentResolutionAlc;

		/// <summary>
		/// The master system resources dictionary.
		/// </summary>
		private static ResourceDictionary MasterDictionary =>
			Uno.UI.GlobalStaticResources.MasterDictionary;

		private static readonly Dictionary<string, Func<ResourceDictionary>> _registeredDictionariesByUri = new(StringComparer.OrdinalIgnoreCase);

		/// <summary>
		/// Initializers of library assemblies whose XAML resources (default styles and ms-appx dictionaries) are
		/// registered on first use instead of at startup, keyed by assembly name. See <see cref="RegisterLazyAssemblyInitializer"/>.
		/// </summary>
		private static readonly Dictionary<string, Action> _pendingAssemblyInitializers = new(StringComparer.Ordinal);
		private static readonly Dictionary<string, ResourceDictionary> _registeredDictionariesByAssembly = new(StringComparer.Ordinal);
		/// <summary>
		/// This is used by hot reload (since converting the file path to a Source is impractical at runtime).
		/// </summary>
		private static readonly Dictionary<string, Func<ResourceDictionary>> _registeredDictionariesByFilepath = new Dictionary<string, Func<ResourceDictionary>>(StringComparer.OrdinalIgnoreCase);

		/// <summary>
		/// ALC-scoped resource dictionary registrations. Used to isolate resource dictionaries
		/// loaded from secondary AssemblyLoadContexts from those in the default ALC.
		/// </summary>
		private static readonly ConditionalWeakTable<System.Runtime.Loader.AssemblyLoadContext, Dictionary<string, Func<ResourceDictionary>>>
			_registeredDictionariesByUriByAlc = [];
		private static readonly ConditionalWeakTable<ResourceDictionary, HighContrastResourceState>
			_highContrastResourceStates = [];

		/// <summary>
		/// <see cref="ConditionalWeakTable{TKey, TValue}"/> exposes no count. This one only drops on an explicit
		/// removal, so entries lost to GC keep it above zero and just cost a no-op restore walk.
		/// </summary>
		private static int _highContrastResourceStateCount;

		private static readonly object _alcDictionariesLock = new();

		private static int _assemblyRef = -1;

		public static class TraceProvider
		{
			public readonly static Guid Id = Guid.Parse("{15E13473-560E-4601-86FF-C9E1EDB73701}");

			public const int InitGenericXamlStart = 1;
			public const int InitGenericXamlStop = 2;
		}

		private readonly static IEventProvider _trace = Tracing.Get(TraceProvider.Id);

		private static readonly Logger _log = typeof(ResourceResolver).Log();

		private static readonly HashSet<string> _typeMismatchWarnedKeys = new();

		private static readonly Stack<XamlScope> _scopeStack;

		/// <summary>
		/// The current xaml scope for resource resolution.
		/// </summary>
		internal static XamlScope CurrentScope => _scopeStack.Peek();

		static ResourceResolver()
		{
			_scopeStack = new Stack<XamlScope>();
			_scopeStack.Push(XamlScope.Create()); //There should always be a base-level scope (this will be used when no template is being resolved)
		}

		/// <summary>
		/// Performs a one-time, typed resolution of a named resource, using Application.Resources.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static T ResolveResourceStatic<T>(object key, object context = null)
		{
			if (TryStaticRetrieval(new SpecializedResourceDictionary.ResourceKey(key), context, out var value) && value is T tValue)
			{
				return tValue;
			}

			return default(T);
		}

		/// <summary>
		/// Performs a one-time, typed resolution of a named resource, using Application.Resources.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static object ResolveResourceStatic(
			object key,
			Type type,
			object context = null)
		{
			if (TryStaticRetrieval(new SpecializedResourceDictionary.ResourceKey(key), context, out var value))
			{
				if (value.GetType().Is(type))
				{
					return value;
				}
				else
				{
					var convertedValue = BindingPropertyHelper.Convert(type, value);
					if (convertedValue is null && _log.IsEnabled(LogLevel.Warning))
					{
						_log.LogWarning($"Unable to convert value '{value}' of type '{value.GetType()}' to type '{type}'");
					}

					return convertedValue;
				}
			}

			// Binding converters are only looked up here. Other callers may retry later, e.g. when a Setter is applied.
			if (type == typeof(IValueConverter))
			{
				ThrowIfUnresolvedResourceIsFatal(key);
			}

			return null;
		}

		/// <summary>
		/// Throws for a missing resource that nothing retries later, when <see cref="FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource"/> is set.
		/// </summary>
		internal static void ThrowIfUnresolvedResourceIsFatal(object key)
		{
			if (FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource)
			{
				throw CreateUnresolvedResourceException($"Cannot find a Resource with the Name/Key {key}");
			}
		}

		/// <summary>
		/// WinUI surfaces AG_E_PARSER_FAILED_RESOURCE_FIND as a XamlParseException with E_XAMLPARSEFAILED.
		/// </summary>
		internal static Microsoft.UI.Xaml.Markup.XamlParseException CreateUnresolvedResourceException(string message)
		{
			const int E_XAMLPARSEFAILED = unchecked((int)0x802B000A);
			return new(message) { HResult = E_XAMLPARSEFAILED };
		}

		/// <summary>
		/// Performs a one-time resolution of a named resource, using Application.Resources.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
		internal static bool ResolveResourceStatic(object key, out object value, object context = null)
			=> TryStaticRetrieval(new SpecializedResourceDictionary.ResourceKey(key), context, out value);

		/// <summary>
		/// Sets the default symbols font, assuming that the GlobalStaticResources have been initialized.
		/// </summary>
		/// <remarks>
		/// This method is needed to search for the resource dictionary containing the appropriate resources
		/// as the Application.Resources dictionary may change in structure based on how many resource dictionaries
		/// are included.
		/// </remarks>
		internal static void SetSymbolsFontFamily()
		{
			// We assume here that we only have one dictionary with theme resources for performance reasons
			if (FindSymbolFontFamilyDictionary() is { } genericDictionary)
			{
				var symbolsFontFamily = new FontFamily(global::Uno.UI.FeatureConfiguration.Font.SymbolsFont);

				var themes = new[] { "Default", "Light", "HighContrast" };

				foreach (var theme in themes)
				{
					if (genericDictionary.ThemeDictionaries.TryGetValue(theme, out var dictionary) && dictionary is ResourceDictionary themeDictionary)
					{
						themeDictionary["SymbolThemeFontFamily"] = symbolsFontFamily;
					}
					else
					{
						Debug.Fail($"Unable to find the {theme} theme dictionary to override font asset");
					}
				}
			}
			else
			{
				Debug.Fail("Unable to find theme dictionary to override font asset");
			}
		}

		private static ResourceDictionary FindSymbolFontFamilyDictionary()
		{
			// For loop to reduce allocations
			for (var mergedIndex = 0; mergedIndex < MasterDictionary.MergedDictionaries.Count; mergedIndex++)
			{
				var merged = MasterDictionary.MergedDictionaries[mergedIndex];

				foreach (var theme in merged.ThemeDictionaries)
				{
					if (theme.Value is ResourceDictionary themeDictionary && themeDictionary.ContainsKey("SymbolThemeFontFamily"))
					{
						return merged;
					}
				}
			}

			return null;
		}

#if false
		// disabled because of https://github.com/mono/mono/issues/20195
		/// <summary>
		/// Retrieve a resource from top-level resources (Application-level and system level).
		/// </summary>
		/// <typeparam name="T">The expected resource type</typeparam>
		/// <param name="key">The resource key to search for</param>
		/// <param name="fallbackValue">Fallback value to use if no resource is found</param>
		/// <returns>The resource, is one of the given key and type is found, else <paramref name="fallbackValue"/></returns>
		/// <remarks>
		/// Use <see cref="ResolveTopLevelResource{T}(object, T)"/> when user-defined Application-level values should be considered (most
		/// of the time), use <see cref="GetSystemResource{T}(object)"/> if they shouldn't
		/// </remarks>
		internal static T ResolveTopLevelResource<T>(object key, T fallbackValue = default)
		{
			if (TryTopLevelRetrieval(key, context: null, out var value) && value is T tValue)
			{
				return tValue;
			}

			return fallbackValue;
		}
#endif

		/// <summary>
		/// Retrieve a resource from top-level resources (Application-level and system level).
		/// </summary>
		/// <typeparam name="T">The expected resource type</typeparam>
		/// <param name="key">The resource key to search for</param>
		/// <param name="fallbackValue">Fallback value to use if no resource is found</param>
		/// <returns>The resource, is one of the given key and type is found, else <paramref name="fallbackValue"/></returns>
		/// <remarks>
		/// Use <see cref="ResolveTopLevelResource{T}(object, T)"/> when user-defined Application-level values should be considered (most
		/// of the time), use <see cref="GetSystemResource{T}(object)"/> if they shouldn't
		/// </remarks>
		internal static double ResolveTopLevelResourceDouble(SpecializedResourceDictionary.ResourceKey key, double fallbackValue = default)
		{
			if (TryTopLevelRetrieval(key, context: null, out var value) && value is double tValue)
			{
				return tValue;
			}

			return fallbackValue;
		}


		/// <summary>
		/// Retrieve a resource from top-level resources (Application-level and system level).
		/// </summary>
		/// <typeparam name="T">The expected resource type</typeparam>
		/// <param name="key">The resource key to search for</param>
		/// <param name="fallbackValue">Fallback value to use if no resource is found</param>
		/// <returns>The resource, is one of the given key and type is found, else <paramref name="fallbackValue"/></returns>
		/// <remarks>
		/// Use <see cref="ResolveTopLevelResource{T}(object, T)"/> when user-defined Application-level values should be considered (most
		/// of the time), use <see cref="GetSystemResource{T}(object)"/> if they shouldn't
		/// </remarks>
		internal static object ResolveTopLevelResource(SpecializedResourceDictionary.ResourceKey key, object fallbackValue = default)
		{
			if (TryTopLevelRetrieval(key, context: null, out var value) && value is object tValue)
			{
				return tValue;
			}

			return fallbackValue;
		}

		/// <summary>
		/// Apply a StaticResource or ThemeResource assignment to a DependencyProperty of a DependencyObject. The assignment will be provisionally
		/// made immediately using Application.Resources if possible, and retried at load-time using the visual-tree scope.
		/// </summary>
		/// <param name="owner">Owner of the property</param>
		/// <param name="property">The property to assign</param>
		/// <param name="resourceKey">Key to the resource</param>
		/// <param name="isThemeResourceExtension">True for {ThemeResource Foo}, false for {StaticResource Foo}</param>
		/// <param name="context">Optional parameter that provides parse-time context</param>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void ApplyResource(DependencyObject owner, DependencyProperty property, object resourceKey, bool isThemeResourceExtension, bool isHotReloadSupported, object context = null)
			=> ApplyResource(
				owner: owner,
				property: property,
				resourceKey: resourceKey,
				isThemeResourceExtension: isThemeResourceExtension,
				isHotReloadSupported,
				fromXamlParser: false,
				context: context);

		/// <summary>
		/// Apply a StaticResource or ThemeResource assignment to a DependencyProperty of a DependencyObject. The assignment will be provisionally
		/// made immediately using Application.Resources if possible, and retried at load-time using the visual-tree scope.
		/// </summary>
		/// <param name="owner">Owner of the property</param>
		/// <param name="property">The property to assign</param>
		/// <param name="resourceKey">Key to the resource</param>
		/// <param name="isThemeResourceExtension">True for {ThemeResource Foo}, false for {StaticResource Foo}</param>
		/// <param name="fromXamlParser">True when the invocation is performed from generated markup code</param>
		/// <param name="context">Optional parameter that provides parse-time context</param>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void ApplyResource(DependencyObject owner, DependencyProperty property, object resourceKey, bool isThemeResourceExtension, bool isHotReloadSupported, bool fromXamlParser, object context = null)
		{
			var updateReason = ResourceUpdateReason.None;
			if (isThemeResourceExtension)
			{
				updateReason |= ResourceUpdateReason.ThemeResource;
			}
			else
			{
				updateReason |= ResourceUpdateReason.StaticResourceLoading;
			}
			if (isHotReloadSupported && !FeatureConfiguration.Xaml.ForceHotReloadDisabled)
			{
				updateReason |= ResourceUpdateReason.HotReload;
			}

			if (fromXamlParser && ResourceResolver.CurrentScope.Sources.IsEmpty)
			{
				updateReason |= ResourceUpdateReason.XamlParser;
			}

			ApplyResource(owner, property, new SpecializedResourceDictionary.ResourceKey(resourceKey), updateReason, context, null);
		}

		[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Owner and property types are kept by the generated BindableMetadata")]
		internal static void ApplyResource(DependencyObject owner, DependencyProperty property, SpecializedResourceDictionary.ResourceKey specializedKey, ResourceUpdateReason updateReason, object context, DependencyPropertyValuePrecedences? precedence)
		{
			var isThemeResource = (updateReason & ResourceUpdateReason.ThemeResource) != 0;

			// If the invocation comes from XAML and from theme resources, resolution
			// must happen lazily, done through walking the visual tree.
			var immediateResolution =
				(updateReason & ResourceUpdateReason.XamlParser) != 0
				&& isThemeResource;

			var effectivePrecedence = precedence ?? DependencyPropertyValuePrecedences.Local;

			if (isThemeResource)
			{
				// MUX Reference: CThemeResource::LookupResource (ThemeResource.cpp:202-256) resolves the
				// initial value and pins the providing dictionary at parse time;
				// CDependencyObject::SetThemeResourceBinding (Theming.cpp:349-400) then refreshes,
				// applies the resolved value and stores the reference — that full sequence lives on the
				// store, so this branch only constructs the reference and delegates.
				ThemeResourceReference themeRef;

				// Resolve the initial value from statically-available top-level resources, capturing the
				// providing dictionary. Mirrors WinUI's CThemeResource::SetInitialValueAndTargetDictionary
				// (ThemeResource.cpp:39-51): the providing dictionary is pinned into the
				// ThemeResourceReference so RefreshValue can re-resolve from it after the element is
				// reparented (e.g. popup/flyout/tooltip content moved under PopupRoot), where the load-time
				// visual-tree walk can no longer reach the opener's local ThemeDictionaries. TryGetValue
				// returns the dictionary that OWNS the ThemeDictionaries (not the Light/Dark
				// sub-dictionary), so a later theme change re-selects the correct sub-dictionary on re-query.
				if (!immediateResolution && TryStaticRetrieval(specializedKey, context, out var themeValue, out var providingDictionary))
				{
					themeRef = new ThemeResourceReference(
						specializedKey, providingDictionary, themeValue, isResolved: true, context,
						updateReason, effectivePrecedence);
				}
				else
				{
					// Couldn't resolve yet (deferred until loading). Create a ThemeResourceReference
					// without a pinned dictionary -- it will be resolved via tree-walk at load time.
					themeRef = new ThemeResourceReference(
						specializedKey, null, null, isResolved: false, context,
						updateReason, effectivePrecedence);
				}

				if (owner is DependencyObject themeOwnerProvider)
				{
					themeOwnerProvider.SetThemeResourceBinding(property, themeRef, precedence);

					// Also register a ResourceBinding for the initial tree-walk resolution
					// at load time, which will also pin the providing dictionary. The _resourceBindings
					// path handles the load-time tree-walk resolution, and the _themeResources path
					// handles efficient theme-change re-resolution.
					themeOwnerProvider.SetResourceBinding(property, specializedKey, updateReason, context, precedence, null);
				}
				else if (themeRef.IsResolved)
				{
					// Defensive: a store-less owner cannot register bindings; apply the statically
					// resolved value directly.
					owner.SetValue(property, BindingPropertyHelper.Convert(property.Type, themeRef.LastResolvedValue), precedence);
				}

				return;
			}

			// Set the initial value from statically-available top-level resources.
			var resolvedInScope = TryScopedRetrieval(specializedKey, out var value);
			if (resolvedInScope || TryTopLevelStaticRetrieval(specializedKey, context, out value))
			{
				owner.SetValue(property, BindingPropertyHelper.Convert(property.Type, value), precedence);

				// If it's {StaticResource Foo} and we managed to resolve it at parse-time, then we don't want to update it again (per UWP) —
				// unless the top-level lookup answered for a context it could not attribute to an owning application.
				if (resolvedInScope || !ShouldDeferStaticResourceToLoading(context))
				{
					updateReason &= ~ResourceUpdateReason.StaticResourceLoading;
				}
				else if (_log.IsEnabled(LogLevel.Debug))
				{
					_log.LogDebug($"Deferring {{StaticResource {specializedKey.Key}}} on {owner.GetType().Name}.{property.Name} to load time: its parse context cannot identify the owning application.");
				}

				if (updateReason == ResourceUpdateReason.None)
				{
					// If there's no other reason, don't create a resource binding.
					return;
				}
			}

			// Register in the ResourceBinding path to ensure deferred resolution on loading
			// still works (and HotReload re-resolution for parse-time-resolved values).
			(owner as DependencyObject)?.SetResourceBinding(property, specializedKey, updateReason, context, precedence, null);
		}

		/// <summary>
		/// Whether a {StaticResource} that the top-level lookup resolved at parse time must still be re-resolved at load time,
		/// because the parse-time lookup could not tell which application owns it. A value found in the parse scope (the
		/// dictionary that declares the XAML) is final regardless.
		/// </summary>
		/// <remarks>
		/// <see cref="TryTopLevelRetrieval(in SpecializedResourceDictionary.ResourceKey, object, out object)"/> keys its
		/// priority on <see cref="XamlParseContext.AssemblyLoadContext"/>: a context that identifies a secondary ALC queries
		/// that app first; anything else — no context at all (<c>XamlReader.Load</c>), or a name-only context whose assembly
		/// is loaded in several ALCs (<see cref="XamlParseContext.IsAssemblyLoadContextAmbiguous"/>) — is treated as the
		/// host's, so a key the host and a secondary app both define resolves to the host's value. That is the right
		/// answer for host XAML and the wrong one for the app's, and the name alone cannot tell them apart. Keeping
		/// <see cref="ResourceUpdateReason.StaticResourceLoading"/> lets the load-time tree walk decide in visual-tree
		/// scope instead, where <c>AlcContentHost</c> projects the owning app's dictionaries ahead of the host's; the walk
		/// falls back to the same top-level lookup when nothing in scope matches, so host XAML keeps its value.
		/// Only ever true while secondary apps are registered, so ordinary apps pay nothing.
		/// </remarks>
		internal static bool ShouldDeferStaticResourceToLoading(object context)
			=> Application.HasSecondaryApps
				&& (context is null
					|| (context is XamlParseContext parseContext && parseContext.IsAssemblyLoadContextAmbiguous));

		/// <summary>
		/// Apply a pre-existing <see cref="ThemeResourceReference"/> from a Setter to a target DependencyObject.
		/// </summary>
		/// <remarks>
		/// MUX Reference: When a Style setter with PreserveThemeResourceExtension is applied to a control,
		/// the stored CThemeResource is used to create a live binding on the target element.
		/// </remarks>
		internal static void ApplyThemeResource(DependencyObject owner, DependencyProperty property, ThemeResourceReference themeRef, DependencyPropertyValuePrecedences? precedence)
		{
			var effectivePrecedence = precedence ?? themeRef.Precedence;

			// Resolve the current value from the pinned dictionary against the owner's effective theme
			// (the setter target), scoped onto the core requested-theme-for-subtree slot like WinUI's
			// LookupThemeResource(theme, key) (xcpcore.cpp:2371-2394); the resolution leaf reads the slot
			// (EnsureActiveThemeDictionary, Resources.cpp:764-768).
			var ownerTheme = ThemeResolution.ResolveOwnerTheme(owner);
			using var themeScope = Uno.UI.Xaml.Core.CoreServices.Instance.ScopeRequestedThemeForSubTree(ownerTheme);
			var value = themeRef.RefreshValue();
			// MUX Reference: Theming.cpp:385-393 — SetValue uses baseValueSource (resolved precedence)
			owner.SetValue(property, BindingPropertyHelper.Convert(property.Type, value), effectivePrecedence);

			// Clone the reference for the target DO (with target's precedence, sharing pinned dictionary).
			// TODO Uno: this flow resolves and applies the value itself (under the setter target's theme
			// scope above) and registers via the SetThemeResource map primitive — it doesn't map cleanly
			// onto the store's full SetThemeResourceBinding sequence yet because the value must resolve
			// under the setter target's scoped theme before the clone exists.
			var targetRef = themeRef.CloneForTarget(effectivePrecedence);
			(owner as DependencyObject)?.SetThemeResource(property, targetRef);
		}

		/// <summary>
		/// Apply a <see cref="Setter"/> in a visual state whose value is theme-bound.
		/// </summary>
		/// <param name="resourceKey">Key to the resource</param>
		/// <param name="context">Optional parameter that provides parse-time context</param>
		/// <param name="bindingPath">The binding path defined by the Setter target</param>
		/// <param name="precedence">Value precedence</param>
		/// <returns>
		/// True if the value was successfully applied and registered for theme updates, false if no theme resource was found or the target
		/// property is not a <see cref="DependencyProperty"/>.
		/// </returns>
		internal static bool ApplyVisualStateSetter(SpecializedResourceDictionary.ResourceKey resourceKey, object context, BindingPath bindingPath, DependencyPropertyValuePrecedences precedence, ResourceUpdateReason updateReason)
		{
			// Resolve the setter's {ThemeResource} against the target element's effective theme
			// (bindingPath.DataContext is the setter target), scoped onto the core
			// requested-theme-for-subtree slot like WinUI's LookupThemeResource(theme, key); the
			// resolution leaf reads the slot (EnsureActiveThemeDictionary, Resources.cpp:764-768).
			// When a previous state entry applied a RequestedTheme boundary onto the target that is
			// still active (state re-entry), resolve outside that boundary instead (#24021).
			var target = bindingPath.DataContext as DependencyObject;
			var ownerTheme =
				target?.GetVisualStateSetterResolutionTheme()
				?? ThemeResolution.ResolveOwnerTheme(target);
			using var themeScope = Uno.UI.Xaml.Core.CoreServices.Instance.ScopeRequestedThemeForSubTree(ownerTheme);
			if (TryVisualTreeRetrieval(resourceKey, context, out var value, out var providingDictionary)
				&& bindingPath.DataContext != null)
			{
				var property = DependencyProperty.GetProperty(bindingPath.DataContext.GetType(), bindingPath.LeafPropertyName);
				if (property != null && bindingPath.DataContext is DependencyObject provider)
				{
					// Set current resource value
					bindingPath.Value = value;

					if ((updateReason & ResourceUpdateReason.ThemeResource) != 0)
					{
						// Use pinned-dictionary path for theme resources.
						// TODO Uno: a VisualState setter applies through its SetterBindingPath (bindingPath.Value
						// above) rather than a direct property set, so it registers via the SetThemeResource map
						// primitive instead of the store's full SetThemeResourceBinding sequence.
						var themeRef = new ThemeResourceReference(
							resourceKey, providingDictionary, value, isResolved: true, context,
							updateReason, precedence, bindingPath);
						provider.SetThemeResource(property, themeRef);
					}

					// Always register ResourceBinding for re-pin at load time and
					// HotReload support, matching the dual-registration in ApplyResource.
					provider.SetResourceBinding(property, resourceKey, updateReason, context, precedence, bindingPath);

					return true;
				}
			}

			return false;
		}

		// Visual-tree retrieval used by ApplyVisualStateSetter. The Light/Dark sub-dictionary (incl.
		// StaticResource aliases) is selected at the dictionary leaf by the ambient active theme — the
		// caller scopes the setter target's effective theme onto the core requested-theme-for-subtree
		// slot (EnsureActiveThemeDictionary, Resources.cpp:764-768).
		private static bool TryVisualTreeRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, object context, out object value, out ResourceDictionary providingDictionary)
		{
			var scope = CurrentScope.Sources.FirstOrDefault();

			if (scope != null)
			{
				if (scope.Target is DependencyObject dependencyObject)
				{
					foreach (var dict in dependencyObject.EnumerateResourceDictionaries(includeAppResources: true))
					{
						if (dict.TryGetValue(resourceKey, out value, out providingDictionary, shouldCheckSystem: false))
						{
							return true;
						}
					}
				}
			}

			var topLevel = TryTopLevelRetrieval(resourceKey, context, out value, out providingDictionary);
			if (!topLevel && _log.IsEnabled(LogLevel.Warning))
			{
				_log.LogWarning($"Couldn't statically resolve resource {resourceKey.Key}");
			}
			return topLevel;
		}

		/// <summary>
		/// Try to retrieve a resource statically (at parse time). This will check resources in 'xaml scope' first, then top-level resources.
		/// </summary>
		internal static bool TryStaticRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, object context, out object value)
			=> TryScopedRetrieval(resourceKey, out value) || TryTopLevelStaticRetrieval(resourceKey, context, out value);

		/// <summary>
		/// Tries to retrieve a resource from the dictionaries in the current parse scope, such as the dictionary that declares a template.
		/// </summary>
		private static bool TryScopedRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, out object value)
		{
			foreach (var source in CurrentScope.Sources)
			{

				var dictionary = (source.Target as FrameworkElement)?.TryGetResources()
					?? source.Target as ResourceDictionary;

				if (dictionary != null
					&& dictionary.TryGetValue(resourceKey, out value, out var providingDictionary, shouldCheckSystem: false))
				{
					// Application.Resources (e.g. XamlControlsResources) override a key found in the framework's own resources (Generic.xaml)
					// when it is in their theme dictionaries, or when a framework implicit style reads it. Keyed framework resources keep
					// the framework's other keys. MUX: CResourceDictionary::GetKeyFromThemeDictionariesNoRef, GetKeyFromGlobalThemeResourceNoRef.
					if (providingDictionary is { IsSystemDictionary: true }
						&& (CurrentScope.IsFrameworkImplicitStyle || providingDictionary.IsThemeDictionary || !providingDictionary.ContainsKeyLocal(resourceKey))
						&& TryApplicationResourceOverride(resourceKey, out var appValue))
					{
						// Generated code unboxes value-type resources, so an app value of another type would break the framework style.
						if (value is not ValueType || value.GetType() == appValue?.GetType())
						{
							value = appValue;
						}
						else if (_log.IsEnabled(LogLevel.Warning) && _typeMismatchWarnedKeys.Add(resourceKey.Key))
						{
							_log.LogWarning($"Application resource '{resourceKey.Key}' is a {appValue?.GetType()} where the framework expects a {value.GetType()}; keeping the framework value.");
						}
					}

					return true;
				}
			}

			value = null;
			return false;
		}

		private static bool TryTopLevelStaticRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, object context, out object value)
		{
			var topLevel = TryTopLevelRetrieval(resourceKey, context, out value);
			if (!topLevel && _log.IsEnabled(LogLevel.Warning))
			{
				_log.LogWarning($"Couldn't statically resolve resource {resourceKey.Key}");
			}
			return topLevel;
		}

		/// <summary>
		/// Tries to retrieve a resource from top-level resources (Application-level and system level).
		/// </summary>
		/// <param name="resourceKey">The resource key</param>
		/// <param name="value">Out parameter to which the retrieved resource is assigned.</param>
		/// <returns>True if the resource was found, false if not.</returns>
		internal static bool TryTopLevelRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, object context, out object value)
		{
			value = null;

			// Resource lookup priority when secondary-ALC apps are registered:
			//  1. If parseContext.AssemblyLoadContext identifies a specific secondary app
			//     (i.e. a non-default ALC), try that app first, then other secondary apps.
			//     Brush XAML in a secondary-ALC assembly is uniquely owned by that app, and
			//     a secondary app's overrides beat sibling-secondary apps' defaults.
			//  2. The host (Application.Current). Default-ALC parse contexts (and lookups
			//     with no parse context) resolve here — the host owns those keys and must
			//     not be silently overruled by a secondary app's same-key value.
			//  3. Last-resort: iterate registered secondary apps. Required when a brush in
			//     a shared (default-ALC) assembly references a key via {StaticResource X}
			//     and X exists ONLY in a secondary app's Application.Resources — the parse
			//     context points at the default ALC, so we cannot identify the owning app
			//     up front.
			//  4. Assembly / system resources.
			//
			// NOTE: do NOT iterate secondary apps before the host for default-ALC parse
			// contexts. The host's own UI elements emit default-ALC parse contexts; if we
			// query secondary apps first, any same-key resource defined by an imported app
			// bleeds into the host's
			// chrome and recolors host UI. The "same-key override should win for the
			// secondary app" scenario (BrewHouse-style ColorOverrideDictionary on a
			// shared-ALC brush) requires an owning-app hint plumbed through brush
			// materialization, not a guess based on parseContext alone.
			Application contextApp = null;
			if (Application.HasSecondaryApps
				&& context is XamlParseContext parseContext
				&& parseContext.AssemblyLoadContext is { } alc)
			{
				contextApp = Application.GetForAssemblyLoadContext(alc);

				if (contextApp is not null
					&& contextApp != Application.Current)
				{
					// Hot-reload guard: a parse context emitted by a previously loaded
					// secondary-ALC build still references that build's ALC even after a
					// new build has registered a fresh Application instance with the same
					// Type.FullName. Resolving via the parse context's ALC would land on
					// the stale Application whose Resources reflect the OLD build's
					// values. Bump to the most recently registered live registration of
					// the same app type so the lookup sees the live app's resources.
					var liveApp = Application.GetLatestSecondaryApplicationForType(contextApp.GetType().FullName);
					if (liveApp is not null && liveApp != contextApp)
					{
						contextApp = liveApp;
					}

					if (contextApp.Resources.TryGetValue(resourceKey, out value, shouldCheckSystem: false))
					{
						return true;
					}

					// Lookup originates from a secondary-app context: also consult other
					// secondary apps before the host, so that a sibling secondary app's
					// override is preferred over the host's same-key default.
					foreach (var secondaryApp in Application.EnumerateSecondaryApplications())
					{
						if (secondaryApp == contextApp)
						{
							continue;
						}

						if (secondaryApp.Resources.TryGetValue(resourceKey, out value, shouldCheckSystem: false))
						{
							return true;
						}
					}
				}
				else
				{
					// contextApp resolved to the host (default ALC) — treat as a host context;
					// no secondary-app priority applies.
					contextApp = null;
				}
			}

			if (Application.Current?.Resources.TryGetValue(resourceKey, out value, shouldCheckSystem: false) ?? false)
			{
				return true;
			}

			// Last-resort fallback for resources defined ONLY in a secondary ALC's
			// Application.Resources when the lookup originated from a host / default-ALC
			// parse context. Skipped when we already iterated above.
			if (Application.HasSecondaryApps && contextApp is null)
			{
				foreach (var secondaryApp in Application.EnumerateSecondaryApplications())
				{
					if (secondaryApp.Resources.TryGetValue(resourceKey, out value, shouldCheckSystem: false))
					{
						return true;
					}
				}
			}

			if (TryAssemblyResourceRetrieval(resourceKey, context, out value))
			{
				return true;
			}

			return TrySystemResourceRetrieval(resourceKey, out value);
		}

		/// <summary>
		/// Try to retrieve a resource statically, also returning the providing dictionary for theme resource pinning.
		/// </summary>
		internal static bool TryStaticRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, object context, out object value, out ResourceDictionary providingDictionary)
		{
			foreach (var source in CurrentScope.Sources)
			{

				var dictionary = (source.Target as FrameworkElement)?.TryGetResources()
					?? source.Target as ResourceDictionary;

				if (dictionary?.TryGetValue(resourceKey, out value, out providingDictionary, shouldCheckSystem: false) == true)
				{
					return true;
				}
			}

			var topLevel = TryTopLevelRetrieval(resourceKey, context, out value, out providingDictionary);
			if (!topLevel && _log.IsEnabled(LogLevel.Warning))
			{
				_log.LogWarning($"Couldn't statically resolve resource {resourceKey.Key}");
			}
			return topLevel;
		}

		/// <summary>
		/// Try to retrieve a resource from top-level resources, also returning the providing dictionary.
		/// </summary>
		internal static bool TryTopLevelRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, object context, out object value, out ResourceDictionary providingDictionary)
		{
			value = null;
			providingDictionary = null;

			// See the 3-parameter overload above for the rationale of this priority order.
			// In short: secondary apps are queried *before* the host only when parseContext
			// identifies a non-default (secondary) ALC. Default-ALC parse contexts (and
			// host UI lookups) resolve against the host first, with a last-resort scan of
			// secondary apps for keys defined only there. Iterating secondary apps before
			// the host on every lookup would bleed secondary-app theme values into the
			// host's chrome.
			Application contextApp = null;
			if (Application.HasSecondaryApps
				&& context is XamlParseContext parseContext
				&& parseContext.AssemblyLoadContext is { } alc)
			{
				contextApp = Application.GetForAssemblyLoadContext(alc);

				if (contextApp is not null
					&& contextApp != Application.Current)
				{
					// See the 3-parameter overload for the rationale: bump a parse-context-resolved
					// stale Application to the live registration of the same Type.FullName so we
					// don't read stale resources from a hot-reloaded-out instance.
					var liveApp = Application.GetLatestSecondaryApplicationForType(contextApp.GetType().FullName);
					if (liveApp is not null && liveApp != contextApp)
					{
						contextApp = liveApp;
					}

					if (contextApp.Resources.TryGetValue(resourceKey, out value, out providingDictionary, shouldCheckSystem: false))
					{
						return true;
					}

					foreach (var secondaryApp in Application.EnumerateSecondaryApplications())
					{
						if (secondaryApp == contextApp)
						{
							continue;
						}

						if (secondaryApp.Resources.TryGetValue(resourceKey, out value, out providingDictionary, shouldCheckSystem: false))
						{
							return true;
						}
					}
				}
				else
				{
					contextApp = null;
				}
			}

			if (Application.Current?.Resources.TryGetValue(resourceKey, out value, out providingDictionary, shouldCheckSystem: false) ?? false)
			{
				return true;
			}

			if (Application.HasSecondaryApps && contextApp is null)
			{
				foreach (var secondaryApp in Application.EnumerateSecondaryApplications())
				{
					if (secondaryApp.Resources.TryGetValue(resourceKey, out value, out providingDictionary, shouldCheckSystem: false))
					{
						return true;
					}
				}
			}

			// Assembly and system resources don't need pinning -- RefreshValue will fall back to TryTopLevelRetrieval
			if (TryAssemblyResourceRetrieval(resourceKey, context, out value))
			{
				providingDictionary = null;
				return true;
			}

			if (TrySystemResourceRetrieval(resourceKey, out value))
			{
				providingDictionary = null;
				return true;
			}

			return false;
		}

		/// <summary>
		/// Resolves a provisional lookup (see <see cref="ShouldDeferStaticResourceToLoading"/>) the way the application
		/// that owns <paramref name="owner"/>'s position would: its resources, then assembly and framework resources.
		/// </summary>
		/// <remarks>
		/// The owning application is the source of the nearest <c>AlcContentHost</c> ancestor. Without one, or when that
		/// host projects the current application, there is no one to attribute the lookup to and this returns false, so
		/// callers keep their top-level lookup. The host's <see cref="Application.Current"/> is never consulted here:
		/// that is what let a host override reach a secondary app for a key the app does not define itself.
		/// </remarks>
		internal static bool TryOwningApplicationRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, object context, DependencyObject owner, out object value, out ResourceDictionary providingDictionary)
		{
			value = null;
			providingDictionary = null;

			if (!ShouldDeferStaticResourceToLoading(context)
				|| FindContentHostApplication(owner) is not { } owningApp
				|| owningApp == Application.Current)
			{
				return false;
			}

			if (owningApp.Resources.TryGetValue(resourceKey, out value, out providingDictionary, shouldCheckSystem: false))
			{
				return true;
			}

			providingDictionary = null;
			return TryAssemblyResourceRetrieval(resourceKey, context, out value)
				|| TrySystemResourceRetrieval(resourceKey, out value);
		}

		private static Application FindContentHostApplication(DependencyObject owner)
		{
			object candidate = owner;
			while (candidate is not null)
			{
				if (candidate is Uno.UI.Xaml.Controls.AlcContentHost contentHost)
				{
					return contentHost.SourceApplication;
				}

				candidate = candidate is FrameworkElement element
					? element.Parent ?? VisualTreeHelper.GetParent(element)
					: (candidate as DependencyObject)?.Parent;
			}

			return null;
		}

		// MUX: CResourceDictionary::GetKeyFromThemeDictionariesNoRef / GetKeyOverrideFromApplicationResourcesNoRef
		// (Resources.cpp:668-682, 907-938) — "Always allow Application.Resources to override values found in the
		// global ThemeDictionaries." When a {ThemeResource} resolves from (is pinned to) the system/Fluent
		// dictionary, an app-level override of the same key must still win. Returns the overriding value only
		// when Application.Resources provides the key from a NON-system dictionary (a genuine app-level override),
		// selecting the Light/Dark sub-dictionary by the ambient active theme at the dictionary leaf
		// (EnsureActiveThemeDictionary, Resources.cpp:764-768).
		internal static bool TryApplicationResourceOverride(in SpecializedResourceDictionary.ResourceKey resourceKey, out object value)
		{
			value = null;
			if (Application.Current?.Resources is { } appResources
				&& appResources.TryGetValue(resourceKey, out var appValue, out var providingDictionary, shouldCheckSystem: false)
				&& providingDictionary is { IsSystemDictionary: false })
			{
				value = appValue;
				return true;
			}

			return false;
		}

		/// <summary>
		/// Tries to retrieve a resource from the same assembly as the retrieving context. Used when parsing third-party libraries
		/// (ie not application XAML, and not Uno.UI XAML)
		/// </summary>
		private static bool TryAssemblyResourceRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, object context, out object value)
		{
			value = null;
			if (!(context is XamlParseContext parseContext))
			{
				return false;
			}

			if (parseContext.AssemblyName == "Uno.UI")
			{
				return false;
			}

			if (parseContext.AssemblyName is not null)
			{
				if (_registeredDictionariesByAssembly.TryGetValue(parseContext.AssemblyName, out var assemblyDict))
				{
					foreach (var kvp in assemblyDict)
					{
						// `kvp.Value` is a ResourceDictionary.ResourceInitializer that materializes
						// lazily into a ResourceDictionary. If the underlying Func targets code from
						// an unloaded non-default AssemblyLoadContext, the materialization returns
						// null and the `as` cast silently yields null, leading to an NRE below if
						// left unchecked. Skip such stale entries instead of crashing the measure
						// pass (a null rd here also signals that no further resource can be
						// resolved through this initializer, so `continue` is the correct behavior).
						if (kvp.Value is not ResourceDictionary rd)
						{
							continue;
						}

						if (rd.TryGetValue(resourceKey, out value, shouldCheckSystem: false))
						{
							return true;
						}
					}
				}
			}

			return false;
		}

		/// <summary>
		/// Try to retrieve a resource value from system-level resources.
		/// </summary>
		internal static bool TrySystemResourceRetrieval(in SpecializedResourceDictionary.ResourceKey resourceKey, out object value) => MasterDictionary.TryGetValue(resourceKey, out value, shouldCheckSystem: false);

		internal static bool ContainsKeySystem(in SpecializedResourceDictionary.ResourceKey resourceKey) => MasterDictionary.ContainsKey(resourceKey, shouldCheckSystem: false);

		/// <summary>
		/// Get a system-level resource with the given key.
		/// </summary>
		/// <remarks>
		/// Use <see cref="ResolveTopLevelResource{T}(object, T)"/> when user-defined Application-level values should be considered (most
		/// of the time), use <see cref="GetSystemResource{T}(object)"/> if they shouldn't
		/// </remarks>
		internal static T GetSystemResource<T>(object key)
		{
			if (MasterDictionary.TryGetValue(key, out var value, shouldCheckSystem: false) && value is T t)
			{
				return t;
			}

			return default(T);
		}

		/// <summary>
		/// Push a new <see cref="XamlScope"/>, typically because a template is being materialized.
		/// </summary>
		/// <param name="scope"></param>
		internal static void PushNewScope(XamlScope scope) => _scopeStack.Push(scope);
		/// <summary>
		/// Push a new Resources source to the current xaml scope.
		/// </summary>
		internal static void PushSourceToScope(DependencyObject source) => PushSourceToScope((source as IWeakReferenceProvider).WeakReference);
		/// <summary>
		/// Push a new Resources source to the current xaml scope.
		/// </summary>
		internal static void PushSourceToScope(ManagedWeakReference source) => ReplaceCurrentScope(CurrentScope.Push(source));
		/// <summary>
		/// Pop Resources source from current xaml scope.
		/// </summary>
		internal static void PopSourceFromScope() => ReplaceCurrentScope(CurrentScope.Pop());

		// The new scope is computed before touching the stack, so a failing XamlScope.Pop() can't drop a level.
		private static void ReplaceCurrentScope(XamlScope scope)
		{
			_scopeStack.Pop();
			_scopeStack.Push(scope);
		}
		/// <summary>
		/// Pop current <see cref="XamlScope"/>, typically because template materialization is complete.
		/// </summary>
		internal static void PopScope()
		{
			if (_scopeStack.Count == 1)
			{
				throw new InvalidOperationException("Base scope should never be popped.");
			}

			_scopeStack.Pop();
		}

		/// <summary>
		/// If tracing is enabled, writes an event for the initialization of system-level resources (Generic.xaml etc)
		/// </summary>
		internal static IDisposable WriteInitiateGlobalStaticResourcesEventActivity() => _trace.WriteEventActivity(TraceProvider.InitGenericXamlStart, TraceProvider.InitGenericXamlStop);

		/// <summary>
		/// Changes whenever a dictionary gets registered by source, for caches built from these registrations.
		/// </summary>
		internal static int RegisteredDictionariesVersion { get; private set; }

		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void RegisterResourceDictionaryBySource(string uri, XamlParseContext context, Func<ResourceDictionary> dictionary)
			=> RegisterResourceDictionaryBySource(uri, context, dictionary, null);
		/// <summary>
		/// Register a dictionary for a given source, this is used for retrieval when setting the Source property in code-behind or to an
		/// external resource.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
		public static void RegisterResourceDictionaryBySource(string uri, XamlParseContext context, Func<ResourceDictionary> dictionary, string filePath)
		{
			RegisteredDictionariesVersion++;

			// Route registrations from secondary ALCs to the ALC-scoped registry rather than
			// the global one. Without this, multiple assemblies sharing the same logical name
			// (e.g. Uno.UI.HotDesign.Client.Core loaded in both Default and a per-sample ALC)
			// race for the same key in `_registeredDictionariesByUri` and last-writer-wins —
			// causing the host's Application.Resources to materialize Style/Template instances
			// from a non-default ALC. When that ALC is later torn down, the Template's emitted
			// Type literals become orphaned and Style lookups for them fail (no template
			// applied → control sized 0×0). Prefer the calling-assembly's ALC; the dictionary
			// delegate's Method.DeclaringType is the most reliable identification when the
			// caller is the SG-emitted GlobalStaticResources.RegisterResourceDictionariesBySource.
			var dictAlc = AssemblyLoadContext.GetLoadContext(dictionary.Method.DeclaringType?.Assembly ?? Assembly.GetCallingAssembly());
			if (dictAlc is not null && dictAlc != AssemblyLoadContext.Default)
			{
				lock (_alcDictionariesLock)
				{
					if (!_registeredDictionariesByUriByAlc.TryGetValue(dictAlc, out var alcDict))
					{
						alcDict = new Dictionary<string, Func<ResourceDictionary>>(StringComparer.OrdinalIgnoreCase);
						_registeredDictionariesByUriByAlc.Add(dictAlc, alcDict);
						ScheduleAlcScopedRegistrationCleanup(dictAlc);
					}
					alcDict[uri] = dictionary;
				}

				// Do NOT register in the global dict for non-default ALCs — that's the bug
				// this fix exists to prevent. We also skip the by-assembly and by-filepath
				// caches since those are global and would have the same collision problem.
				return;
			}

			_registeredDictionariesByUri[uri] = dictionary;

			if (context != null)
			{
				var isGenericXaml = uri.EndsWith("themes/generic.xaml", StringComparison.OrdinalIgnoreCase);

				if (isGenericXaml || FeatureConfiguration.ResourceDictionary.IncludeUnreferencedDictionaries)
				{
					// We store the dictionaries inside a ResourceDictionary to utilize the lazy-loading machinery
					// to convert ResourceDictionary.ResourceInitializer into actual instances
					if (!_registeredDictionariesByAssembly.TryGetValue(context.AssemblyName, out var assemblyDict))
					{
						_registeredDictionariesByAssembly[context.AssemblyName] = assemblyDict = new();
					}

					var initializer = new ResourceDictionary.ResourceInitializer(dictionary);
					_assemblyRef++; // We don't actually use this key, we just need it to be unique
					assemblyDict[_assemblyRef] = initializer;
				}
			}

			if (filePath != null)
			{
				_registeredDictionariesByFilepath[filePath] = dictionary;
			}
		}

		/// <summary>
		/// Removes entries from global resource registrations whose Func delegate targets
		/// belong to non-default ALCs. Called during ALC teardown.
		/// </summary>
		internal static void ClearNonDefaultAlcRegistrations()
		{
			RemoveNonDefaultAlcEntries(_registeredDictionariesByUri);
			RemoveNonDefaultAlcEntries(_registeredDictionariesByFilepath);
			RemoveNonDefaultAlcEntries(_pendingAssemblyInitializers);
			// ALC-scoped registrations are removed via the AssemblyLoadContext.Unloading subscription
			// set up in ScheduleAlcScopedRegistrationCleanup — this cleanup runs before Unload() is
			// initiated, so it cannot rely on unload state here.
		}

		private static void RemoveNonDefaultAlcEntries<TDelegate>(Dictionary<string, TDelegate> dictionary)
			where TDelegate : Delegate
		{
			var keysToRemove = new List<string>();
			foreach (var kvp in dictionary)
			{
				if (kvp.Value is not { } func)
				{
					continue;
				}

				// Check both the target instance and the method's declaring type.
				// Static delegates (Target == null) can still reference a non-default ALC
				// via Method.DeclaringType.
				var assembly = func.Target?.GetType().Assembly
					?? func.Method.DeclaringType?.Assembly;

				if (assembly is not null)
				{
					var alc = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(assembly);
					if (alc is not null && alc != System.Runtime.Loader.AssemblyLoadContext.Default)
					{
						keysToRemove.Add(kvp.Key);
					}
				}
			}

			foreach (var key in keysToRemove)
			{
				dictionary.Remove(key);
			}
		}

		/// <summary>
		/// Register a dictionary for a given source with ALC awareness.
		/// When called from a non-default AssemblyLoadContext, the registration is scoped to that ALC.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void RegisterResourceDictionaryBySource(
			string uri,
			XamlParseContext context,
			Func<ResourceDictionary> dictionary,
			string filePath,
			System.Runtime.Loader.AssemblyLoadContext alc)
		{
			// Always register in the ALC-scoped registry for non-default ALCs,
			// regardless of HasSecondaryApps. The flag may not be set yet at
			// registration time (it's set when Application.Start runs), but
			// registration happens earlier during GlobalStaticResources.Initialize.
			if (alc is not null && alc != System.Runtime.Loader.AssemblyLoadContext.Default)
			{
				RegisteredDictionariesVersion++;

				lock (_alcDictionariesLock)
				{
					if (!_registeredDictionariesByUriByAlc.TryGetValue(alc, out var alcDict))
					{
						alcDict = new Dictionary<string, Func<ResourceDictionary>>(StringComparer.OrdinalIgnoreCase);
						_registeredDictionariesByUriByAlc.Add(alc, alcDict);
						ScheduleAlcScopedRegistrationCleanup(alc);
					}
					alcDict[uri] = dictionary;
				}

				// Note: For non-default ALCs, we don't register by filepath for hot reload
				// as hot reload is typically used in the main application context.
				return;
			}

			// Default ALC - use existing global registration
			RegisterResourceDictionaryBySource(uri, context, dictionary, filePath);
		}

		/// <summary>
		/// Retrieve the ResourceDictionary mapping to a given source. Throws an exception if none is found.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static ResourceDictionary RetrieveDictionaryForSource(Uri source)
		{
			if (source is null)
			{
				throw new ArgumentNullException(nameof(source));
			}

			// Only do the expensive ALC lookup if we know secondary ALCs have registered resources
			if (Application.HasSecondaryApps)
			{
				var callingAlc = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(Assembly.GetCallingAssembly());
				return RetrieveDictionaryForSource(source.AbsoluteUri, currentAbsolutePath: null, callingAlc);
			}

			return RetrieveDictionaryForSource(source.AbsoluteUri, currentAbsolutePath: null);
		}

		/// <summary>
		/// Retrieve the ResourceDictionary mapping to a given source. Throws an exception if none is found.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
		public static ResourceDictionary RetrieveDictionaryForSource(string source, string currentAbsolutePath)
		{
			if (source == null)
			{
				// Null is unusual but valid in this context
				return new ResourceDictionary();
			}

			if (!XamlFilePathHelper.IsAbsolutePath(source))
			{
				// If we don't have an absolute path it must be a local resource reference
				source = XamlFilePathHelper.MsResourceFilesPrefix + XamlFilePathHelper.ResolveAbsoluteSource(currentAbsolutePath, source);
			}

			// When secondary ALCs are active, check the ALC-scoped registry first.
			// Use the ambient context if set, otherwise fall back to detecting the
			// calling assembly's ALC (for code compiled with older source generators
			// that don't wrap resource building with SetResolutionContext).
			if (Application.HasSecondaryApps)
			{
				var alc = _currentResolutionAlc
					?? AssemblyLoadContext.GetLoadContext(Assembly.GetCallingAssembly());

				if (alc is not null && alc != AssemblyLoadContext.Default)
				{
					lock (_alcDictionariesLock)
					{
						if (_registeredDictionariesByUriByAlc.TryGetValue(alc, out var alcDict) &&
							alcDict.TryGetValue(source, out var alcFactory))
						{
							return alcFactory();
						}
					}
				}
			}

			if (TryGetDictionaryFactoryByUri(source, out var factory))
			{
				return factory();
			}

			// Last-resort fallback: when the ALC context couldn't be determined
			// (e.g., older generators without SetResolutionContext, JIT inlining
			// causing GetCallingAssembly to return a default-ALC assembly, or
			// indirect calls from Uno.UI framework code), search all ALC-scoped
			// registries. This handles the common single-secondary-ALC case.
			if (Application.HasSecondaryApps)
			{
				lock (_alcDictionariesLock)
				{
					foreach (var kvp in _registeredDictionariesByUriByAlc)
					{
						if (kvp.Value.TryGetValue(source, out var alcFallbackFactory))
						{
							return alcFallbackFactory();
						}
					}
				}
			}

			throw new InvalidOperationException($"Cannot locate resource from '{source}'");
		}

		/// <summary>
		/// Retrieve the ResourceDictionary mapping to a given source with ALC awareness.
		/// Checks the ALC-scoped registry first for non-default ALCs, then falls back to global registry.
		/// </summary>
		internal static ResourceDictionary RetrieveDictionaryForSource(
			string source,
			string currentAbsolutePath,
			System.Runtime.Loader.AssemblyLoadContext callingAlc)
		{
			if (source is null)
			{
				// Null is unusual but valid in this context
				return new ResourceDictionary();
			}

			if (!XamlFilePathHelper.IsAbsolutePath(source))
			{
				// If we don't have an absolute path it must be a local resource reference
				source = XamlFilePathHelper.MsResourceFilesPrefix + XamlFilePathHelper.ResolveAbsoluteSource(currentAbsolutePath, source);
			}

			// Try ALC-specific registry first (for non-default ALCs)
			if (callingAlc is not null && callingAlc != AssemblyLoadContext.Default)
			{
				lock (_alcDictionariesLock)
				{
					if (_registeredDictionariesByUriByAlc.TryGetValue(callingAlc, out var alcDict) &&
						alcDict.TryGetValue(source, out var alcFactory))
					{
						return alcFactory();
					}
				}
			}

			// Fall back to global (default ALC) registry
			if (TryGetDictionaryFactoryByUri(source, out var factory))
			{
				return factory();
			}

			// Last-resort fallback: when callingAlc was Default (e.g., ambient context
			// wasn't set and caller fell back to Default) but the resource is only in
			// an ALC-scoped registry, search all ALC registries.
			if (Application.HasSecondaryApps)
			{
				lock (_alcDictionariesLock)
				{
					foreach (var kvp in _registeredDictionariesByUriByAlc)
					{
						if (kvp.Value.TryGetValue(source, out var alcFallbackFactory))
						{
							return alcFallbackFactory();
						}
					}
				}
			}

			throw new InvalidOperationException($"Cannot locate resource from '{source}'");
		}

		/// <summary>
		/// Registers the initializer of a library assembly's XAML resources, to run the first time one of them is needed
		/// (a default style for one of its types, or one of its dictionaries by ms-appx URI) instead of at startup, so
		/// that an application doesn't load every library assembly it references just to register their resources.
		/// </summary>
		/// <remarks>Called by XAML-generated code. A library's default styles only target its own types.</remarks>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void RegisterLazyAssemblyInitializer(string assemblyName, Action initializer)
			=> _pendingAssemblyInitializers[assemblyName] = initializer;

		internal static bool HasPendingAssemblyInitializers => _pendingAssemblyInitializers.Count != 0;

		/// <summary>
		/// Runs the pending initializer of the given assembly's XAML resources, if any.
		/// </summary>
		/// <returns>Whether an initializer ran.</returns>
		internal static bool RunLazyAssemblyInitializer(string assemblyName)
		{
			if (assemblyName is null || !_pendingAssemblyInitializers.Remove(assemblyName, out var initializer))
			{
				return false;
			}

			initializer();
			return true;
		}

		private static bool TryGetDictionaryFactoryByUri(string uri, out Func<ResourceDictionary> factory)
			=> _registeredDictionariesByUri.TryGetValue(uri, out factory)
				|| (HasPendingAssemblyInitializers
					&& RunLazyAssemblyInitializer(GetAssemblyNameFromUri(uri))
					&& _registeredDictionariesByUri.TryGetValue(uri, out factory));

		/// <summary>
		/// The assembly part of an ms-appx:///assembly/path or ms-resource:///Files/assembly/path URI.
		/// </summary>
		private static string GetAssemblyNameFromUri(string uri)
		{
			var rest = uri.StartsWith(XamlFilePathHelper.AppXIdentifier, StringComparison.OrdinalIgnoreCase)
				? uri.AsSpan(XamlFilePathHelper.AppXIdentifier.Length)
				: uri.StartsWith(XamlFilePathHelper.MsResourceFilesPrefix, StringComparison.OrdinalIgnoreCase)
					? uri.AsSpan(XamlFilePathHelper.MsResourceFilesPrefix.Length)
					: default;
			var slash = rest.IndexOf('/');
			return slash > 0 ? rest.Slice(0, slash).ToString() : null;
		}

		internal static bool TryRetrieveDictionaryForSource(Uri source, out ResourceDictionary resourceDictionary)
			=> TryRetrieveDictionaryForSource(source?.AbsoluteUri, out resourceDictionary);

		internal static bool TryRetrieveDictionaryForSource(string absoluteUri, out ResourceDictionary resourceDictionary)
		{
			if (absoluteUri is null)
			{
				resourceDictionary = null;
				return false;
			}

			if (TryGetDictionaryFactoryByUri(absoluteUri, out var factory))
			{
				resourceDictionary = factory();
				return true;
			}

			resourceDictionary = null;
			return false;
		}

		/// <summary>
		/// Looks only at the registrations of <paramref name="alc"/>: a secondary ALC doesn't see the default ALC's dictionaries.
		/// </summary>
		internal static bool TryRetrieveDictionaryForSource(string absoluteUri, AssemblyLoadContext alc, out ResourceDictionary resourceDictionary)
		{
			if (alc is null || alc == AssemblyLoadContext.Default)
			{
				return TryRetrieveDictionaryForSource(absoluteUri, out resourceDictionary);
			}

			Func<ResourceDictionary> factory = null;
			lock (_alcDictionariesLock)
			{
				if (_registeredDictionariesByUriByAlc.TryGetValue(alc, out var alcDict))
				{
					alcDict.TryGetValue(absoluteUri, out factory);
				}
			}

			resourceDictionary = factory?.Invoke();
			return resourceDictionary is not null;
		}

		internal static ResourceDictionary RetrieveDictionaryForFilePath(string filePath)
		{
			if (_registeredDictionariesByFilepath.TryGetValue(filePath, out var func))
			{
				return func();
			}

			return null;
		}

		/// <summary>
		/// Retrieves a resource for a {CustomResource} markup, with the <see cref="CustomXamlResourceLoader"/> currently set.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static T RetrieveCustomResource<T>(string resourceId, string objectType, string propertyName, string propertyType)
		{
			if (CustomXamlResourceLoader.Current == null)
			{
				throw new InvalidOperationException("No custom resource loader set.");
			}

			var resource = CustomXamlResourceLoader.Current.GetResourceInternal(resourceId, objectType, propertyName, propertyType);

			if (resource is T t)
			{
				return t;
			}

			return default(T);
		}

		/// <summary>
		/// Supports the use of StaticResource alias with ResourceKey in Xaml markup.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static object ResolveStaticResourceAlias(string resourceKey, object parseContext)
			=> ResourceDictionary.GetStaticResourceAliasPassthrough(resourceKey, parseContext as XamlParseContext);

		internal static void UpdateSystemThemeBindings(ResourceUpdateReason updateReason) => MasterDictionary.UpdateThemeBindings(updateReason);

		internal static void UpdateSystemColorAndBrushResources(
			IReadOnlyList<ColorAndBrushResourceInfo> resources,
			bool restoreDefaults) =>
			UpdateSystemColorAndBrushResources(MasterDictionary, resources, restoreDefaults);

		internal static void UpdateSystemColorAndBrushResources(
			ResourceDictionary rootDictionary,
			IReadOnlyList<ColorAndBrushResourceInfo> resources,
			bool restoreDefaults = false)
		{
			// An override is only ever recorded while high contrast is active, so restoring defaults
			// while none is recorded cannot change a value. Skipping the walk keeps the HighContrast
			// theme dictionaries lazy, which is what this costs at startup on a normal machine.
			if (restoreDefaults && _highContrastResourceStateCount == 0)
			{
				return;
			}

			var visited = new HashSet<ResourceDictionary>(ReferenceEqualityComparer.Instance);
			UpdateSystemColorAndBrushResourcesCore(rootDictionary, resources, restoreDefaults, visited);
		}

		/// <summary>
		/// Test hook: forgets all recorded high-contrast overrides so tests don't leak state into each other.
		/// </summary>
		internal static void ResetHighContrastResourceStates()
		{
			_highContrastResourceStates.Clear();
			_highContrastResourceStateCount = 0;
		}

		private static void UpdateSystemColorAndBrushResourcesCore(
			ResourceDictionary dictionary,
			IReadOnlyList<ColorAndBrushResourceInfo> resources,
			bool restoreDefaults,
			HashSet<ResourceDictionary> visited)
		{
			if (!visited.Add(dictionary))
			{
				return;
			}

			UpdateHighContrastDictionary(dictionary, "HighContrast", resources, restoreDefaults, visited);
			UpdateHighContrastDictionary(dictionary, "HighContrastBlack", resources, restoreDefaults, visited);
			UpdateHighContrastDictionary(dictionary, "HighContrastWhite", resources, restoreDefaults, visited);
			UpdateHighContrastDictionary(dictionary, "HighContrastCustom", resources, restoreDefaults, visited);

			foreach (var mergedDictionary in dictionary.MergedDictionaries.ToArray())
			{
				UpdateSystemColorAndBrushResourcesCore(mergedDictionary, resources, restoreDefaults, visited);
			}
		}

		private static void UpdateHighContrastDictionary(
			ResourceDictionary dictionary,
			string themeKey,
			IReadOnlyList<ColorAndBrushResourceInfo> resources,
			bool restoreDefaults,
			HashSet<ResourceDictionary> visited)
		{
			if (!dictionary.TryGetThemeDictionary(themeKey, out var themeDictionary))
			{
				return;
			}

			UpdateHighContrastResourcesCore(themeDictionary, resources, restoreDefaults, visited);
		}

		private static void UpdateHighContrastResourcesCore(
			ResourceDictionary themeDictionary,
			IReadOnlyList<ColorAndBrushResourceInfo> resources,
			bool restoreDefaults,
			HashSet<ResourceDictionary> visited)
		{
			if (!visited.Add(themeDictionary))
			{
				return;
			}

			HighContrastResourceState state = null;
			var shouldUpdateResources = !restoreDefaults
				|| _highContrastResourceStates.TryGetValue(themeDictionary, out state);
			if (shouldUpdateResources)
			{
				foreach (var resource in resources)
				{
					var systemColor = Color.FromArgb(
						resource.OverrideAlpha ? byte.MaxValue : (byte)(resource.RgbValue >> 24),
						(byte)(resource.RgbValue >> 16),
						(byte)(resource.RgbValue >> 8),
						(byte)resource.RgbValue);

					if (themeDictionary.ContainsKeyLocal(resource.ColorKey)
						&& themeDictionary.TryGetValue(resource.ColorKey, out var colorValue, shouldCheckSystem: false)
						&& colorValue is Color currentColor)
					{
						state ??= _highContrastResourceStates.GetValue(
							themeDictionary,
							static _ =>
							{
								_highContrastResourceStateCount++;
								return new HighContrastResourceState();
							});
						var targetColor = state.GetTargetColor(
							resource.ColorKey,
							currentColor,
							systemColor,
							restoreDefaults);
						if (currentColor != targetColor)
						{
							themeDictionary[resource.ColorKey] = targetColor;
						}
					}

					if (resource.BrushKey is { } brushKey
						&& themeDictionary.ContainsKeyLocal(brushKey)
						&& themeDictionary.TryGetValue(brushKey, out var brushValue, shouldCheckSystem: false)
						&& brushValue is SolidColorBrush brush)
					{
						state ??= _highContrastResourceStates.GetValue(
							themeDictionary,
							static _ =>
							{
								_highContrastResourceStateCount++;
								return new HighContrastResourceState();
							});
						var targetColor = state.GetTargetColor(
							brushKey,
							brush.Color,
							systemColor,
							restoreDefaults);
						if (brush.Color != targetColor)
						{
							brush.Color = targetColor;
						}
					}
				}

				if (restoreDefaults && state is not null && _highContrastResourceStates.Remove(themeDictionary))
				{
					_highContrastResourceStateCount--;
				}
			}

			foreach (var mergedDictionary in themeDictionary.MergedDictionaries.ToArray())
			{
				UpdateHighContrastResourcesCore(mergedDictionary, resources, restoreDefaults, visited);
			}
		}

		private static readonly string[] _accentThemeKeys = ["Default", "Light", "HighContrast"];
		private static ResourceDictionary _accentColorDictionary;

		/// <summary>
		/// Applies the accent entries of FrameworkTheming's color and brush list to the system resources.
		/// </summary>
		/// <remarks>
		/// MUX's CCoreServices::UpdateColorAndBrushResources writes every entry into a dedicated system colors
		/// dictionary. Uno's system resources are per-theme XAML values instead, and its Win32 system colors are
		/// only live under high contrast (see <see cref="UpdateSystemColorAndBrushResources(IReadOnlyList{ColorAndBrushResourceInfo}, bool)"/>).
		/// The accent entries, the only ones that keep their own alpha, apply in every theme. Must run after
		/// the high contrast pass, which can restore stale accent values into the HighContrast dictionary.
		/// </remarks>
		internal static void UpdateSystemAccentColorAndBrushResources(IReadOnlyList<ColorAndBrushResourceInfo> resources)
		{
			if (FindAccentColorDictionary() is not { } accentDictionary)
			{
				return;
			}

			foreach (var themeKey in _accentThemeKeys)
			{
				if (!accentDictionary.TryGetThemeDictionary(themeKey, out var themeDictionary))
				{
					continue;
				}

				foreach (var resource in resources)
				{
					if (resource.OverrideAlpha)
					{
						continue;
					}

					var color = Color.FromArgb(
						(byte)(resource.RgbValue >> 24),
						(byte)(resource.RgbValue >> 16),
						(byte)(resource.RgbValue >> 8),
						(byte)resource.RgbValue);

					themeDictionary[resource.ColorKey] = color;

					// Like MUX, the brush is recreated rather than mutated: {ThemeResource} users re-resolve
					// during the theme walk, {StaticResource} users keep the previous brush.
					if (resource.BrushKey is { } brushKey)
					{
						themeDictionary[brushKey] = new SolidColorBrush(color);
					}
				}
			}

			accentDictionary.InvalidateNotFoundCache(true);
		}

		private static ResourceDictionary FindAccentColorDictionary()
		{
			if (_accentColorDictionary is not null)
			{
				return _accentColorDictionary;
			}

			for (var mergedIndex = 0; mergedIndex < MasterDictionary.MergedDictionaries.Count; mergedIndex++)
			{
				var merged = MasterDictionary.MergedDictionaries[mergedIndex];

				if (merged.TryGetThemeDictionary("Default", out var themeDictionary)
					&& themeDictionary.ContainsKeyLocal("SystemAccentColor"))
				{
					return _accentColorDictionary = merged;
				}
			}

			return null;
		}

		private sealed class HighContrastResourceState
		{
			private readonly Dictionary<string, Color> _baselineColors = new(StringComparer.Ordinal);
			private readonly Dictionary<string, Color> _lastAppliedColors = new(StringComparer.Ordinal);

			public Color GetTargetColor(
				string resourceKey,
				Color currentColor,
				Color systemColor,
				bool restoreDefault)
			{
				if (!_baselineColors.TryGetValue(resourceKey, out var baselineColor)
					|| (_lastAppliedColors.TryGetValue(resourceKey, out var lastAppliedColor)
						&& currentColor != lastAppliedColor))
				{
					baselineColor = currentColor;
					_baselineColors[resourceKey] = baselineColor;
				}

				var targetColor = restoreDefault ? baselineColor : systemColor;
				_lastAppliedColors[resourceKey] = targetColor;
				return targetColor;
			}
		}

		/// <summary>
		/// Sets the ambient ALC context for resource resolution and returns an <see cref="IDisposable"/>
		/// that restores the previous context when disposed.
		/// </summary>
		/// <param name="alc">The <see cref="AssemblyLoadContext"/> to use for resource resolution.</param>
		/// <returns>An <see cref="IDisposable"/> that restores the previous ALC context.</returns>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static IDisposable SetResolutionContext(AssemblyLoadContext alc)
		{
			var previous = _currentResolutionAlc;
			_currentResolutionAlc = alc;
			return new ResolutionContextScope(previous);
		}

		private sealed class ResolutionContextScope : IDisposable
		{
			private readonly AssemblyLoadContext _previous;

			public ResolutionContextScope(AssemblyLoadContext previous)
				=> _previous = previous;

			public void Dispose()
				=> _currentResolutionAlc = _previous;
		}
	}
}
