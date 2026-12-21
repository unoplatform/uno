#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Uno.Collections;
using System.ComponentModel;
using Uno.UI.DataBinding;
using Uno.UI.Xaml.Markup;
using Windows.ApplicationModel.Resources;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Uno.UI.Helpers
{
	/// <summary>
	/// Runs one of the blocks that generated code applies to the objects it creates, selected by <paramref name="id"/>.
	/// </summary>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public delegate void XamlApplyDispatcher(int id, object instance, NameScope nameScope, TemplateMaterializationSettings? settings, object? owner);

	/// <summary>
	/// A set of Uno specific markup helpers
	/// </summary>
	public static class MarkupHelper
	{
		private static WeakAttachedDictionary<object, string>? _weakProperties;

		private static WeakAttachedDictionary<object, string> WeakProperties
			=> _weakProperties ??= new();

		/// <summary>
		/// Sets the x:Uid member on a element implementing <see cref="IXUidProvider"/>
		/// </summary>
		/// <param name="target">The target object</param>
		/// <param name="uid">The new uid to set</param>
		public static void SetXUid(object target, string uid)
		{
			if (target is IXUidProvider provider)
			{
				provider.Uid = uid;
			}
		}

		/// <summary>
		/// Sets the x:Name of an element implementing <see cref="IXNameProvider"/>, whose Name property is get-only.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void SetXName(object target, string name)
		{
			if (target is IXNameProvider provider)
			{
				provider.SetXName(name);
			}
		}

		/// <summary>
		/// Gets the Uid defined via <see cref="SetXUid(object, string)"/>
		/// </summary>
		/// <param name="target">The target object</param>
		/// <returns>A the x:Uid value</returns>
		public static string GetXUid(object target)
			=> target is IXUidProvider provider ? provider.Uid : "";

		/// <summary>
		/// Gets a resource string for an x:Uid bound property.
		/// </summary>
		/// <remarks>
		/// Returns null when the resource is an empty string.
		/// </remarks>
		public static string? GetResourceStringForXUid(string viewName, string resourceName)
		{
			var loader = viewName is not null
				? ResourceLoader.GetForCurrentView(viewName)
				: ResourceLoader.GetForCurrentView();

			return loader.GetString(resourceName) is { Length: > 0 } value
						? value
						: null;
		}

		/// <summary>
		/// Sets a builder for markup-lazy properties in <see cref="VisualState"/>
		/// </summary>
		public static void SetVisualStateLazy(VisualState target, Action builder)
			=> target.LazyBuilder = builder;

		/// <summary>
		/// Sets a builder for markup-lazy properties in <see cref="VisualTransition"/>
		/// </summary>
		public static void SetVisualTransitionLazy(VisualTransition target, Action builder)
			=> target.LazyBuilder = builder;

		/// <summary>
		/// Sets the case of a dispatch method that builds the markup-lazy properties of a <see cref="VisualState"/>.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void SetVisualStateLazy(VisualState target, XamlApplyDispatcher dispatcher, int id, NameScope nameScope, TemplateMaterializationSettings? settings, object? owner)
			=> target.LazyBuilder = () => dispatcher(id, target, nameScope, settings, owner);

		/// <summary>
		/// Sets the case of a dispatch method that builds the markup-lazy properties of a <see cref="VisualTransition"/>.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void SetVisualTransitionLazy(VisualTransition target, XamlApplyDispatcher dispatcher, int id, NameScope nameScope, TemplateMaterializationSettings? settings, object? owner)
			=> target.LazyBuilder = () => dispatcher(id, target, nameScope, settings, owner);

		public static IXamlServiceProvider CreateParserContext(object? target, Type propertyDeclaringType, string propertyName, [DynamicallyAccessedMembers(ProvideValueTargetProperty.TypeRequirements)] Type propertyType)
			=> CreateParserContext(target, propertyDeclaringType, propertyName, propertyType, null);

		public static IXamlServiceProvider CreateParserContext(object? target, Type propertyDeclaringType, string propertyName, [DynamicallyAccessedMembers(ProvideValueTargetProperty.TypeRequirements)] Type propertyType, object? rootObject)
			=> new XamlServiceProviderContext
			{
				TargetObject = target,
				TargetProperty = new ProvideValueTargetProperty
				{
					DeclaringType = propertyDeclaringType,
					Name = propertyName,
					Type = propertyType,
				},
				RootObject = rootObject,
			};

		/// <summary>
		/// Name of the weak property carrying the XAML declaration site of an object that is not a
		/// <see cref="FrameworkElement"/> — a Style, a template, a VisualState, a ResourceDictionary.
		/// A <see cref="FrameworkElement"/> carries the same information as its DebugParseContext
		/// (set through <c>FrameworkElementHelper.SetBaseUri</c>) instead.
		/// </summary>
		/// <remarks>
		/// The value is emitted by the XAML generator when Hot Reload code generation is enabled, in the
		/// form <c>file:///&lt;path&gt;#L&lt;line&gt;:&lt;position&gt;</c> — an absolute build-machine path
		/// with '\' replaced by '/', then a fragment naming the 1-based line and position of the element.
		/// An already-rooted path yields four slashes (<c>file:////home/…</c>), as the scheme's three are
		/// followed by the path's own leading separator.
		/// <para>
		/// Read the fragment from the END of the value: a path is free to contain '#' — including the
		/// sequence "#L" (a "C#Lib" folder, say) — so a parser that splits on the first occurrence
		/// mis-reads such a path, and one that splits on every occurrence fails outright.
		/// </para>
		/// <para>
		/// The value is not URI-escaped beyond the separator replacement: spaces and non-ASCII
		/// characters appear verbatim, so it must not be handed to a URI parser as-is. Stripping the
		/// <c>file:///</c> prefix and the trailing fragment yields the key of the embedded XAML sources
		/// provider (compared with <see cref="StringComparison.OrdinalIgnoreCase"/>).
		/// </para>
		/// <para>
		/// Not a <c>const</c> deliberately: a consumer compiled against one Uno.UI would otherwise bake
		/// the literal in, and keep it if the name ever changed — the drift this single declaration
		/// exists to prevent. The name itself lives in <c>XamlFilePathHelper</c>, which is linked into
		/// the generator that emits it.
		/// </para>
		/// </remarks>
		internal static readonly string OriginalSourceLocationPropertyName = Uno.UI.Xaml.XamlFilePathHelper.OriginalSourceLocationPropertyName;

		/// <summary>
		/// Attaches a property to an object, using a weak reference.
		/// </summary>
		/// <remarks>This helper is mainly used for XAML Hot Reload</remarks>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void SetElementProperty<TInstance>(object target, string propertyName, TInstance value)
			=> WeakProperties.SetValue(target, propertyName, value);

		/// <summary>
		/// Gets a property to an object, using a weak reference.
		/// </summary>
		/// <remarks>This helper is mainly used for XAML Hot Reload</remarks>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static TInstance? GetElementProperty<TInstance>(object target, string propertyName)
			=> WeakProperties.GetValue<TInstance>(target, propertyName);

		/// <summary>
		/// Applies the materialization settings to a member created from a <see cref="FrameworkTemplate"/>.
		/// </summary>
		/// <remarks>
		/// Null-safe entry point for generated XAML; the behavior itself lives on the settings. Called once
		/// per template member, so it is also the place to add materialization diagnostics.
		/// </remarks>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void OnTemplateMemberCreated(DependencyObject target, TemplateMaterializationSettings? settings)
			=> settings?.OnMemberCreated(target);

		/// <summary>
		/// Binds <paramref name="property"/> to <paramref name="path"/> on the templated parent, as a
		/// <c>{TemplateBinding}</c> with no other option does.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void SetTemplateBinding(DependencyObject target, DependencyProperty property, string path)
			=> global::Microsoft.UI.Xaml.Data.BindingOperations.SetBinding(
				target,
				property,
				new global::Microsoft.UI.Xaml.Data.Binding { Path = path, RelativeSource = new global::Microsoft.UI.Xaml.Data.RelativeSource(global::Microsoft.UI.Xaml.Data.RelativeSourceMode.TemplatedParent) });

		/// <summary>
		/// Sets the name and the subject of the element a timeline targets.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void SetStoryboardTarget(global::Microsoft.UI.Xaml.Media.Animation.Timeline timeline, string targetName, global::Microsoft.UI.Xaml.Data.ElementNameSubject target)
		{
			global::Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetName(timeline, targetName);
			global::Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(timeline, target);
		}

		/// <summary>
		/// Creates the target of a visual state setter from an element and a property path.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static TargetPropertyPath CreateTargetPropertyPath(object target, string path)
			=> new TargetPropertyPath(target, path);

		/// <summary>
		/// Creates a visual state setter of a template.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static Setter CreateSetter(global::Microsoft.UI.Xaml.Data.ElementNameSubject target, string path, object? value, TemplateMaterializationSettings? settings)
		{
			var setter = new Setter { Target = new TargetPropertyPath(target, path), Value = value };
			settings?.OnMemberCreated(setter);
			return setter;
		}

		/// <summary>
		/// Creates a visual state setter of a template whose value is a <c>{ThemeResource}</c>.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static Setter CreateThemeResourceSetter(
			global::Microsoft.UI.Xaml.Data.ElementNameSubject target,
			string path,
			string resourceKey,
			object parseContext,
			NameScope nameScope,
			TemplateMaterializationSettings? settings)
		{
			var setter = new Setter { Target = new TargetPropertyPath(target, path) };
			global::Uno.UI.Helpers.Xaml.SetterExtensions.ApplyThemeResourceUpdateValues(setter, resourceKey, parseContext, isTheme: true, isHotReload: false);
			settings?.OnMemberCreated(setter);
			NameScope.SetNameScope(setter, nameScope);
			setter.Value = ResourceResolverSingleton.Instance.ResolveResourceStatic(resourceKey, parseContext);
			return setter;
		}

		/// <summary>
		/// Creates a template's object animation with a single discrete key frame.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static global::Microsoft.UI.Xaml.Media.Animation.ObjectAnimationUsingKeyFrames CreateObjectAnimation(
			global::Microsoft.UI.Xaml.Data.ElementNameSubject target,
			string targetName,
			string targetProperty,
			long keyTimeTicks,
			object? value,
			TemplateMaterializationSettings? settings)
			=> CreateObjectAnimation(
				target,
				targetName,
				targetProperty,
				new global::Microsoft.UI.Xaml.Media.Animation.DiscreteObjectKeyFrame { KeyTime = TimeSpan.FromTicks(keyTimeTicks), Value = value },
				settings);

		/// <summary>
		/// Creates a template's object animation with a single discrete key frame whose value is a <c>{ThemeResource}</c>.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static global::Microsoft.UI.Xaml.Media.Animation.ObjectAnimationUsingKeyFrames CreateThemeResourceObjectAnimation(
			global::Microsoft.UI.Xaml.Data.ElementNameSubject target,
			string targetName,
			string targetProperty,
			long keyTimeTicks,
			string resourceKey,
			object parseContext,
			NameScope nameScope,
			TemplateMaterializationSettings? settings,
			ref List<DependencyObject>? trackedComponents)
		{
			var keyFrame = new global::Microsoft.UI.Xaml.Media.Animation.DiscreteObjectKeyFrame { KeyTime = TimeSpan.FromTicks(keyTimeTicks) };
			settings?.OnMemberCreated(keyFrame);
			(trackedComponents ??= new()).Add(keyFrame);
			NameScope.SetNameScope(keyFrame, nameScope);
			ResourceResolverSingleton.Instance.ApplyResource(
				keyFrame,
				global::Microsoft.UI.Xaml.Media.Animation.ObjectKeyFrame.ValueProperty,
				resourceKey,
				isThemeResourceExtension: true,
				isHotReloadSupported: false,
				context: parseContext);

			return CreateObjectAnimation(target, targetName, targetProperty, keyFrame, settings);
		}

		private static global::Microsoft.UI.Xaml.Media.Animation.ObjectAnimationUsingKeyFrames CreateObjectAnimation(
			global::Microsoft.UI.Xaml.Data.ElementNameSubject target,
			string targetName,
			string targetProperty,
			global::Microsoft.UI.Xaml.Media.Animation.ObjectKeyFrame keyFrame,
			TemplateMaterializationSettings? settings)
		{
			var animation = new global::Microsoft.UI.Xaml.Media.Animation.ObjectAnimationUsingKeyFrames();
			animation.KeyFrames.Add(keyFrame);
			settings?.OnMemberCreated(animation);
			SetStoryboardTarget(animation, targetName, target);
			global::Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(animation, targetProperty);
			return animation;
		}

		/// <summary>
		/// Updates the resource bindings of the components that helpers tracked for a template, once it is loaded.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void UpdateResourceBindings(List<DependencyObject>? trackedComponents)
		{
			if (trackedComponents is not null)
			{
				foreach (var component in trackedComponents)
				{
					global::Uno.UI.Xaml.BindingHelper.UpdateResourceBindings(component);
				}
			}
		}

		/// <summary>
		/// Registers a named template element in its name scope and makes it the instance of its subject.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void RegisterName(NameScope nameScope, global::Microsoft.UI.Xaml.Data.ElementNameSubject subject, string name, object instance)
		{
			nameScope.RegisterName(name, instance);
			subject.ElementInstance = instance;
		}

		/// <summary>
		/// Sets the parent of a <see cref="DependencyObject"/> that was created outside its owner's normal
		/// content-property assignment path -- for example, an item added by generated code to a collection
		/// property -- so that it inherits DataContext and other ambient/inherited properties from
		/// <paramref name="parent"/> as though it had been parsed as part of the declaration.
		/// Passing <see langword="null"/> detaches the object, clearing the inherited values.
		/// </summary>
		/// <remarks>
		/// <see cref="DependencyObject"/>'s Parent is internal -- WinUI has no equivalent public member, as its
		/// Parent is computed by the engine from the live visual tree -- so generated code, which compiles into
		/// the consuming app's assembly, reaches it through this helper.
		/// </remarks>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void SetParent(DependencyObject target, object? parent)
			=> target.SetParent(parent);

		/// <summary>
		/// Creates a <see cref="DataTemplate"/> from a factory.
		/// </summary>
		/// <remarks>
		/// The builder constructors are internal (WinUI exposes none), so generated XAML -- which compiles into
		/// the consuming app's assembly -- reaches them through these helpers.
		/// </remarks>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static DataTemplate CreateDataTemplate(object? owner, FrameworkTemplateBuilder? factory) => new(owner, factory);

		/// <summary>
		/// Creates a <see cref="ControlTemplate"/> from a factory. See <see cref="CreateDataTemplate"/>.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static ControlTemplate CreateControlTemplate(object? owner, FrameworkTemplateBuilder? factory) => new(owner, factory);

		/// <summary>
		/// Creates an <see cref="ItemsPanelTemplate"/> from a factory. See <see cref="CreateDataTemplate"/>.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static ItemsPanelTemplate CreateItemsPanelTemplate(object? owner, FrameworkTemplateBuilder? factory) => new(owner, factory);

		/// <summary>
		/// Creates a <see cref="FrameworkTemplate"/> from a factory. See <see cref="CreateDataTemplate"/>.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static FrameworkTemplate CreateFrameworkTemplate(object? owner, FrameworkTemplateBuilder? factory) => new(owner, factory);

		/// <summary>
		/// Helper for XAML code generation. Not intended to be used in apps outside of XAML generator.
		/// </summary>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static ResourceDictionary AddMergedDictionaries(this ResourceDictionary dictionary, params ResourceDictionary[] mergedDictionaries)
		{
			foreach (var mergedDictionary in mergedDictionaries)
			{
				dictionary.MergedDictionaries.Add(mergedDictionary);
			}

			return dictionary;
		}
	}
}
