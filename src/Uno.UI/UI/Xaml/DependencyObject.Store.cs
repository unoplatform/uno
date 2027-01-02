#nullable enable

using System;
using Uno.UI.DataBinding;
using System.Collections.Generic;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.Diagnostics.Eventing;
using Uno.Disposables;
using System.Linq;
using System.Threading;
using Uno.Collections;
using System.Runtime.CompilerServices;
using System.Diagnostics;
using Microsoft.UI.Xaml.Data;
using Uno.UI;
using System.Collections;
using System.Globalization;
using Windows.ApplicationModel.Calls;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Xaml.Core;
using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.UI.Xaml
{
	/// <summary>
	/// Defines a delegate to be called when a property value changes.
	/// </summary>
	/// <param name="property">The property being changed</param>
	/// <param name="args">The arguments for the changes of the property</param>
	public delegate void ExplicitPropertyChangedCallback(ManagedWeakReference instance, DependencyProperty property, DependencyPropertyChangedEventArgs args);

	/// <summary>
	/// Defines a delegate to be called when the parent of a <see cref="DependencyObject"/> changes.
	/// </summary>
	/// <param name="instance">The DependencyObject instance being updated</param>
	/// <param name="key">An optional key passed as a parameter to <see cref="DependencyObject.RegisterParentChangedCallback(object, ParentChangedCallback)"/>.</param>
	/// <param name="args">The arguments of the change</param>
	internal delegate void ParentChangedCallback(object instance, object? key, DependencyObjectParentChangedEventArgs args);

	/// <summary>
	/// Defines a Dependency Object
	/// </summary>
	public partial class DependencyObject
	{
		internal static class DependencyObjectTraceProvider
		{
			public static readonly Guid Id = new Guid(0x430FC851, 0xE917, 0x4587, 0xAF, 0x7B, 0x5A, 0x1C, 0xE5, 0xA1, 0x94, 0x1D);
			public const int GetValue = 1;
			public const int SetValueStart = 2;
			public const int SetValueStop = 3;
			public const int CreationTask = 4;
			public const int DataContextChangedStart = 5;
			public const int DataContextChangedStop = 6;
		}

		private static readonly IEventProvider _trace = Tracing.Get(DependencyObjectTraceProvider.Id);

		// Created on first use, so data-only objects (Binding, Setter, ...) that never touch a DP don't pay for it.
		private DependencyPropertyDetailsCollection? _properties;

		private DependencyPropertyDetailsCollection Properties
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _properties ?? CreateProperties();
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private DependencyPropertyDetailsCollection CreateProperties()
		{
			var properties = new DependencyPropertyDetailsCollection(this, _dataContextProperty);
			if (_bindingsSuspended)
			{
				properties.SuspendBindings();
			}

			return _properties = properties;
		}

		// Null for a non-FrameworkElement owner, which has no DataContext property.
		private DependencyPropertyDetails? DataContextPropertyDetails
			=> _dataContextProperty is null ? null : Properties.DataContextPropertyDetails;

		private DependencyPropertyDetailsCollection.AllDetails AllPropertyDetails
			=> _properties?.GetAllDetails() ?? new(null, null, Array.Empty<DependencyPropertyDetails?>());
		private ResourceBindingCollection? _resourceBindings;
		private ThemeResourceMap? _themeResources;

		private DependencyProperty _parentDataContextProperty = FrameworkElement.DataContextProperty;

		private ImmutableList<ExplicitPropertyChangedCallback> _genericCallbacks = ImmutableList<ExplicitPropertyChangedCallback>.Empty;
		// The children inherited properties propagate to.
		private ChildStoreList? _childrenStores;
		private ImmutableList<ParentChangedCallback> _parentChangedCallbacks = ImmutableList<ParentChangedCallback>.Empty;

		/// <summary>
		/// Cached VisualTree pointer, matching WinUI's CDependencyObject::m_pVisualTree.
		/// Set during Enter when the element enters the live tree.
		/// </summary>
		private ManagedWeakReference? _visualTreeCacheWeakReference;

		private readonly Type _originalObjectType;
		private InheritedPropertiesDisposable _inheritedProperties;
		private ManagedWeakReference? _parentRef;
		private object? _hardParentRef;
		private Dictionary<DependencyProperty, ManagedWeakReference>? _inheritedForwardedProperties;
		private Stack<DependencyPropertyValuePrecedences?>? _overriddenPrecedences;

		private static long _propertyChangedToken;
		private Dictionary<long, IDisposable>? _propertyChangedTokens;

		private bool _registeringInheritedProperties;
		private bool _unregisteringInheritedProperties;
		/// <summary>
		/// An ancestor store is unregistering inherited properties.
		/// </summary>
		private bool _parentUnregisteringInheritedProperties;
		/// <summary>
		/// Is a theme-bound value currently being set?
		/// </summary>
		private bool _isSettingPersistentResourceBinding;
		/// <summary>
		/// The theme last to apply theme bindings on this object and its children.
		/// </summary>
		private SpecializedResourceDictionary.ResourceKey? _themeLastUsed;

		private InheritedPropertiesDisposable? InheritedProperties
		{
			get => _inheritedProperties.IsActive ? _inheritedProperties : null;
			set
			{
				if (_inheritedProperties.IsActive)
				{
					_inheritedProperties.Dispose();
				}

				_inheritedProperties = value ?? default;
			}
		}

		/// <summary>
		/// Where this object sits in its parent's <see cref="ChildStoreList"/>, kept by that list.
		/// </summary>
		internal int ChildStoreSlot { get; set; }

		/// <summary>
		/// Provides the parent Dependency Object of this dependency object
		/// </summary>
		/// <remarks>
		/// This property is an <see cref="object"/> as the parent of a <see cref="DependencyObject"/> may
		/// not always be another <see cref="DependencyObject"/>, particularly in the case of the root element.
		/// </remarks>
		internal object? Parent
		{
			get => _hardParentRef ?? _parentRef?.Target;
			set
			{
				if (
					!ReferenceEquals(_parentRef?.Target, value)
					|| (_parentRef != null && value is null)
				)
				{
					DisableHardReferences();

					var previousParent = _parentRef?.Target;

					if (_parentRef != null)
					{
						WeakReferencePool.ReturnWeakReference(this, _parentRef);
					}

					_parentRef = null;

					if (value != null)
					{
						_parentRef = WeakReferencePool.RentWeakReference(this, value);
					}

					InheritedProperties = null;

					if (value is DependencyObject parentProvider)
					{
						TryRegisterInheritedProperties(parentProvider);
					}
					else if (_dataContextProperty is null)
					{
						// A non-FE store has no DataContextProperty for the DP-inheritance system to reset on detach,
						// so its cached mentor/parent DataContext would persist — leaking the owner's DataContext through
						// any object kept alive past detach (e.g. a shared ContextFlyout holding the target's ViewModel).
						ApplyDataContext(null);
					}

					OnParentChanged(previousParent, value);
				}
			}
		}

		/// <summary>
		/// Gets or sets the cached VisualTree for this DependencyObject.
		/// Matches WinUI's CDependencyObject::GetVisualTree/SetVisualTree.
		/// </summary>
		internal VisualTree? VisualTreeCache
		{
			get => _visualTreeCacheWeakReference?.IsDisposed == false
				? _visualTreeCacheWeakReference.Target as VisualTree
				: null;
			set
			{
				if (_visualTreeCacheWeakReference is not null)
				{
					WeakReferencePool.ReturnWeakReference(this, _visualTreeCacheWeakReference);
				}

				_visualTreeCacheWeakReference = value is not null
					? WeakReferencePool.RentWeakReference(this, value)
					: null;

				// The layout-rounding scale an element remembered came from its old tree.
				global::Uno.UI.Xaml.Core.Scaling.RootScale.BumpScaleEpoch();
			}
		}

		static DependencyObject()
		{
			InitializeStaticBinder();
		}

		/// <summary>
		/// This is used by HotReload so that type replacement doesn't cause property values to be lost.
		/// </summary>
		internal void ClonePropertiesToAnotherStoreForHotReload(DependencyObject otherStore)
		{
			_properties?.CloneToForHotReload(otherStore.Properties, this, otherStore);
		}

		public DependencyObject()
			: this(originalObject: null)
		{
		}

		/// <summary>
		/// Initializes the dependency-property store for this object, resolving its DataContext property
		/// automatically: <see cref="FrameworkElement.DataContextProperty"/> for a <see cref="FrameworkElement"/>,
		/// otherwise none (DataContext is a FrameworkElement-only property).
		/// </summary>
		/// <param name="originalObject">
		/// Non-null only for <see cref="AttachedDependencyObject"/>, which fronts a foreign (non-DO) owner whose
		/// type and DataContext drive the store. It is passed here so initialization sees it during base
		/// construction (the attached object's own Owner field isn't assigned until this base ctor returns).
		/// </param>
		[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "normal flow of operation")]
		private protected DependencyObject(object? originalObject)
		{
			var effectiveOwner = originalObject ?? this;
			_originalObjectType = effectiveOwner.GetType();
			_dataContextProperty = effectiveOwner is FrameworkElement ? FrameworkElement.DataContextProperty : null;

			// FrameworkTemplate and Style have no DataContext in WinUI and are usually shared (resources), so they
			// must never cache an inherited DataContext, whichever path (bindable child, collection item, parent
			// propagation) delivers it: the shared instance would keep that DataContext alive.
			if (IsDataContextIsolatedValue(effectiveOwner))
			{
				_inheritanceContextEnabled = false;
			}

			__InitializeBinder();

			if (_trace.IsEnabled)
			{
				_trace.WriteEvent(
					DependencyObjectTraceProvider.CreationTask,
					new object[] { GetHashCode(), _originalObjectType.Name }
				);
			}
		}

		// DependencyObject is deliberately not finalizable: it is the most-instantiated type in the
		// framework, and nothing it owns needs finalization. The pooled weak handles it rents are freed
		// by ManagedGCHandle's own finalizer, and the property details it holds are plain managed state.

		/// <summary>
		/// Determines if the dependency object automatically registers for inherited
		/// properties such as <see cref="DataContextProperty"/>.
		/// </summary>
		/// <remarks>
		/// This is used to avoid propagating the DataContext property
		/// for types that commonly do not expose inherited properties, such as visual states.
		/// </remarks>
		internal bool IsAutoPropertyInheritanceEnabled { get; set; } = true;

		/// <summary>
		/// Set when this object is stored as a value in a <see cref="ResourceDictionary"/>. Such resources must not
		/// inherit/cache the <see cref="DataContextProperty"/> from the subtree they are applied into (this matches
		/// WinUI, where resources have no DataContext).
		/// </summary>
		/// <remarks>
		/// A shared resource (e.g. a brush or shape in a <c>GlobalStaticResources</c> singleton) is rooted by a
		/// long-lived dictionary, yet it is pulled into many short-lived subtrees via <c>{StaticResource}</c>/
		/// <c>{ThemeResource}</c>. If it cached the inherited DataContext of one such subtree, the resource would
		/// keep that DataContext (and everything it transitively references) alive forever. When the subtree lives
		/// in a collectible <see cref="System.Runtime.Loader.AssemblyLoadContext"/> (e.g. a previewed app), that
		/// retention pins the whole context and prevents it from unloading. Only DataContext is blocked; other
		/// inherited properties (FlowDirection, theme, …) still propagate so resource visuals render correctly.
		/// </remarks>
		internal bool IsResourceDictionaryItem
		{
			get => (_storeFlags & StoreFlags.IsResourceDictionaryItem) != 0;
			set => _storeFlags = value
				? _storeFlags | StoreFlags.IsResourceDictionaryItem
				: _storeFlags & ~StoreFlags.IsResourceDictionaryItem;
		}

		// Single-byte bitfield for boolean per-store flags. A DependencyObject is allocated once per
		// DependencyObject, so per-instance size matters; folding flags here keeps that footprint flat as
		// more are added. Prefer extending StoreFlags over introducing new standalone bool fields.
		[Flags]
		private enum StoreFlags : byte
		{
			None = 0,
			IsResourceDictionaryItem = 1 << 0,
		}

		private StoreFlags _storeFlags;

		/// <summary>
		/// Returns the current effective value of a dependency property from a DependencyObject.
		/// </summary>
		/// <param name="property">The <see cref="DependencyProperty" /> identifier of the property for which to retrieve the value. </param>
		/// <returns>Returns the current effective value.</returns>
		internal object? GetValueInternal(DependencyProperty property)
		{
			WritePropertyEventTrace(DependencyObjectTraceProvider.GetValue, property, null);

			ValidatePropertyOwner(property);

			if (property.IsPropMethodCall)
			{
				return GetValueFromMethodCall(property);
			}

			if (DataContextPropertyDetails?.Property == property)
			{
				// Historically, we didn't have this fast path for default value.
				// We add this to maintain the original behavior in GetValue(DependencyPropertyDetails) overload.
				// This should be revisited in future.
				TryRegisterInheritedProperties(force: true);
			}

			DependencyPropertyDetails? propertyDetails = _properties?.FindPropertyDetails(property);
			if (propertyDetails is null)
			{
				// Performance: Avoid force-creating DependencyPropertyDetails when not needed.
				return GetDefaultValue(property);
			}

			return propertyDetails.CurrentHighestValuePrecedence == DependencyPropertyValuePrecedences.DefaultValue
				? GetDefaultValue(propertyDetails.Property)
				: propertyDetails.GetEffectiveValue();
		}

		/// <summary>
		/// Returns the local value of a dependency property, if a local value is set.
		/// </summary>
		/// <param name="property">The dependency property to get</param>
		/// <returns></returns>
		internal object? ReadLocalValueInternal(DependencyProperty property)
		{
			var details = _properties?.FindPropertyDetails(property);
			if (property == _dataContextProperty)
			{
				TryRegisterInheritedProperties(force: true);
			}

			if (details?.GetBaseValueSource() == DependencyPropertyValuePrecedences.Local)
			{
				// For PropMethodCall DPs, the authoritative local value is on the backing field
				// via the method delegate. However, when ModifiedValue exists (coercion/animation
				// active), the backing field holds the effective (coerced/animated) value, while
				// the real local base value is preserved in DependencyPropertyDetails via
				// ModifiedValue — so we must fall through to details.GetBaseValue() in that case.
				if (property.IsPropMethodCall && details.GetModifiedValue() is null)
				{
					return GetValueFromMethodCall(property);
				}

				return details.GetBaseValue();
			}

			return DependencyProperty.UnsetValue;
		}

		internal object? ReadInheritedValueOrDefaultValue(DependencyProperty property)
		{
			var details = _properties?.FindPropertyDetails(property);
			if (property == _dataContextProperty)
			{
				TryRegisterInheritedProperties(force: true);
			}

			if (details is null)
			{
				return GetDefaultValue(property);
			}

			var inheritedValue = details.GetInheritedValue();
			return inheritedValue == DependencyProperty.UnsetValue ? GetDefaultValue(property) : inheritedValue;
		}

		/// <summary>
		/// Returns the local value of a dependency property, if a local value is set.
		/// </summary>
		/// <param name="property">The dependency property to get</param>
		/// <returns></returns>
		internal object? GetAnimationBaseValueInternal(DependencyProperty property)
		{
			var (modifiedValue, details) = GetModifiedValue(property);
			if (modifiedValue?.IsAnimated == true)
			{
				if (property == _dataContextProperty)
				{
					TryRegisterInheritedProperties(force: true);
				}

				if (details!.GetBaseValueSource() == DependencyPropertyValuePrecedences.DefaultValue)
				{
					return GetDefaultValue(property);
				}

				return modifiedValue.GetBaseValue();
			}

			return GetValue(property);
		}

		private (ModifiedValue? modifiedValue, DependencyPropertyDetails? details) GetModifiedValue(DependencyProperty property)
		{
			var details = _properties?.FindPropertyDetails(property);
			if (details is null)
			{
				return (null, null);
			}

			return (details.GetModifiedValue(), details);
		}

		private object? GetValue(DependencyPropertyDetails propertyDetails)
		{
			if (propertyDetails.Property.IsPropMethodCall)
			{
				return GetValueFromMethodCall(propertyDetails.Property);
			}

			if (propertyDetails == DataContextPropertyDetails)
			{
				TryRegisterInheritedProperties(force: true);
			}

			return propertyDetails.CurrentHighestValuePrecedence == DependencyPropertyValuePrecedences.DefaultValue
				? GetDefaultValue(propertyDetails.Property)
				: propertyDetails.GetEffectiveValue();
		}

		private object? GetValueFromMethodCall(DependencyProperty property)
		{
			Debug.Assert(property.IsPropMethodCall);
			Debug.Assert(property.Metadata is FrameworkPropertyMetadata);
			var propMethodCall = Unsafe.As<FrameworkPropertyMetadata>(property.Metadata).PropMethodCall;
			Debug.Assert(propMethodCall is not null);
			return propMethodCall(ActualInstance, isGet: true, valueToSet: null);
		}

		// Whether a change of the property reaches anything: a callback on it or on every property, or a binding on it.
		internal bool HasPropertyChangedListeners(DependencyProperty property)
			=> _genericCallbacks.Data.Length > 0
				|| property.Metadata.HasPropertyChanged
				|| _properties?.FindPropertyDetails(property) is { } details && (details.HasPropertyChangedCallbacks || details.GetBinding() is not null);

		// Raises the change of a property-method property, whose value the store doesn't hold, as a set would.
		internal void NotifyComputedPropertyChanged(DependencyProperty property, object? oldValue, object? newValue)
		{
			Debug.Assert(property.IsPropMethodCall);
			// Nothing to lay out, inherit, parent or copy to a backing field: InvokeCallbacks only raises the change.
			Debug.Assert(property.Metadata is FrameworkPropertyMetadata { Options: FrameworkPropertyMetadataOptions.Default, BackingFieldUpdateCallback: null });

			if (AreDifferent(oldValue, newValue))
			{
				InvokeCallbacks(
					ActualInstance,
					property,
					Properties.GetPropertyDetails(property),
					oldValue,
					DependencyPropertyValuePrecedences.Local,
					newValue,
					DependencyPropertyValuePrecedences.Local);
			}
		}

		private void SetValueViaMethodCall(DependencyProperty property, object? value)
		{
			Debug.Assert(property.IsPropMethodCall);
			Debug.Assert(property.Metadata is FrameworkPropertyMetadata);
			var propMethodCall = Unsafe.As<FrameworkPropertyMetadata>(property.Metadata).PropMethodCall;
			Debug.Assert(propMethodCall is not null);
			_ = propMethodCall(ActualInstance, isGet: false, valueToSet: value);
		}

		/// <summary>
		/// Determines the current highest dependency property value precedence
		/// </summary>
		/// <param name="propertyDetails">The dependency property to get</param>
		/// <returns></returns>
		internal DependencyPropertyValuePrecedences GetCurrentHighestValuePrecedence(DependencyPropertyDetails propertyDetails)
		{
			return propertyDetails.CurrentHighestValuePrecedence;
		}

		/// <summary>
		/// Determines the current highest dependency property value precedence
		/// </summary>
		/// <param name="property">The dependency property to get</param>
		/// <returns></returns>
		internal DependencyPropertyValuePrecedences GetCurrentHighestValuePrecedence(DependencyProperty property)
		{
			// There is no need to force-create property details here.
			// If it's not yet created, then simply the precedence is DefaultValue
			return _properties?.FindPropertyDetails(property)?.CurrentHighestValuePrecedence ?? DependencyPropertyValuePrecedences.DefaultValue;
		}

		/// <summary>
		/// Creates a SetValue precedence scoped override. All calls to SetValue
		/// on the specified instance will be set to the specified precedence.
		/// </summary>
		/// <param name="precedence">The precedence to set</param>
		/// <returns>A disposable to dispose to cancel the override.</returns>
		internal IDisposable? OverrideLocalPrecedence(DependencyPropertyValuePrecedences? precedence)
		{
			_overriddenPrecedences ??= new Stack<DependencyPropertyValuePrecedences?>(2);
			if (_overriddenPrecedences.Count > 0 && _overriddenPrecedences.Peek() == precedence)
			{
				return null; // this precedence is already set, no need to set a new one
			}

			_overriddenPrecedences.Push(precedence);

			if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
			{
				this.Log().Debug($"OverrideLocalPrecedence({precedence}) - stack is {string.Join(", ", _overriddenPrecedences)}");
			}

			return Disposable.Create(() =>
			{
				var popped = _overriddenPrecedences.Pop();
				if (popped != precedence)
				{
					throw new InvalidOperationException($"Error while unstacking precedence. Should be {precedence}, got {popped}.");
				}

				if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
				{
					var newPrecedence = _overriddenPrecedences.Count == 0 ? "<none>" : _overriddenPrecedences.Peek().ToString();
					this.Log().Debug($"OverrideLocalPrecedence({precedence}).Dispose() ==> new overriden precedence is {newPrecedence})");
				}
			});
		}

		private static readonly List<DependencyPropertyPath> _propagationBypass =
			new List<DependencyPropertyPath>();

		private static readonly Dictionary<DependencyPropertyPath, object?> _propagationBypassed =
			new Dictionary<DependencyPropertyPath, object?>(DependencyPropertyPath.Comparer.Default);

		internal static IDisposable? BypassPropagation(DependencyObject instance, DependencyProperty property)
		{
			var obj = instance;

			if (obj == null)
			{
				return null;
			}

			var path = new DependencyPropertyPath(obj, property);

			if (_propagationBypass.Contains(path, DependencyPropertyPath.Comparer.Default))
			{
				// Keep the current propagation bypass, which affects application of animated values
				return null;
			}
			else
			{
				_propagationBypass.Add(path);

				return Disposable.Create(() => _propagationBypass.Remove(path));
			}
		}

		/// <summary>
		/// Sets the local value of a dependency property on a <see cref="DependencyObject" />.
		/// </summary>
		/// <param name="property">The identifier of the <see cref="DependencyProperty"/> to set.</param>
		/// <param name="value">The new <see cref="DependencyPropertyValuePrecedences.Local"/> value.</param>
		internal void SetValueInternal(DependencyProperty property, object value)
		{
			SetValue(property, value, DependencyPropertyValuePrecedences.Local);
		}

		/// <summary>
		/// Clears the value for the specified dependency property on the specified instance.
		/// </summary>
		/// <param name="property">The dependency property to get</param>
		internal void ClearValueInternal(DependencyProperty property)
		{
			SetValue(property, DependencyProperty.UnsetValue, DependencyPropertyValuePrecedences.Local);
		}

		/// <summary>
		/// Clears the value for the specified dependency property on the specified instance.
		/// </summary>
		/// <param name="instance">The instance on which the property is attached</param>
		/// <param name="property">The dependency property to get</param>
		/// <param name="precedence">The value precedence to assign</param>
		internal void ClearValue(DependencyProperty property, DependencyPropertyValuePrecedences precedence)
		{
			SetValue(property, DependencyProperty.UnsetValue, precedence);
		}

		internal void SetValue(DependencyProperty property, object? value, DependencyPropertyValuePrecedences precedence, DependencyPropertyDetails? propertyDetails = null, bool isPersistentResourceBinding = false)
		{
			if (_trace.IsEnabled)
			{
				/// <remarks>
				/// This method contains or is called by a try/catch containing method and
				/// can be significantly slower than other methods as a result on WebAssembly.
				/// See https://github.com/dotnet/runtime/issues/56309
				/// </remarks>
				void SetValueWithTrace(DependencyProperty property, object? value, DependencyPropertyValuePrecedences precedence, DependencyPropertyDetails? propertyDetails, bool isPersistentResourceBinding)
				{
					using (WritePropertyEventTrace(DependencyObjectTraceProvider.SetValueStart, DependencyObjectTraceProvider.SetValueStop, property, precedence))
					{
						InnerSetValue(property, value, precedence, propertyDetails, isPersistentResourceBinding);
					}
				}

				SetValueWithTrace(property, value, precedence, propertyDetails, isPersistentResourceBinding);
			}
			else
			{
				InnerSetValue(property, value, precedence, propertyDetails, isPersistentResourceBinding);
			}
		}

		private void InnerSetValue(DependencyProperty property, object? value, DependencyPropertyValuePrecedences precedence, DependencyPropertyDetails? propertyDetails, bool isPersistentResourceBinding)
		{
			if (precedence == DependencyPropertyValuePrecedences.Coercion)
			{
				throw new ArgumentException("SetValue must not be called with precedence DependencyPropertyValuePrecedences.Coercion, as it expects a non-coerced value to function properly.");
			}

			var actualInstanceAlias = ActualInstance;

			var overrideDisposable = ApplyPrecedenceOverride(ref precedence);

			try
			{
				if ((value == DependencyProperty.UnsetValue) && precedence == DependencyPropertyValuePrecedences.DefaultValue)
				{
					throw new InvalidOperationException("The default value must be a valid value");
				}

				ValidatePropertyOwner(property);

				// Resolve the stack once for the instance, for performance.
				propertyDetails ??= Properties.GetPropertyDetails(property);

				if (precedence <= DependencyPropertyValuePrecedences.Local)
				{
					TryClearBinding(value, propertyDetails);
				}

				if (!_inheritanceContextEnabled && precedence == DependencyPropertyValuePrecedences.Inheritance)
				{
					value = DependencyProperty.UnsetValue;
				}

				var previousValue = GetValue(propertyDetails);
				var previousPrecedence = GetCurrentHighestValuePrecedence(propertyDetails);

				// Coercion must be applied before we set the new value
				// see https://github.com/unoplatform/uno/pull/12884
				ApplyCoercion(actualInstanceAlias, propertyDetails, previousValue, value, precedence);

				SetValueInternal(value, precedence, propertyDetails);

				if (value == DependencyProperty.UnsetValue)
				{
					ReapplyKeptCoercion(actualInstanceAlias, propertyDetails);
				}

				if (!isPersistentResourceBinding && !_isSettingPersistentResourceBinding)
				{
					// If a non-theme value is being set, clear any theme binding so it's not overwritten if the theme changes.
					_resourceBindings?.ClearBinding(property, precedence);
					_themeResources?.Clear(property, precedence);
				}

				// Value may or may not have changed based on the precedence
				var newValue = GetValue(propertyDetails);
				var newPrecedence = GetCurrentHighestValuePrecedence(propertyDetails);

				if (property == _dataContextProperty)
				{
					OnDataContextChanged(value, newValue, precedence);
				}

				TryApplyDataContextOnPrecedenceChange(property, propertyDetails, previousValue, previousPrecedence, newValue, newPrecedence);

				TryUpdateInheritedAttachedProperty(property, propertyDetails);

				if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
				{
					var name = (this as IFrameworkElement)?.Name ?? GetType().Name;
					var hashCode = GetHashCode();

					this.Log().Debug(
						$"SetValue on [{name}/{hashCode:X8}] for [{property.Name}] to [{newValue}] (req:{value} reqp:{precedence} p:{previousValue} pp:{previousPrecedence} np:{newPrecedence})"
					);
				}

				RaiseCallbacks(actualInstanceAlias, propertyDetails, previousValue, previousPrecedence, newValue, newPrecedence);

				// MUX Reference: CDependencyObject::UpdateEffectiveValue — PropertySystem.cpp:1893-1898,
				// commit fc2f82117: after a direct SetValue is applied (and its theme reference cleared
				// above), notify the new value of the theme that was applied to the property owner, so a
				// DO value set on an already-themed owner carries the owner's theme.
				//   // If this DP had an associated theme reference, clear it because a new value has been set.
				//   ClearThemeResource(args.m_pDP);
				//   if (m_theme != Theming::Theme::None)
				//   {
				//       IFC_RETURN(NotifyPropertyValueOfThemeChange(args.m_pDP, pEffectiveValue));
				//   }
				// The persistent-resource-binding flags are the ValueOperationFromSetValue analog (theme
				// reference re-application is excluded, like WinUI's modified-value branch). The set-time
				// Enter (UpdateAutoParent → EnterObjectProperty) covers logical-child properties; this
				// covers the DO-valued properties WinUI notifies that carry no logical-child metadata
				// (e.g. brushes). DataContext is excluded — Uno's core inherits user data through it,
				// which WinUI's core property system never carries.
				if (_theme != Theme.None
					&& !isPersistentResourceBinding
					&& !_isSettingPersistentResourceBinding
					&& property != _dataContextProperty)
				{
					NotifyPropertyValueOfThemeChange(property, newValue);
				}
			}
			finally
			{
				overrideDisposable?.Dispose();
			}
		}

		/// <summary>
		/// Tries to apply the DataContext to the new and previous values when DataContext Value is inherited
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void TryApplyDataContextOnPrecedenceChange(
			DependencyProperty property,
			DependencyPropertyDetails propertyDetails,
			object? previousValue,
			DependencyPropertyValuePrecedences previousPrecedence,
			object? newValue,
			DependencyPropertyValuePrecedences newPrecedence)
		{
			if (_dataContextProperty is null)
			{
				// A non-FE store carries no DataContext, so it has nothing to propagate to (or clear from)
				// its inheriting DependencyObject values.
				return;
			}

			if (property.IsUnoType
				&& propertyDetails.HasValueInherits
				&& !propertyDetails.HasValueDoesNotInherit)
			{
				// This block is used to synchronize the DataContext property of DependencyProperty values marked as
				// being able to inherit the DataContext.
				// When a DependencyProperty has a bindable default value instance (e.g. ContentControl.Foreground), and that the
				// ContentControl has a DataContext, setting a local precedence value should clear the default value instance DataContext
				// property. This avoid inaccessible DataContext instances to be strongly kept alive by a lower precedence that
				// may never be used again.

				// If a value is set with a higher precedence, the lower precedence DataContext must be cleared
				if (newPrecedence < previousPrecedence)
				{
					if (previousValue is DependencyObject childProviderClear)
					{
						// Clears the DataContext of the previous precedence value
						childProviderClear.ClearInheritedDataContext();
					}

					if (newValue is DependencyObject childProviderClearNewValue
						&& !ReferenceEquals(childProviderClearNewValue.Parent, ActualInstance))
					{
						// Sets the DataContext of the new precedence value
						childProviderClearNewValue.RestoreInheritedDataContext(GetHighestValueFromDetails(DataContextPropertyDetails!));
					}
				}

				// If a value is set with a lower precedence, the higher precedence DataContext must be set to the current DataContext
				if (newPrecedence > previousPrecedence)
				{
					if (newValue is DependencyObject childProviderSet
						&& !ReferenceEquals(childProviderSet.Parent, ActualInstance))
					{
						// Sets the DataContext of the new precedence value
						childProviderSet.RestoreInheritedDataContext(GetHighestValueFromDetails(DataContextPropertyDetails!));
					}

					if (previousValue is DependencyObject childProviderSetNewValue)
					{
						// Clears the DataContext of the previous precedence value
						childProviderSetNewValue.ClearInheritedDataContext();
					}
				}
			}
		}

		// The inherited (mentor/parent) DataContext value as this store currently holds it: a FrameworkElement owner
		// keeps it under its DataContextProperty; a non-FE owner has no DataContextProperty and caches it.
		internal object? GetInheritedDataContextValue()
			=> _dataContextProperty is { } dcProperty ? GetValue(dcProperty) : _properties?.InheritedDataContext;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void ClearInheritedDataContext()
		{
			if (_dataContextProperty is { } dataContextProperty)
			{
				ClearValue(dataContextProperty, DependencyPropertyValuePrecedences.Inheritance);
			}
			else
			{
				// Non-FE store: no DataContextProperty. Drop the cached mentor DataContext and re-resolve bindings
				// against null so the previously-inherited value is released (e.g. on ALC teardown / mentor clear).
				ApplyDataContext(null);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void RestoreInheritedDataContext(object? dataContext)
		{
			if (_dataContextProperty is { } dataContextProperty)
			{
				SetValue(dataContextProperty, dataContext, DependencyPropertyValuePrecedences.Inheritance);
			}
			else
			{
				ApplyDataContext(dataContext);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void TryClearBinding(object? value, DependencyPropertyDetails propertyDetails)
		{
			if (object.ReferenceEquals(value, DependencyProperty.UnsetValue))
			{
				var hasTemplatedParentBinding =
					propertyDetails.GetBinding()?.ParentBinding.RelativeSource?.Mode == RelativeSourceMode.TemplatedParent;

				if (!hasTemplatedParentBinding)
				{
					Properties.ClearBinding(propertyDetails);
				}
			}
		}

		private void TryUpdateInheritedAttachedProperty(DependencyProperty property, DependencyPropertyDetails propertyDetails)
		{
			if (property.IsAttached && property.IsInherited)
			{
				// Add inheritable attached properties to the inherited forwarded
				// properties, so they can be automatically propagated when a child
				// store is late added.
				(_inheritedForwardedProperties ??= new Dictionary<DependencyProperty, ManagedWeakReference>(DependencyPropertyComparer.Default))[property] = SelfWeakReference;
			}
		}

		private void ApplyCoercion(DependencyObject actualInstanceAlias, DependencyPropertyDetails propertyDetails,
			object? previousValue, object? baseValue, DependencyPropertyValuePrecedences precedence)
		{
			var coerceValueCallback = propertyDetails.Property.Metadata.CoerceValueCallback;
			if (coerceValueCallback == null)
			{
				// No coercion to remove or to apply.
				return;
			}

			if (baseValue == DependencyProperty.UnsetValue)
			{
				// Removing any previously applied coercion
				SetValueInternal(DependencyProperty.UnsetValue, DependencyPropertyValuePrecedences.Coercion, propertyDetails);

				// CoerceValueCallback shouldn't be called when unsetting the value.
				return;
			}

			var options = (propertyDetails.Property.Metadata as FrameworkPropertyMetadata)?.Options ?? FrameworkPropertyMetadataOptions.Default;

			if (Equals(previousValue, baseValue) && ((options & FrameworkPropertyMetadataOptions.CoerceOnlyWhenChanged) != 0))
			{
				// Value hasn't changed, don't coerce.
				return;
			}

			var coercedValue = coerceValueCallback(actualInstanceAlias, baseValue, precedence);
			if (coercedValue == DependencyProperty.UnsetValue)
			{
				// The property system will treat any CoerceValueCallback that returns the value UnsetValue as a special case.
				// This special case means that the property change that resulted in the CoerceValueCallback being called
				// should be rejected by the property system, and that the property system should instead report whatever
				// previous value the property had.
				// Source: https://msdn.microsoft.com/en-us/library/ms745795%28v=vs.110%29.aspx?f=255&MSPPError=-2147217396
				SetValueInternal(previousValue, DependencyPropertyValuePrecedences.Coercion, propertyDetails);
			}
			else if (!Equals(coercedValue, baseValue) || ((options & FrameworkPropertyMetadataOptions.KeepCoercedWhenEquals) != 0))
			{
				// The base value and the coerced value are different, which means that coercion must be applied.
				// Set value using DependencyPropertyValuePrecedences.Coercion, which has the highest precedence.
				SetValueInternal(coercedValue, DependencyPropertyValuePrecedences.Coercion, propertyDetails);
			}
			else // Equals(coercedValue, baseValue)
			{
				// The base value and the coerced value are the same. Remove any existing coercion.
				SetValueInternal(DependencyProperty.UnsetValue, DependencyPropertyValuePrecedences.Coercion, propertyDetails);
			}
		}

		/// <summary>
		/// Clearing a layer drops the coercion (see <see cref="ApplyCoercion"/>). A property marked
		/// <see cref="FrameworkPropertyMetadataOptions.KeepCoercedWhenEquals"/> (e.g. IsEnabled suppressed by a
		/// command's CanExecute) is coerced again against the base value that remains.
		/// </summary>
		private void ReapplyKeptCoercion(DependencyObject actualInstanceAlias, DependencyPropertyDetails propertyDetails)
		{
			var property = propertyDetails.Property;
			if (property.Metadata.CoerceValueCallback is null
				|| property.Metadata is not FrameworkPropertyMetadata { Options: var options }
				|| (options & FrameworkPropertyMetadataOptions.KeepCoercedWhenEquals) == 0)
			{
				return;
			}

			var (baseValue, basePrecedence) = GetBaseValue(property);
			ApplyCoercion(actualInstanceAlias, propertyDetails, GetValue(propertyDetails), baseValue, basePrecedence);
		}

		internal void CoerceValue(DependencyProperty property)
		{
			// Trigger the coercion mechanism of SetValue, by re-applying the base value (non-coerced value).
			var (baseValue, basePrecedence) = GetBaseValue(property);
			if (basePrecedence == DependencyPropertyValuePrecedences.DefaultValue && property.IsInherited)
			{
				basePrecedence = DependencyPropertyValuePrecedences.Inheritance;
			}

			SetValue(property, baseValue, basePrecedence);
		}

		private void WritePropertyEventTrace(int eventId, DependencyProperty property, DependencyPropertyValuePrecedences? precedence)
		{
			if (_trace.IsEnabled)
			{
				_trace.WriteEvent(eventId, new object[] { GetHashCode(), property.OwnerType.Name, property.Name, precedence?.ToString() ?? "Local" });
			}
		}

		private IDisposable? WritePropertyEventTrace(int startEventId, int stopEventId, DependencyProperty property, DependencyPropertyValuePrecedences precedence)
		{
			if (_trace.IsEnabled)
			{
				return _trace.WriteEventActivity(
					startEventId,
					stopEventId,
					new object[] { GetHashCode(), property.OwnerType.Name, property.Name, precedence.ToString() }
				);
			}
			else
			{
				return null;
			}
		}

		/// <summary>
		/// Applies the precedence override that has been set through <seealso cref="OverrideLocalPrecedence(object, DependencyPropertyValuePrecedences)" />
		/// Used to ambiently change the precedence specified when using standard DependencyProperty accessors, particularly when applying styles.
		/// </summary>
		/// <param name="precedence"></param>
		/// <returns></returns>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private IDisposable? ApplyPrecedenceOverride(ref DependencyPropertyValuePrecedences precedence)
		{
			var currentlyOverriddenPrecedence =
				_overriddenPrecedences?.Count > 0
					? _overriddenPrecedences.Peek()
					: default;

			if (currentlyOverriddenPrecedence is { } current)
			{
				precedence = current;

				// The ambient precedence is also set to "Local" for affected properties
				// (that means if properties are set in any callback, this override won't apply)
				return OverrideLocalPrecedence(null);
			}

			return null;
		}

		/// <summary>
		/// Validates that the DependencyProperty type is
		/// </summary>
		/// <param name="property">A dependency property</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void ValidatePropertyOwner(DependencyProperty property)
		{
			if (FeatureConfiguration.DependencyProperty.ValidatePropertyOwnerOnReadWrite)
			{
				var isFrameworkElement = _originalObjectType.Is(typeof(FrameworkElement));
				var isMixinFrameworkElement = this is IFrameworkElement && !isFrameworkElement;

				if (
					!_originalObjectType.Is(property.OwnerType)
					&& !property.IsAttached

					// Don't fail validation for properties that are located on non-FrameworkElement types
					// e.g. ScrollContentPresenter, for which using the Name property should not fail.
					&& !isMixinFrameworkElement
				)
				{
					throw new InvalidOperationException(
						$"The Dependency Property [{property.Name}] is owned by [{property.OwnerType}] and cannot be used on [{_originalObjectType}]"
					);
				}
			}
		}

		internal long RegisterPropertyChangedCallbackInternal(DependencyProperty property, DependencyPropertyChangedCallback callback)
		{
			_propertyChangedToken = Interlocked.Increment(ref _propertyChangedToken);

			var registration = RegisterPropertyChangedCallback(property, (PropertyChangedCallback)((s, e) => callback((DependencyObject)s, property)));

			(_propertyChangedTokens ??= new Dictionary<long, IDisposable>()).Add(_propertyChangedToken, registration);

			return _propertyChangedToken;
		}

		internal void UnregisterPropertyChangedCallbackInternal(DependencyProperty property, long token)
		{
			if (_propertyChangedTokens is not null && _propertyChangedTokens.TryGetValue(token, out var registration))
			{
				registration.Dispose();

				_propertyChangedTokens.Remove(token);
			}
		}

		internal IDisposable RegisterPropertyChangedCallback(DependencyProperty property, PropertyChangedCallback callback, DependencyPropertyDetails? propertyDetails = null)
		{
			propertyDetails ??= Properties.GetPropertyDetails(property);

			if (ReferenceEquals(callback.Target, ActualInstance))
			{
				return propertyDetails.RegisterCallback(callback);
			}
			else
			{
				CreateWeakDelegate(callback, out var weakCallback, out var weakDelegateRelease);

				var cookie = propertyDetails.RegisterCallback(weakCallback);

				return new RegisterPropertyChangedCallbackForPropertyConditionalDisposable(
					callback,
					weakDelegateRelease,
					cookie,
					SelfWeakReference
				);
			}
		}

		/// <summary>
		/// Specialized <see cref="DispatcherConditionalDisposable"/> for
		/// <see cref="RegisterPropertyChangedCallback(DependencyProperty, PropertyChangedCallback, DependencyPropertyDetails?)"/>.
		/// </summary>
		/// <remarks>
		/// This class is used to avoid the creation of a set of <see cref="Action"/> instances, as well as delegate invocations.
		/// </remarks>
		private class RegisterPropertyChangedCallbackForPropertyConditionalDisposable : DispatcherConditionalDisposable
		{
			private PropertyChangedCallback _callback;
			private WeakReferenceReturnDisposable _releaseWeakDelegate;
			private IDisposable _callbackManagedCookie;
			private ManagedWeakReference _doStoreRef;

			public RegisterPropertyChangedCallbackForPropertyConditionalDisposable(
				PropertyChangedCallback callback,
				WeakReferenceReturnDisposable releaseWeakDelegate,
				IDisposable callbackManagerCookie,
				ManagedWeakReference doStoreRef)
				: base(callback.Target, doStoreRef.Target)
			{
				_callback = callback;
				_releaseWeakDelegate = releaseWeakDelegate;
				_callbackManagedCookie = callbackManagerCookie;
				_doStoreRef = doStoreRef;
			}

			protected override void DispatchedTargetFinalized()
			{
				// This weak reference ensure that the closure will not link
				// the caller and the callee, in the same way "newValueActionWeak"
				// does not link the callee to the caller.
				if (_doStoreRef.Target is DependencyObject that)
				{
					_callbackManagedCookie.Dispose();
					_releaseWeakDelegate.Dispose();

					// Force a closure on the callback, to make its lifetime as long
					// as the subscription being held by the callee.
					_callback = null!;
				}
			}
		}

		internal IDisposable RegisterPropertyChangedCallback(ExplicitPropertyChangedCallback handler)
		{
			// A callback on every property observes the ones whose owner defers them: its first change starts from the current value.
			_properties?.ApplyPendingValues();

			if (ReferenceEquals(handler.Target, ActualInstance))
			{
				_genericCallbacks = _genericCallbacks.Add(handler);

				return Disposable.Create(() => _genericCallbacks = _genericCallbacks.Remove(handler));
			}
			else
			{
				CreateWeakDelegate(handler, out var weakHandler, out var weakHandlerRelease);

				// Delegates integrate a null check when adding new delegates.
				_genericCallbacks = _genericCallbacks.Add(weakHandler);

				return new RegisterPropertyChangedCallbackConditionalDisposable(
					weakHandler,
					weakHandlerRelease,
					SelfWeakReference,
					handler
				);
			}
		}

		/// <summary>
		/// Specialized DispatcherConditionalDisposable for <see cref="RegisterPropertyChangedCallback(ExplicitPropertyChangedCallback)"/>
		/// </summary>
		/// <remarks>
		/// This class is used to avoid the creation of a set of <see cref="Action"/> instances, as well as delegate invocations.
		/// </remarks>
		private class RegisterPropertyChangedCallbackConditionalDisposable : DispatcherConditionalDisposable
		{
			private ExplicitPropertyChangedCallback _weakCallback;
			private WeakReferenceReturnDisposable _weakCallbackRelease;
			private ManagedWeakReference _instanceRef;
			private ExplicitPropertyChangedCallback _callback;

			public RegisterPropertyChangedCallbackConditionalDisposable(
				ExplicitPropertyChangedCallback weakCallback,
				WeakReferenceReturnDisposable weakCallbackRelease,
				ManagedWeakReference instanceRef,
				ExplicitPropertyChangedCallback callback)
				: base(callback.Target, instanceRef.Target)
			{
				_weakCallback = weakCallback;
				_weakCallbackRelease = weakCallbackRelease;
				_instanceRef = instanceRef;
				_callback = callback;
			}

			protected override void DispatchedTargetFinalized()
			{
				// This weak reference ensure that the closure will not link
				// the caller and the callee, in the same way "newValueActionWeak"
				// does not link the callee to the caller.
				if (_instanceRef.Target is DependencyObject that)
				{
					// Delegates integrate a null check when removing new delegates.
					that._genericCallbacks = that._genericCallbacks.Remove(_weakCallback);
				}

				_weakCallbackRelease.Dispose();

				// Force a closure on the callback, to make its lifetime as long
				// as the subscription being held by the callee.
				_callback = null!;
			}
		}

		/// <summary>
		/// Registers an strong-referenced explicit DependencyProperty changed handler to be notified of any property change.
		/// </summary>
		/// <remarks>
		/// This method is meant to be used only for a DependencyObject to
		/// itself, to match the behavior of generic WinUI's OnPropertyChanged virtual method.
		/// </remarks>
		internal void RegisterPropertyChangedCallbackStrong(ExplicitPropertyChangedCallback handler)
		{
			_properties?.ApplyPendingValues();
			_genericCallbacks = _genericCallbacks.Add(handler);
		}

		/// <summary>
		/// Register for changes all dependency properties changes notifications for the specified instance.
		/// </summary>
		/// <param name="childStore">The child store to propagate inherited properties to</param>
		/// <returns>
		/// This store's weak reference, which <see cref="CleanupInheritedPropertyChangedCallback"/> takes to unregister the child.
		/// </returns>
		private ManagedWeakReference RegisterInheritedPropertyChangedCallback(DependencyObject childStore)
		{
			ChildStoreList.Add(ref _childrenStores, childStore);

			// An object that opted out of auto-inheritance (e.g. VisualState/VisualStateGroup, which set
			// IsAutoPropertyInheritanceEnabled = false) is not registered against its own parent until it has a
			// child store. Now that it gained one it satisfies the _childrenStores condition in
			// TryRegisterInheritedProperties, so connect the chain upward — otherwise an inherited DataContext set
			// after this object joined the tree (e.g. a StateTrigger added late) can never reach the new child.
			TryRegisterInheritedProperties();

			PropagateInheritedProperties(childStore);

			// A weak reference, so the parent does not keep the child alive, in the same way
			// "newValueActionWeak" does not link the callee to the caller.
			return SelfWeakReference;
		}

		private static void CleanupInheritedPropertyChangedCallback(ManagedWeakReference objectStoreWeak, DependencyObject childStore)
		{
			if (objectStoreWeak.Target is DependencyObject that)
			{
				that._childrenStores?.Remove(childStore);
			}
		}

		/// <summary>
		/// Registers to parent changes.
		/// </summary>
		/// <param name="key">A key to be passed to the callback parameter.</param>
		/// <param name="callback">A callback to be called</param>
		internal IDisposable RegisterParentChangedCallback(object key, ParentChangedCallback callback)
		{
			if (ReferenceEquals(callback.Target, ActualInstance))
			{
				_parentChangedCallbacks = _parentChangedCallbacks.Add(callback);

				return Disposable.Create(() => _parentChangedCallbacks = _parentChangedCallbacks.Remove(callback));
			}
			else
			{
				var weakCallbackRef = WeakReferencePool.RentWeakReference(this, callback);

				ParentChangedCallback weakCallback =
					(s, _, e) => (!weakCallbackRef.IsDisposed ? weakCallbackRef.Target as ParentChangedCallback : null)?.Invoke(s, key, e);

				_parentChangedCallbacks = _parentChangedCallbacks.Add(weakCallback);

				// This weak reference ensure that the closure will not link
				// the caller and the callee, in the same way "newValueActionWeak"
				// does not link the callee to the caller.
				var instanceRef = SelfWeakReference;

				return new RegisterParentChangedCallbackConditionalDisposable(
					this,
					instanceRef,
					weakCallbackRef,
					weakCallback,
					callback
				);
			}
		}

		/// <summary>
		/// Specialized DispatcherConditionalDisposable for <see cref="RegisterParentChangedCallback(object, ParentChangedCallback)"/>
		/// </summary>
		/// <remarks>
		/// This class is used to avoid the creation of a set of <see cref="Action"/> instances, as well as delegate invocations.
		/// </remarks>
		private class RegisterParentChangedCallbackConditionalDisposable : DispatcherConditionalDisposable
		{
			private ManagedWeakReference _doStoreRef;
			private ManagedWeakReference _weakCallbackRef;
			private ParentChangedCallback _weakCallback;
			private ParentChangedCallback _callback;

			public RegisterParentChangedCallbackConditionalDisposable(
				object conditionSource,
				ManagedWeakReference doStoreRef,
				ManagedWeakReference weakCallbackRef,
				ParentChangedCallback weakCallback,
				ParentChangedCallback callback) : base(callback.Target, conditionSource)
			{
				_doStoreRef = doStoreRef;
				_weakCallbackRef = weakCallbackRef;
				_weakCallback = weakCallback;
				_callback = callback;
			}

			protected override void DispatchedTargetFinalized()
			{
				var that = _doStoreRef.Target as DependencyObject;

				if (that != null)
				{
					// Delegates integrate a null check when removing new delegates.
					that._parentChangedCallbacks = that._parentChangedCallbacks.Remove(_weakCallback);
				}

				WeakReferencePool.ReturnWeakReference(that, _weakCallbackRef);

				// Force a closure on the callback, to make its lifetime as long
				// as the subscription being held by the callee.
				_callback = null!;
			}
		}

		/// <summary>
		/// Registers to parent changes for self
		/// </summary>
		/// <param name="key">A key to be passed to the callback parameter.</param>
		/// <param name="callback">A callback to be called</param>
		internal void RegisterParentChangedCallbackStrong(object key, ParentChangedCallback callback)
			=> _parentChangedCallbacks = _parentChangedCallbacks.Add((s, _, e) => callback(s, key, e));

		internal (object? value, DependencyPropertyValuePrecedences precedence) GetBaseValue(DependencyProperty property)
		{
			var details = _properties?.FindPropertyDetails(property);
			if (property == _dataContextProperty)
			{
				TryRegisterInheritedProperties(force: true);
			}

			if (details is null)
			{
				return (GetDefaultValue(property), DependencyPropertyValuePrecedences.DefaultValue);
			}

			var baseValueSource = details.GetBaseValueSource();
			if (baseValueSource == DependencyPropertyValuePrecedences.DefaultValue)
			{
				return (GetDefaultValue(property), DependencyPropertyValuePrecedences.DefaultValue);
			}

			// For PropMethodCall DPs, the authoritative value is on the backing field,
			// not in DependencyPropertyDetails._value. Read it from the method delegate.
			// When ModifiedValue exists (animation/coercion), the base value is preserved there
			// via InitializeModifiedValue, so fall through to details.GetBaseValue().
			if (property.IsPropMethodCall && details.GetModifiedValue() is null)
			{
				return (GetValueFromMethodCall(property), baseValueSource);
			}

			return (details.GetBaseValue(), baseValueSource);
		}

		internal object? GetAnimatedValue(DependencyProperty property)
		{
			var (modifiedValue, _) = GetModifiedValue(property);
			if (modifiedValue is not null)
			{
				return modifiedValue.GetAnimatedValue();
			}

			return DependencyProperty.UnsetValue;
		}

		// Internal for unit testing
		internal object GetDefaultValue(DependencyProperty dp)
		{
			var actualInstance = ActualInstance;
			var defaultValue = dp.GetDefaultValue(actualInstance, actualInstance.GetType());
			if (GetCurrentHighestValuePrecedence(dp) == DependencyPropertyValuePrecedences.DefaultValue &&
				// This should be for OnDemand DPs in general which we don't yet support
				dp == UIElement.KeyboardAcceleratorsProperty)
			{
				Properties.GetPropertyDetails(dp).SetValue(defaultValue, DependencyPropertyValuePrecedences.Local);
			}

			return defaultValue;
		}

		private object? GetHighestValueFromDetails(DependencyPropertyDetails details)
			=> details.CurrentHighestValuePrecedence == DependencyPropertyValuePrecedences.DefaultValue
				? GetDefaultValue(details.Property)
				: details.GetEffectiveValue();

		internal DependencyPropertyDetails GetPropertyDetails(DependencyProperty property)
		{
			return Properties.GetPropertyDetails(property);
		}

		// Keep a list of inherited properties that have been updated so they can be reset.
		HashSet<DependencyProperty>? _updatedProperties;

		private void OnParentPropertyChangedCallback(ManagedWeakReference sourceInstance, DependencyProperty parentProperty, object? newValue)
		{
			// A ResourceDictionary item must not inherit/cache DataContext (WinUI behaviour — resources
			// have no DataContext). Blocking it here also blocks propagation to this resource's own inherited-property
			// children (e.g. a shape resource's gradient brush), since DataContext is applied via the SetValue below.
			// Without this, a shared resource pulled into a subtree via {StaticResource}/{ThemeResource} permanently
			// caches that subtree's DataContext; when the subtree lives in a collectible AssemblyLoadContext it pins
			// the whole ALC. Other inherited properties are unaffected.
			if (IsResourceDictionaryItem && parentProperty.UniqueId == _parentDataContextProperty.UniqueId)
			{
				return;
			}

			// WinUI: Foreground propagates through TextFormatting, NOT through DP inheritance.
			// In Uno, Foreground has FrameworkPropertyMetadataOptions.Inherits which auto-cascades
			// to ALL descendants. This breaks element-level theming because a parent's theme change
			// cascades Foreground through theme boundaries (elements with explicit RequestedTheme).
			// Block the cascade at theme boundaries, matching WinUI's TextFormatting freeze behavior.
			if (IsForegroundDependencyProperty(parentProperty)
				&& ActualInstance is FrameworkElement { IsForegroundInheritanceBlocked: true })
			{
				return;
			}

			// Non-FrameworkElement DependencyObject: it has no DataContextProperty of its own (WinUI parity). Route the
			// inherited DataContext through ApplyDataContext so its own {Binding}s resolve against the mentor/parent
			// FrameworkElement's value and it cascades to its bindable children — without storing a DataContext on it.
			if (_dataContextProperty is null && parentProperty.UniqueId == _parentDataContextProperty.UniqueId)
			{
				// Same inheritance-context gate as SetInheritedDataContext: a store that opted out (FrameworkTemplate,
				// Style, a value shared by several owners) must not cache the parent's DataContext either.
				ApplyDataContext(!_inheritanceContextEnabled || newValue == DependencyProperty.UnsetValue ? null : newValue);
				return;
			}

			var (localProperty, propertyDetails) = GetLocalPropertyDetails(parentProperty);

			if (localProperty != null)
			{
				// If the property is available on the current DependencyObject, update it.
				// This will allow for it to be reset to is previous lower precedence.
				if (localProperty != _dataContextProperty &&
					(_updatedProperties is null || !_updatedProperties.Contains(localProperty))
				)
				{
					(_updatedProperties ??= new HashSet<DependencyProperty>(DependencyPropertyComparer.Default)).Add(localProperty);
				}

				SetValue(localProperty, newValue, DependencyPropertyValuePrecedences.Inheritance, propertyDetails);
			}
			else
			{
				if (newValue == DependencyProperty.UnsetValue)
				{
					_inheritedForwardedProperties?.Remove(parentProperty);
				}
				else
				{
					// Always update the inherited properties with the new value, the instance
					// may change if a far ancestor changed.
					(_inheritedForwardedProperties ??= new Dictionary<DependencyProperty, ManagedWeakReference>(DependencyPropertyComparer.Default))[parentProperty] = sourceInstance;
				}

				// If not, propagate the DP down to the child listeners, if any.
				foreach (var child in ChildStoreList.Enumerate(_childrenStores))
				{
					child.OnParentPropertyChangedCallback(sourceInstance, parentProperty, newValue);
				}
			}
		}

		private void TryRegisterInheritedProperties(DependencyObject? parentProvider = null, bool force = false)
		{
			if (
				!_registeringInheritedProperties
				&& !_unregisteringInheritedProperties
				&& InheritedProperties == null
				&& (
					IsAutoPropertyInheritanceEnabled
					|| force

					// these cases may be required in case the
					// graph is built in reverse (such as with the
					// XamlReader)
					|| _properties is { HasBindings: true }
					|| ChildStoreList.HasAny(_childrenStores)
				)
			)
			{
				if (parentProvider == null && Parent is DependencyObject p)
				{
					parentProvider = p;
				}

				if (parentProvider != null)
				{
					try
					{
						_registeringInheritedProperties = true;

						InheritedProperties = RegisterInheritedProperties(parentProvider);
					}
					finally
					{
						_registeringInheritedProperties = false;
					}
				}
			}
		}

		private readonly struct InheritedPropertiesDisposable : IDisposable
		{
			// Two references, no nested IDisposable: this lives inline on every DependencyObject, and an
			// IDisposable field would box the parent callback's state on every registration.
			private readonly ManagedWeakReference _parentStoreWeak;
			private readonly DependencyObject _owner;

			public InheritedPropertiesDisposable(DependencyObject owner, ManagedWeakReference parentStoreWeak)
			{
				_owner = owner;
				_parentStoreWeak = parentStoreWeak;
			}

			// Not nullable, so that the field costs no more than the two references.
			public bool IsActive => _owner is not null;

			public void Dispose()
			{
				CleanupInheritedPropertyChangedCallback(_parentStoreWeak, _owner);
				_owner.CleanupInheritedProperties();
			}
		}

		private InheritedPropertiesDisposable RegisterInheritedProperties(DependencyObject parentProvider)
		{
			// A non-FE parent exposes no DataContext property; keep the FrameworkElement.DataContextProperty
			// default so the UniqueId match below stays valid (it simply never matches such a parent).
			if (parentProvider.DataContextPropertyInternal is { } parentDataContextProperty)
			{
				_parentDataContextProperty = parentDataContextProperty;
			}

			// The propagation of the inherited properties is performed by setting the
			// Inherited precedence level value of each control of the visual tree.
			// This is performed in three ways:
			//    - By listening to the parent's property changes,
			//    - By replicating the parent's current state when a DependencyObject parent's is set
			//    - By forcing a property update notification down to a DependencyObject's children when the parent is set.

			// Subscribe to the parent's notifications
			var parentStoreWeak = parentProvider
				.RegisterInheritedPropertyChangedCallback(this);

			// Force propagation for inherited properties defined on the current instance.
			PropagateInheritedProperties();

			return new InheritedPropertiesDisposable(this, parentStoreWeak);
		}

		private void CleanupInheritedProperties()
		{
			try
			{
				_unregisteringInheritedProperties = true;

				if (_updatedProperties is not null)
				{
					foreach (var dp in _updatedProperties)
					{
						SetValue(dp, DependencyProperty.UnsetValue, DependencyPropertyValuePrecedences.Inheritance);
					}
				}

				if (_dataContextProperty is { } dataContextProperty)
				{
					SetValue(dataContextProperty, DependencyProperty.UnsetValue, DependencyPropertyValuePrecedences.Inheritance);
				}

				ResetForwardedInheritedProperties();
			}
			finally
			{
				_unregisteringInheritedProperties = false;
			}
		}

		/// <summary>
		/// Clears the values this store forwarded to its children for properties it doesn't define (e.g. a Grid
		/// forwarding IsEnabled), as their source is no longer an ancestor once this store is detached.
		/// </summary>
		private void ResetForwardedInheritedProperties()
		{
			var forwardedProperties = _inheritedForwardedProperties;
			if (forwardedProperties is not { Count: > 0 })
			{
				return;
			}

			// Detached while iterating, as the child callbacks may re-enter this store.
			_inheritedForwardedProperties = null;

			var actualInstanceAlias = ActualInstance;
			foreach (var child in ChildStoreList.Enumerate(_childrenStores))
			{
				foreach (var forwarded in forwardedProperties)
				{
					// Inheritable attached properties set on this store are sourced from itself: they are not stale.
					if (!ReferenceEquals(forwarded.Value.Target, actualInstanceAlias))
					{
						child.OnParentPropertyChangedCallback(forwarded.Value, forwarded.Key, DependencyProperty.UnsetValue);
					}
				}
			}

			forwardedProperties.Clear();
			_inheritedForwardedProperties ??= forwardedProperties;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private (DependencyProperty? localProperty, DependencyPropertyDetails? propertyDetails) GetLocalPropertyDetails(DependencyProperty property)
		{
			if (_parentDataContextProperty.UniqueId == property.UniqueId)
			{
				return (_dataContextProperty, DataContextPropertyDetails);
			}
			else
			{
				// Look for a property with the same name, even if it is not of the same type
				var localProperty = DependencyProperty.GetProperty(_originalObjectType, property.Name);

				if (localProperty != null)
				{
					var propertyDetails = Properties.GetPropertyDetails(localProperty);

					if (localProperty.IsInherited)
					{
						return (localProperty, propertyDetails);
					}
				}
				else if (property.IsAttached
					&& property.IsInherited
				)
				{
					return (property, Properties.GetPropertyDetails(property));
				}
			}

			return (null, null);
		}

		/// <summary>
		/// Returns true if the given DependencyProperty is one of the known Foreground properties
		/// that participate in theme-boundary inheritance blocking.
		/// </summary>
		/// <remarks>
		/// MUX Reference: WinUI uses KnownPropertyIndex and InheritedProperties::GetCorrespondingInheritedProperty
		/// to identify Foreground properties. We use DP identity checks to avoid fragile string comparison.
		/// </remarks>
		private static bool IsForegroundDependencyProperty(DependencyProperty property) =>
			property == Controls.Control.ForegroundProperty
			|| property == Controls.TextBlock.ForegroundProperty
			|| property == Controls.IconElement.ForegroundProperty
			|| property == Controls.ContentPresenter.ForegroundProperty
			|| property.IsRichTextBlockProperty(nameof(Controls.RichTextBlock.Foreground))
			|| property == Documents.TextElement.ForegroundProperty;

		/// <summary>
		/// Returns all ResourceDictionaries in scope using the visual tree, from nearest to furthest.
		/// </summary>
		internal IEnumerable<ResourceDictionary> GetResourceDictionaries(
			bool includeAppResources,
			FrameworkElement? resourceContextProvider = null,
			ResourceDictionary? containingDictionary = null)
		{
			foreach (var dictionary in EnumerateResourceDictionaries(includeAppResources, resourceContextProvider, containingDictionary))
			{
				yield return dictionary;
			}
		}

		/// <summary>
		/// Allocation-free counterpart of <see cref="GetResourceDictionaries"/>, for the lookups that run
		/// per theme reference and per implicit-style resolution.
		/// </summary>
		internal ResourceDictionaryWalker EnumerateResourceDictionaries(
			bool includeAppResources,
			FrameworkElement? resourceContextProvider = null,
			ResourceDictionary? containingDictionary = null)
			=> new(
				// for non-FE, favor context provider over actual-instance
				ActualInstance as FrameworkElement ?? resourceContextProvider ?? ActualInstance,
				includeAppResources,
				containingDictionary);

		/// <summary>
		/// Walks the ResourceDictionaries in scope, nearest first: the containing dictionary, then each
		/// ancestor's non-empty Resources, then the application resources.
		/// </summary>
		internal struct ResourceDictionaryWalker : IDisposable
		{
			private readonly bool _includeAppResources;
			private ResourceDictionary? _containingDictionary;
			private DependencyObject? _candidate;
			private FrameworkElement? _advanceFrom;
			private bool _appResourcesVisited;
			private ResourceDictionary? _current;

			internal ResourceDictionaryWalker(DependencyObject? candidate, bool includeAppResources, ResourceDictionary? containingDictionary)
			{
				_candidate = candidate;
				_includeAppResources = includeAppResources;
				_containingDictionary = containingDictionary;
				_advanceFrom = null;
				_appResourcesVisited = false;
				_current = null;
			}

			public bool MoveNext()
			{
				if (_containingDictionary is { } containingDictionary)
				{
					_containingDictionary = null;
					_current = containingDictionary;
					return true;
				}

				// Read the parent only once the consumer has used the dictionary, as the iterator does: a
				// lazily materialised resource can run arbitrary XAML initialization from the loop body.
				if (_advanceFrom is { } previous)
				{
					_candidate = previous.Parent;
					_advanceFrom = null;
				}

				while (_candidate is not null)
				{
					if (_candidate is FrameworkElement fe)
					{
						if (fe.TryGetResources() is { IsEmpty: false }) // It's legal (if pointless) on UWP to set Resources to null from user code, so check
						{
							_advanceFrom = fe;
							_current = fe.Resources;
							return true;
						}

						_candidate = fe.Parent;
					}
					else
					{
						_candidate = VisualTreeHelper.GetParent(_candidate);
					}
				}

				if (_includeAppResources && !_appResourcesVisited)
				{
					_appResourcesVisited = true;

					if (Application.Current is { } application)
					{
						// In the case of StaticResource resolution we skip Application.Resources because we assume these were already checked at initialize-time.
						_current = application.Resources;
						return true;
					}
				}

				_current = null;
				return false;
			}

			public readonly ResourceDictionary Current => _current!;

			public readonly ResourceDictionaryWalker GetEnumerator() => this;

			/// <summary>
			/// Clears the references the walk accumulated. Every call site stops at the first match, and an
			/// early exit otherwise leaves the ancestor and dictionary it stopped on rooted in the
			/// enumerator's stack slot. foreach calls this from a finally, so they don't outlive the loop.
			/// </summary>
			public void Dispose()
			{
				_containingDictionary = null;
				_candidate = null;
				_advanceFrom = null;
				_current = null;
			}
		}

		/// <summary>
		/// Retrieve the implicit Style for <see cref="ActualInstance"/> by walking the visual tree.
		/// </summary>
		internal Style? GetImplicitStyle(in SpecializedResourceDictionary.ResourceKey styleKey)
		{
			foreach (var dict in EnumerateResourceDictionaries(includeAppResources: true))
			{
				if (dict.TryGetValue(styleKey, out var style, shouldCheckSystem: false))
				{
					return style as Style;
				}
			}

			return null;
		}

		/// <summary>
		/// Propagate the current inheritable properties to the registered children.
		/// </summary>
		private void PropagateInheritedProperties(DependencyObject? childStore = null)
		{
			if (childStore is null && !ChildStoreList.HasAny(_childrenStores))
			{
				// Avoid doing any unnecessary work.
				return;
			}

			// Raise the property change for the current values
			var props = DependencyProperty.GetInheritedPropertiesForType(_originalObjectType);

			// Not using the ActualInstance property here because we need to get a WeakReference instead.
			var instanceRef = SelfWeakReference;

			void Propagate(DependencyObject store)
			{
				for (var propertyIndex = 0; propertyIndex < props.Length; propertyIndex++)
				{
					var prop = props[propertyIndex];

					// The GetValue call here needs to happen regardless of the precedence check.
					// Yes, it may appear like unnecessary work, but it's actually not.
					// The side effect is coming from TryRegisterInheritedProperties call in GetValue.
					var value = GetValue(prop);

					var precedence = GetCurrentHighestValuePrecedence(prop);
					if (precedence is not DependencyPropertyValuePrecedences.DefaultValue)
					{
						store.OnParentPropertyChangedCallback(instanceRef, prop, value);
					}
				}
			}

			if (childStore != null)
			{
				Propagate(childStore);

				// A non-FE store keeps its DataContext outside the property table: a child joining after it arrived
				// (e.g. the second Setter of a lazily-built VisualState) gets the cached one.
				if (_dataContextProperty is null && _properties?.InheritedDataContext is { } inheritedDataContext)
				{
					CallChildCallback(childStore, instanceRef, FrameworkElement.DataContextProperty, inheritedDataContext);
				}
			}
			else
			{
				foreach (var child in ChildStoreList.Enumerate(_childrenStores))
				{
					Propagate(child);
				}
			}

			PropagateInheritedNonLocalProperties(childStore);
		}

		private void PropagateInheritedNonLocalProperties(DependencyObject? childStore)
		{
			if (_inheritedForwardedProperties is null || _inheritedForwardedProperties.Count == 0)
			{
				// Avoid unnecessary AncestorsDictionary allocation and ActualInstance resolution.
				return;
			}

			// Propagate the properties that have been inherited from an other
			// parent, but that are not defined in the current instance.
			// This is used when a child is being added after the parent has already set its inheritable
			// properties.

			// Ancestors is a local cache to avoid walking up the tree multiple times.
			var ancestors = new AncestorsDictionary();

			// This alias is used to avoid the resolution of the underlying WeakReference during the
			// call to IsAncestor.
			var actualInstanceAlias = ActualInstance;

			foreach (var sourceInstanceProperties in _inheritedForwardedProperties!)
			{

				if (
					IsAncestor(actualInstanceAlias, ancestors, sourceInstanceProperties.Value.Target)
					|| (
						sourceInstanceProperties.Key.IsAttached
						&& actualInstanceAlias == sourceInstanceProperties.Value.Target
					)
				)
				{
					void Propagate(DependencyObject store)
					{
						store.OnParentPropertyChangedCallback(
							sourceInstanceProperties.Value,
							sourceInstanceProperties.Key,

							// Get the value from the parent that holds the master value
							(sourceInstanceProperties.Value.Target as DependencyObject)?.GetValue(sourceInstanceProperties.Key)
						);
					}

					if (childStore != null)
					{
						Propagate(childStore);
					}
					else
					{
						foreach (var child in ChildStoreList.Enumerate(_childrenStores))
						{
							Propagate(child);
						}
					}
				}
			}

			// Explicit dispose to return HashtableEx's internal array to the pool
			// without having to rely on GC's finalizers.
			ancestors.Dispose();
		}

		private static bool IsAncestor(DependencyObject? instance, AncestorsDictionary map, object ancestor)
		{
#if DEBUG
			var hashSet = new HashSet<DependencyObject>(Uno.ReferenceEqualityComparer<DependencyObject>.Default);
			if (instance != null)
			{
				hashSet.Add(instance);
			}
#endif

			bool isAncestor = false;

			if (ancestor != null && !map.TryGetValue(ancestor, out isAncestor))
			{
				// Max iterations for ancestor lookup
				var iterations = 1000;

				while (instance != null && iterations-- > 0)
				{
#if DEBUG
					var prevInstance = instance;
#endif
					instance = DependencyObjectExtensions.GetParent(instance) as DependencyObject;

#if DEBUG
					if (instance != null)
					{
						if (!hashSet.Add(instance))
						{
							throw new Exception($"Cycle detected: [{prevInstance}/{(prevInstance as FrameworkElement)?.Name}] has already added [{instance}/{(instance as FrameworkElement)?.Name}] as parent/");
						}
					}
#endif

					if (instance == ancestor)
					{
						isAncestor = true;
						break;
					}
				}

				if (iterations < 1)
				{
					var level =
#if DEBUG
						// Make layout cycles visible in debug builds, until Children.Add
						// validates for cycles.
						LogLevel.Error;
#else
						// Layout cycles are ignored in this function for release builds.
						LogLevel.Debug;
#endif

					if (ancestor.Log().IsEnabled(level))
					{
						ancestor.Log().Log(level, $"Possible cycle detected, ignoring ancestor [{ancestor}]");
					}

					isAncestor = false;
				}

				map.Set(ancestor, isAncestor);
			}

			return isAncestor;
		}

		internal DependencyObject ActualInstance => this;

		/// <summary>
		/// Creates a weak delegate for the specified PropertyChangedCallback callback.
		/// </summary>
		/// <param name="callback">The callback to reference</param>
		/// <remarks>
		/// This method is used to avoid creating a hard link between the source instance
		/// and the stored delegate for the instance, thus avoid memory leaks.
		/// We also do not need to clear the delegate created because it is already associated with the instance.
		///
		/// Note that this method is not generic to avoid the cost of trampoline resolution
		/// on Mono 4.2 and earlier, when Full AOT is enabled. This should be revised once this behavior is updated, or
		/// the cost of calling generic delegates is lowered.
		/// </remarks>
		private static void CreateWeakDelegate(
			PropertyChangedCallback callback,
			out PropertyChangedCallback weakCallback,
			out WeakReferenceReturnDisposable weakRelease)
		{
			var wr = WeakReferencePool.RentWeakReference(null, callback);

			weakCallback =
				(s, e) => (!wr.IsDisposed ? wr.Target as PropertyChangedCallback : null)?.Invoke(s, e);

			weakRelease = new WeakReferenceReturnDisposable(wr);
		}

		/// <summary>
		/// Creates a weak delegate for the specified ExplicitPropertyChangedCallback callback.
		/// </summary>
		/// <param name="callback">The callback to reference</param>
		/// <remarks>
		/// This method is used to avoid creating a hard link between the source instance
		/// and the stored delegate for the instance, thus avoid memory leaks.
		/// We also do not need to clear the delegate created because it is already associated with the instance.
		///
		/// Note that this method is not generic to avoid the cost of trampoline resolution
		/// on Mono 4.2 and earlier, when Full AOT is enabled. This should be revised once this behavior is updated, or
		/// the cost of calling generic delegates is lowered.
		/// </remarks>
		private static void CreateWeakDelegate(
			ExplicitPropertyChangedCallback callback,
			out ExplicitPropertyChangedCallback weakDelegate,
			out WeakReferenceReturnDisposable weakRelease)
		{
			var wr = WeakReferencePool.RentWeakReference(null, callback);

			weakDelegate =
				(instance, s, e) => (!wr.IsDisposed ? wr.Target as ExplicitPropertyChangedCallback : null)?.Invoke(instance, s, e);

			weakRelease = new WeakReferenceReturnDisposable(wr);
		}

		private struct WeakReferenceReturnDisposable
		{
			private readonly ManagedWeakReference _wr;

			public WeakReferenceReturnDisposable(ManagedWeakReference wr)
				=> _wr = wr;

			public void Dispose()
				=> WeakReferencePool.ReturnWeakReference(null, _wr);
		}

		private void RaiseCallbacks(
			DependencyObject actualInstanceAlias,
			DependencyPropertyDetails propertyDetails,
			object? previousValue,
			DependencyPropertyValuePrecedences previousPrecedence,
			object? newValue,
			DependencyPropertyValuePrecedences newPrecedence
		)
		{
			var hasPropagationBypass = _propagationBypass.Count != 0 || _propagationBypassed.Count != 0;

			// This check is present to avoid allocating if there is no bypass.
			var propertyPath = hasPropagationBypass ? new DependencyPropertyPath(actualInstanceAlias, propertyDetails.Property) : null;

			if (AreDifferent(newValue, previousValue))
			{
				var bypassesPropagation = hasPropagationBypass && _propagationBypass.Contains(propertyPath!);

				if (bypassesPropagation)
				{
					_propagationBypassed[propertyPath!] = previousValue;
				}

				InvokeCallbacks(actualInstanceAlias, propertyDetails.Property, propertyDetails, previousValue, previousPrecedence, newValue, newPrecedence, bypassesPropagation);
			}
			else if (
				hasPropagationBypass
				&& _propagationBypassed.ContainsKey(propertyPath!)
				&& !_propagationBypass.Contains(propertyPath, DependencyPropertyPath.Comparer.Default)
			)
			{
				// If unchanged, but previous value was set with propagation bypass enabled (and we are currently being set without bypass enabled),
				// then we should invoke callbacks so that the value can be propagated. This arises in animation scenarios.
				var unpropagatedPrevious = _propagationBypassed[propertyPath!];
				_propagationBypassed.Remove(propertyPath!);

				InvokeCallbacks(actualInstanceAlias, propertyDetails.Property, propertyDetails, unpropagatedPrevious, previousPrecedence, newValue, newPrecedence);
			}
			else if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
			{
				this.Log().Debug(
					$"Skipped raising PropertyChangedCallbacks because value for property {propertyDetails.Property.OwnerType}.{propertyDetails.Property.Name} remained identical."
				);
			}
		}

		private static DependencyPropertyChangedEventArgsPool _dpChangedEventArgsPool =
			new(Uno.UI.FeatureConfiguration.DependencyProperty.DependencyPropertyChangedEventArgsPoolSize);

		private void InvokeCallbacks(
			DependencyObject actualInstanceAlias,
			DependencyProperty property,
			DependencyPropertyDetails propertyDetails,
			object? previousValue,
			DependencyPropertyValuePrecedences previousPrecedence,
			object? newValue,
			DependencyPropertyValuePrecedences newPrecedence,
			bool bypassesPropagation = false
		)
		{
			var propertyMetadata = property.Metadata;

			if (propertyMetadata is FrameworkPropertyMetadata frameworkPropertyMetadata)
			{
				if (frameworkPropertyMetadata.Options.HasLogicalChild())
				{
					UpdateAutoParent(actualInstanceAlias, previousValue, newValue);
				}

				if (frameworkPropertyMetadata.Options.HasAffectsMeasure())
				{
					actualInstanceAlias.InvalidateMeasure();
				}

				if (frameworkPropertyMetadata.Options.HasAffectsArrange())
				{
					actualInstanceAlias.InvalidateArrange();
				}

				if (frameworkPropertyMetadata.Options.HasAffectsRender())
				{
					// Uno TODO: What should we do here for non-UIElements (if anything is needed)?
					if (actualInstanceAlias is UIElement elt)
					{
						var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(elt);
						visual.Compositor.InvalidateRender(visual);
					}
				}

				// Raise the property change for generic handlers for inheritance
				if (frameworkPropertyMetadata.Options.HasInherits())
				{
					if (ChildStoreList.HasAny(_childrenStores))
					{
						// Minted only once we know there is an inheriting child: a leaf object never
						// reaches this and so never rents a weak self-handle.
						var instanceRef = SelfWeakReference;
						foreach (var child in ChildStoreList.Enumerate(_childrenStores))
						{
							CallChildCallback(child, instanceRef, property, newValue);
						}
					}
				}
			}
			else
			{
				if (property.IsDependencyObjectCollection)
				{
					// Force the parent of a DependencyObjectCollection to the current instance/
					// There is no public UWP API that allows to set the parent of a DependencyObject,
					// even though defining a DependencyObjectCollection dependency property automatically propagates
					// the compiled and normal bindings properly. We emulate this behavior here, but only if the
					// metadata is PropertyMetadata, not FrameworkPropertyMetadata.
					UpdateAutoParent(actualInstanceAlias, previousValue, newValue);
				}
			}

			// Raise the callback for backing fields update before PropertyChanged to get
			// the backingfield updated, in case the PropertyChanged handler reads the
			// dependency property value through the cache.
			propertyMetadata.RaiseBackingFieldUpdate(actualInstanceAlias, newValue);

			var eventArgs = _dpChangedEventArgsPool.Rent();
			eventArgs.PropertyInternal = property;
			eventArgs.OldValueInternal = previousValue;
			eventArgs.NewValueInternal = newValue;
			eventArgs.OldPrecedenceInternal = previousPrecedence;
			eventArgs.NewPrecedenceInternal = newPrecedence;
			eventArgs.BypassesPropagationInternal = bypassesPropagation;

			// Raise the changes for the callback register to the property itself
			if (propertyMetadata.HasPropertyChanged)
			{
				propertyMetadata.RaisePropertyChangedNoNullCheck(actualInstanceAlias, eventArgs);
			}

			// Ensure binding is propagated
			OnDependencyPropertyChanged(propertyDetails, newValue);

			// Raise the common property change callback of WinUI
			// This is raised *after* the data bound properties are updated
			// but before the registered property callbacks
			if (actualInstanceAlias is IDependencyObjectInternal doInternal)
			{
				doInternal.OnPropertyChanged2(eventArgs);
			}

			// Raise the changes for the callbacks register through RegisterPropertyChangedCallback.
			if (propertyDetails.CanRaisePropertyChanged)
			{
				propertyDetails.RaisePropertyChangedNoNullCheck(actualInstanceAlias, eventArgs);
			}

			// Raise the property change for generic handlers
			var currentCallbacks = _genericCallbacks.Data;
			if (currentCallbacks.Length > 0)
			{
				var instanceRef = SelfWeakReference;
				for (var callbackIndex = 0; callbackIndex < currentCallbacks.Length; callbackIndex++)
				{
					var callback = currentCallbacks[callbackIndex];
					callback.Invoke(instanceRef, property, eventArgs);
				}
			}

			// Cleanup to avoid leaks
			eventArgs.OldValueInternal = null;
			eventArgs.NewValueInternal = null;

			_dpChangedEventArgsPool.Return(eventArgs);
		}

		private void CallChildCallback(DependencyObject childStore, ManagedWeakReference instanceRef, DependencyProperty property, object? newValue)
		{
			var propagateUnregistering = (_unregisteringInheritedProperties || _parentUnregisteringInheritedProperties) && property == _dataContextProperty;
			try
			{
				if (propagateUnregistering)
				{
					childStore._parentUnregisteringInheritedProperties = true;
				}

				childStore.OnParentPropertyChangedCallback(instanceRef, property, newValue);
			}
			finally
			{
				if (propagateUnregistering)
				{
					childStore._parentUnregisteringInheritedProperties = false;
				}
			}
		}

		/// <summary>
		/// Updates the parent of the <paramref name="newValue"/> to the
		/// <paramref name="actualInstanceAlias"/> and resets the parent of <paramref name="previousValue"/>.
		/// </summary>
		private void UpdateAutoParent(DependencyObject actualInstanceAlias, object? previousValue, object? newValue)
		{
			if (
				previousValue is DependencyObject previousObject
				&& ReferenceEquals(previousObject.GetParent(), actualInstanceAlias)
			)
			{
				previousObject.SetParent(null);

				// MUX Reference: CDependencyObject::LeaveEffectiveValue (PropertySystem.cpp:1355-1403,
				// commit fc2f82117) — a DO value replaced on a live owner leaves the tree at set-time.
				// TODO Uno: WinUI gates on pDP->IsVisualTreeProperty(); Uno's closest curated equivalent
				// is the auto-parent (LogicalChild) set that reaches this method.
				if (IsActive)
				{
					LeaveObjectProperty(previousObject, null, new Uno.UI.Xaml.LeaveParams(isLive: true));
				}
			}

			if (newValue is DependencyObject newObject)
			{
				newObject.SetParent(actualInstanceAlias);

				// MUX Reference: CDependencyObject::EnterEffectiveValue (PropertySystem.cpp:1093-1161,
				// commit fc2f82117) — a DO assigned to a visual-tree property of a live owner enters the
				// tree at set-time (isLive = IsActive()), so it carries a theme before any of its
				// {ThemeResource} values resolve. Dead (non-live) enters only serve namescope
				// registration in WinUI, which Uno has not ported — skipped here.
				if (IsActive)
				{
					EnterObjectProperty(newObject, null, new Uno.UI.Xaml.EnterParams(isLive: true));
				}
			}
		}

		/// <summary>
		/// Sets the value in the proper layer of the value precedence stack
		/// </summary>
		/// <param name="instance">The instance on which the property is attached</param>
		/// <param name="value">The value to set</param>
		/// <param name="precedence">The value precedence to assign</param>
		private void SetValueInternal(
			object? value,
			DependencyPropertyValuePrecedences precedence,
			DependencyPropertyDetails propertyDetails
		)
		{
			if (value != null
				&& value != DependencyProperty.UnsetValue
				&& ((propertyDetails.Property.Metadata as FrameworkPropertyMetadata)?.Options.HasAutoConvert() ?? false))
			{
				if (value?.GetType() != propertyDetails.Property.Type)
				{
					value = Convert.ChangeType(value, propertyDetails.Property.Type, CultureInfo.CurrentCulture);
				}
			}

			if (value == null && !propertyDetails.Property.IsTypeNullable)
			{
				// This probably shouldn't exist. We should fix cases that are broken.
				// Most (if not all) broken cases appear to be related to TemplatedParent being null incorrectly when applying styles.
				// This should be re-validated after https://github.com/unoplatform/uno/issues/1621 is fixed.
				value = GetDefaultValue(propertyDetails.Property);
			}

			// For PropMethodCall Coercion/Animation: seed ModifiedValue with the real backing field value
			// before EnsureModifiedValue() would read stale _value (which is UnsetValue for PropMethodCall).
			if (propertyDetails.IsPropMethodCall
				&& propertyDetails.GetModifiedValue() == null
				&& value != DependencyProperty.UnsetValue
				&& (precedence == DependencyPropertyValuePrecedences.Coercion
					|| precedence == DependencyPropertyValuePrecedences.Animations))
			{
				propertyDetails.InitializeModifiedValue(GetValueFromMethodCall(propertyDetails.Property));
			}

			propertyDetails.SetValue(value, precedence);

			if (value == DependencyProperty.UnsetValue && precedence >= DependencyPropertyValuePrecedences.Local)
			{
				ReevaluateBaseValue(propertyDetails);
			}

			if (propertyDetails.Property.IsPropMethodCall)
			{
				var highestPrecedence = propertyDetails.CurrentHighestValuePrecedence;
				if (highestPrecedence == DependencyPropertyValuePrecedences.DefaultValue)
				{
					SetValueViaMethodCall(propertyDetails.Property, GetDefaultValue(propertyDetails.Property));
				}
				else if (highestPrecedence <= DependencyPropertyValuePrecedences.Animations)
				{
					// Coercion/Animation values ARE stored in ModifiedValue; GetEffectiveValue works.
					SetValueViaMethodCall(propertyDetails.Property, propertyDetails.GetEffectiveValue());
				}
				else if (value != DependencyProperty.UnsetValue && precedence == highestPrecedence)
				{
					// Base value: pass incoming value directly, avoiding store-then-read-back.
					// A write below the current precedence (a Style value under a Local one) leaves the backing field alone.
					SetValueViaMethodCall(propertyDetails.Property, value);
				}
				// else: ClearValue (UnsetValue) where ReevaluateBaseValue already called
				// SetValueInternal recursively with the style/default value.
			}
		}

		private void ReevaluateBaseValue(DependencyPropertyDetails propertyDetails)
		{
			// When local value or style value are cleared, we want to re-evaluate base value and set the value with the right precedence.
			// The new base value will either be an applied style (explicit or implicit) or the built-in style.
			var actualInstance = ActualInstance;
			if (actualInstance is FrameworkElement fe &&
				fe.TryGetValueFromStyle(propertyDetails.Property, out var valueFromStyle) &&
				valueFromStyle != DependencyProperty.UnsetValue)
			{
				SetValueInternal(valueFromStyle, DependencyPropertyValuePrecedences.Style, propertyDetails);
			}
			else if (actualInstance is Control control &&
				control.TryGetValueFromBuiltInStyle(propertyDetails.Property, out var valueFromBuiltInStyle) &&
				valueFromBuiltInStyle != DependencyProperty.UnsetValue)
			{
				SetValueInternal(valueFromBuiltInStyle, DependencyPropertyValuePrecedences.BuiltInStyle, propertyDetails);
			}
		}

		/// <summary>
		/// Determines if the two values are different, based on the type of the objects.
		/// </summary>
		/// <param name="previousValue">The previous value</param>
		/// <param name="newValue">The new value</param>
		/// <returns>True if different, otherwise false</returns>
		/// <remarks>
		/// This comparison uses value for value types, references for reference types. Callers depend on
		/// that: coercions that return a shared box per constant stay value-equal here, so a ReferenceEquals
		/// fast path would change change-detection for them.
		/// </remarks>
		internal static bool AreDifferent(object? previousValue, object? newValue)
		{
			if (newValue is ValueType || newValue is string)
			{
				return !object.Equals(previousValue, newValue);
			}
			else
			{
				return !object.ReferenceEquals(previousValue, newValue);
			}
		}

		internal bool HasLocalOrModifierValue(DependencyProperty dp)
		{
			var precedence = GetCurrentHighestValuePrecedence(dp);

			// TODO Uno Specific: The check is a bit different in WinUI, but should have the same effect.
			bool hasLocalValue = !(
				precedence == DependencyPropertyValuePrecedences.DefaultValue ||
				precedence == DependencyPropertyValuePrecedences.BuiltInStyle ||
				precedence == DependencyPropertyValuePrecedences.Style);

			return hasLocalValue;
		}

		/// <summary>Called when the parent changes, before the registered parent-changed callbacks.</summary>
		private protected virtual void OnParentChangedCore(object? parent)
		{
		}

		private void OnParentChanged(object? previousParent, object? value)
		{
			OnParentChangedCore(value);

			if (_parentChangedCallbacks.Data.Length != 0)
			{
				var actualInstanceAlias = ActualInstance;
				var args = new DependencyObjectParentChangedEventArgs(previousParent, value);

				var currentCallbacks = _parentChangedCallbacks.Data;
				for (var parentCallbackIndex = 0; parentCallbackIndex < currentCallbacks.Length; parentCallbackIndex++)
				{
					var handler = currentCallbacks[parentCallbackIndex];
					handler.Invoke(actualInstanceAlias, null, args);
				}
			}

			CheckThemeBindings(previousParent, value);
		}

		/// <summary>
		/// If we're being unloaded, save the current theme. If we're being loaded, check if application theme has changed since theme
		/// bindings were last applied, and update if needed.
		/// </summary>
		private void CheckThemeBindings(object? previousParent, object? value)
		{
			if (ActualInstance is FrameworkElement frameworkElement)
			{
				if (value == null && previousParent != null)
				{
					_themeLastUsed = Application.Current?.RequestedThemeForResources;
				}
				else if (previousParent == null && value != null && _themeLastUsed is { } previousTheme)
				{
					_themeLastUsed = null;
					if (Application.Current?.RequestedThemeForResources is { } currentTheme && !previousTheme.Equals(currentTheme))
					{
						Application.PropagateResourcesChanged(frameworkElement, ResourceUpdateReason.ThemeResource);
					}
				}
			}
		}

		/// <summary>
		/// Set theme used when applying theme-bound values.
		/// </summary>
		/// <param name="resourceKey">Key for the theme used</param>
		internal void SetLastUsedTheme(SpecializedResourceDictionary.ResourceKey? resourceKey) => _themeLastUsed = resourceKey;

		/// <summary>
		/// Whether setting the property reaches more than its metadata callback: a callback on it or on every property,
		/// a binding on it, or a resource reference that a local value would clear.
		/// </summary>
		/// <remarks>Its owner may defer the value only while this is false, see <see cref="SetPendingValue"/>.</remarks>
		internal bool HasPropertyObservers(DependencyProperty property)
			=> _genericCallbacks.Data.Length > 0
				|| _resourceBindings?.GetBindingsForProperty(property) is not null
				|| _themeResources?.Get(property, DependencyPropertyValuePrecedences.Local) is not null
				|| _properties?.PeekPropertyDetails(property) is { } details && (details.HasPropertyChangedCallbacks || details.GetBinding() is not null);

		/// <summary>
		/// Marks the local value of the property as out of date: the owner, an <see cref="IPendingPropertyValueSource"/>,
		/// supplies the current one when anything next looks the property up.
		/// </summary>
		internal void SetPendingValue(DependencyProperty property)
		{
			Debug.Assert(this is IPendingPropertyValueSource);
			Properties.SetPendingValue(property);
		}

		internal void ClearPendingValue(DependencyProperty property)
		{
			if (_properties?.PeekPropertyDetails(property) is { HasPendingValue: true } details)
			{
				details.HasPendingValue = false;
			}
		}

		// Writes the deferred local value without raising a change: its owner defers it only while nothing observes it, and
		// has already done what its own changed callback would do. That callback still runs, once per deferred value: for
		// TextBlock.Text it invalidates measure again, so a read of Text can queue one more layout pass, even during layout.
		internal void ApplyPendingValue(DependencyPropertyDetails details)
		{
			var source = (IPendingPropertyValueSource)this;
			if (!source.CanSupplyPendingValue)
			{
				return;
			}

			details.HasPendingValue = false;
			SetValueInternal(source.GetPendingValue(details.Property), DependencyPropertyValuePrecedences.Local, details);
		}

		internal IEnumerable<ResourceBinding> GetResourceBindingsForProperty(DependencyProperty dependencyProperty)
			=> _resourceBindings?.GetBindingsForProperty(dependencyProperty)
				?? Enumerable.Empty<ResourceBinding>();

		/// <summary>
		/// Enables hard references for internal fields for faster access
		/// </summary>
		/// <remarks>
		/// Calling this method may cause memory leaks and must be used along with <see cref="DisableHardReferences"/>.
		/// The use case is for FrameworkElement instances that can be Loaded and Unloaded, and for which the Unloaded
		/// state is ensured to happen in such a way that memory leaks cannot happen.
		/// </remarks>
		internal void TryEnableHardReferences()
		{
			if (FeatureConfiguration.DependencyObject.IsStoreHardReferenceEnabled)
			{
				_hardParentRef = Parent;
			}
		}

		/// <summary>
		/// Disables hard references for internal fields created by <see cref="EnableHardReferences"/>
		/// </summary>
		internal void DisableHardReferences()
		{
			if (FeatureConfiguration.DependencyObject.IsStoreHardReferenceEnabled)
			{
				_hardParentRef = null;
			}
		}

		/// <summary>
		/// Determines if <see cref="EnableHardReferences"/> has been called
		/// </summary>
		internal bool AreHardReferencesEnabled => _hardParentRef != null;

		private class DependencyPropertyPath : IEquatable<DependencyPropertyPath?>
		{
			public DependencyPropertyPath(DependencyObject instance, DependencyProperty property)
			{
				Instance = instance;
				Property = property;
			}

			public DependencyObject Instance { get; }

			public DependencyProperty Property { get; }

			public override int GetHashCode()
				=> Instance.GetHashCode() ^
					Property.UniqueId.GetHashCode();

			public override bool Equals(object? obj)
				=> Equals(obj as DependencyPropertyPath);

			public bool Equals(DependencyPropertyPath? other)
				=> other != null &&
					ReferenceEquals(this.Instance, other.Instance) &&
					this.Property.UniqueId == other.Property.UniqueId;

			public class Comparer : IEqualityComparer<DependencyPropertyPath?>
			{
				public static Comparer Default { get; } = new Comparer();

				private Comparer()
				{
				}

				public bool Equals(DependencyPropertyPath? x, DependencyPropertyPath? y)
					=> x?.Equals(y) ?? false;

				public int GetHashCode(DependencyPropertyPath? obj)
					=> obj?.GetHashCode() ?? 0;
			}
		}
	}
}
