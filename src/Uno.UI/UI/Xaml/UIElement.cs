using Windows.Foundation;
using System.Linq;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Collections.Generic;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.Disposables;
using Microsoft.UI.Xaml.Controls;
using Uno.UI;
using Uno;
using Uno.UI.Controls;
using Uno.UI.Media;
using System;
using System.Collections;
using System.Numerics;
using System.Reflection;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.UI.Core;
using System.Runtime.CompilerServices;
using System.Text;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Core;
using Uno.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Composition;
using Windows.Graphics.Display;
using Uno.UI.Extensions;
using Microsoft.UI.Xaml.Documents;
using Windows.ApplicationModel.Core;
using Microsoft.UI.Input;
using Uno.UI.Xaml.Media;
using Uno.UI.Xaml.Core.Scaling;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Foundation.Metadata;
using Uno.UI.DataBinding;
using Microsoft.UI.Xaml.Hosting;
using Uno.UI.Dispatching;
using Uno.Collections;
using Uno.UI.Xaml.Controls;
using Uno.Helpers;


namespace Microsoft.UI.Xaml
{
	public partial class UIElement : DependencyObject, IXUidProvider, IVisualElement, IVisualElement2
	{
		private protected static bool _traceLayoutCycle;
#if !__SKIA__
		private bool _warnedAboutTranslation;
#endif

		private static readonly TypedEventHandler<UIElement, BringIntoViewRequestedEventArgs> OnBringIntoViewRequestedHandler =
			(UIElement sender, BringIntoViewRequestedEventArgs args) => sender.OnBringIntoViewRequested(args);

		private static readonly Type[] _bringIntoViewRequestedArgs = new[] { typeof(BringIntoViewRequestedEventArgs) };

		private string _uid;

		private Vector3 _translation = Vector3.Zero;
		internal bool HasCompositionChildVisual { get; set; }

		private InputCursor _protectedCursor;
		// Only ever used by the ProtectedCursor setter below, which almost no element touches.
		private SerialDisposable _disposedEventDisposable;


		public Size DesiredSize => Visibility == Visibility.Visible && HasLayoutStorage ? m_desiredSize : default;

		//private protected virtual void PrepareState()
		//{
		//	// This is part of the WinUI internal API and is invoked at the end of DXamlCore.GetPeerPrivate
		//	// but to avoid invoking a virtual method in ctor ** THIS IS NOT INVOKED BY DEFAULT IN UNO **.
		//	// It has to be manually invoked at the end of the ctor of your control
		//}

		#region EffectiveViewport
		public static void RegisterAsScrollPort(UIElement element)
			=> element.IsScrollPort = true;

		internal bool IsScrollPort { get; private set; }

		// This are fulfilled by the ScrollViewer for the EffectiveViewport computation,
		// but it should actually be computed based on clipping vs desired size.
		internal Point ScrollOffsets { get; private protected set; }

#if !__SKIA__
		// This is the local viewport of the element, i.e. where the element can draw content once clipping has been applied.
		// This is expressed in local coordinate space.
		internal Rect Viewport { get; private set; } = Rect.Infinite;
#endif
		#endregion

		/// <summary>
		/// Is this view the top of the managed visual tree
		/// </summary>
		/// <remarks>This differs from the XamlRoot be being true for the root element of a native Popup.</remarks>
		internal bool IsVisualTreeRoot { get; set; }

		private void Initialize()
		{
			SubscribeToOverridenRoutedEvents();
		}

#if SUPPORTS_RTL
		internal Matrix3x2 GetFlowDirectionTransform()
		{
			var inMirroredSubtree = ShouldMirrorVisual();

			// Text surfaces lay their own content out for right-to-left: the engines emit glyphs in
			// visual order and align the lines themselves, so the element-level flip would mirror
			// output that is already correct. WinUI cancels the flip with a second mirror inside its
			// text drawing context; here it is suppressed instead.
			var isMirroredTextSurface = this is FrameworkElement { FlowDirection: FlowDirection.RightToLeft }
				and (TextBlock or RichTextBlock or RichTextBlockOverflow);

			return inMirroredSubtree ^ isMirroredTextSurface
				? new Matrix3x2(-1.0f, 0.0f, 0.0f, 1.0f, (float)RenderSize.Width, 0.0f)
				: Matrix3x2.Identity;
		}

		private bool ShouldMirrorVisual()
		{
			if (this is not FrameworkElement fe)
			{
				return false;
			}

			var parent = VisualTreeHelper.GetParent(this);
			while (parent is not null)
			{
				if (parent is FrameworkElement feParent)
				{
					// The popup panel covers the whole window and positions its child in absolute coordinates, so it never mirrors itself;
					// popup content (whose flow direction is forwarded from the flyout's placement target) mirrors relative to the panel.
					return fe is not PopupPanel && fe.FlowDirection != feParent.FlowDirection;
				}

				parent = VisualTreeHelper.GetParent(parent);
			}

			return false;
		}
#endif

		private void SubscribeToOverridenRoutedEvents()
		{
			// Overridden Events are registered from constructor to ensure they are
			// registered first in event handlers.
			// https://docs.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.control.onpointerpressed#remarks

			var implementedEvents = GetImplementedRoutedEvents();

			if (implementedEvents.HasFlag(RoutedEventFlag.BringIntoViewRequested))
			{
				BringIntoViewRequested += OnBringIntoViewRequestedHandler;
			}
		}

		internal RoutedEventFlag GetImplementedRoutedEvents()
		{
			var type = GetType();

			if (UIElementGeneratedProxy.TryGetImplementedRoutedEvents(GetType(), out var result))
			{
				return result;
			}

			RoutedEventFlag implementedRoutedEvents;

			var baseClass = type.BaseType;
			if (baseClass == null || type == typeof(Control) || type == typeof(UIElement))
			{
				implementedRoutedEvents = RoutedEventFlag.None;
			}
			else
			{
				implementedRoutedEvents = EvaluateImplementedUIElementRoutedEvents();

				if (this is Control c)
				{
					implementedRoutedEvents |= c.EvaluateImplementedControlRoutedEvents();
				}
			}

			UIElementGeneratedProxy.RegisterImplementedRoutedEvents(type, implementedRoutedEvents);

			return implementedRoutedEvents;
		}

		internal RoutedEventFlag EvaluateImplementedUIElementRoutedEvents()
		{
			RoutedEventFlag result = RoutedEventFlag.None;

			if (GetIsEventOverrideImplemented(OnBringIntoViewRequested))
			{
				result |= RoutedEventFlag.BringIntoViewRequested;
			}

			return result;
		}

		private protected virtual void OnChildDesiredSizeChanged(UIElement child)
		{
			InvalidateMeasure();
		}

		private protected static bool GetIsEventOverrideImplemented<T>(Action<T> action)
		{
			return GetIsEventOverrideImplemented((Delegate)action);
		}

		private protected static bool GetIsEventOverrideImplemented(Delegate d)
		{
			var method = d.Method;
			return method != null
				&& method.IsVirtual
				&& method.DeclaringType != typeof(UIElement)
				&& method.DeclaringType != typeof(Control);
		}

		/// <summary>
		/// Provide an instance-specific default value for the specified property
		/// </summary>
		/// <remarks>
		/// In general, it is best do define the property default value using <see cref="PropertyMetadata"/>.
		/// </remarks>
		internal virtual bool GetDefaultValue2(DependencyProperty property, out object defaultValue)
		{
			if (property == KeyboardAcceleratorsProperty)
			{
				defaultValue = new KeyboardAcceleratorCollection(this);
				return true;
			}

			defaultValue = null;
			return false;
		}

		/// <summary>
		/// Gets the size that this UIElement computed during the arrange pass of the layout process.
		/// </summary>
		public Vector2 ActualSize => new Vector2((float)GetActualWidth(), (float)GetActualHeight());

		/// <summary>
		/// Gets the position of this UIElement, relative to its parent, computed during the arrange pass of the layout process.
		/// </summary>
		public Vector3 ActualOffset
		{
			get
			{
				return new Vector3((float)LayoutSlotWithMarginsAndAlignments.X, (float)LayoutSlotWithMarginsAndAlignments.Y, 0f);
			}
		}

		/// <summary>
		/// Gets or sets the x, y, and z rendering position of the element.
		/// </summary>
		public Vector3 Translation
		{
			get => _translation;
			set
			{
				if (_translation != value)
				{
					_translation = value;

#if !__SKIA__
					if (!_warnedAboutTranslation &&
						(_translation.X != 0 || _translation.Y != 0))
					{
						_warnedAboutTranslation = true;
						if (this.Log().IsEnabled(LogLevel.Warning))
						{
							this.Log().LogWarning("Translation supports only Z-axis on this target.");
						}
					}
#endif

					UpdateShadow();
					InvalidateArrange();
				}
			}
		}

		public Shadow Shadow
		{
			get => (Shadow)GetValue(ShadowProperty);
			set => SetValue(ShadowProperty, value);
		}

		public static DependencyProperty ShadowProperty { get; } =
			DependencyProperty.Register(
				nameof(Shadow),
				typeof(Shadow),
				typeof(UIElement),
				new FrameworkPropertyMetadata(default(Shadow), OnShadowChanged));

		private static void OnShadowChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
		{
			if (dependencyObject is UIElement uiElement)
			{
				uiElement.UpdateShadow();
			}
		}

		private void UpdateShadow()
		{
			if (Shadow == null || Translation.Z <= 0)
			{
				UnsetShadow();
			}
			else
			{
				SetShadow();
			}
		}

		partial void SetShadow();

		partial void UnsetShadow();

		internal bool IsLeavingFrame { get; set; }

		private protected virtual double GetActualWidth() => 0;

		private protected virtual double GetActualHeight() => 0;

		string IXUidProvider.Uid
		{
			get => _uid;
			set
			{
				_uid = value;
				OnUidChangedPartial();
			}
		}

		partial void OnUidChangedPartial();

		#region VirtualizationInformation
		private VirtualizationInformation _virtualizationInformation;
		internal VirtualizationInformation GetVirtualizationInformation() => _virtualizationInformation ??= new VirtualizationInformation(this);

		// Unlike GetVirtualizationInformation, these match WinUI: reading never allocates, so children an app added manually stay null.
		internal VirtualizationInformation GetVirtualizationInformationOrNull() => _virtualizationInformation;
		internal void InitVirtualizationInformation() => GetVirtualizationInformation();

		/// <summary>
		/// Marks this control as a container generated by, eg, a <see cref="Selector"/>, rather than an element explicitly
		/// defined in xaml.
		/// </summary>
		internal bool IsGeneratedContainer
		{
			get => _virtualizationInformation?.IsGeneratedContainer ?? false;
			set => GetVirtualizationInformation().IsGeneratedContainer = value;
		}

		/// <summary>
		/// Marks this as a container defined in the root of an ItemTemplate, so that it can be handled appropriately when recycled.
		/// </summary>
		internal bool IsContainerFromTemplateRoot
		{
			get => _virtualizationInformation?.IsContainerFromTemplateRoot ?? false;
			set => GetVirtualizationInformation().IsContainerFromTemplateRoot = value;
		}

		/// <summary>
		/// Marks this as a container defined in the root of an ItemTemplate, so that it can be handled appropriately when cleared.
		/// </summary>
		internal bool IsOwnContainer
		{
			get => _virtualizationInformation?.IsOwnContainer ?? false;
			set => GetVirtualizationInformation().IsOwnContainer = value;
		}

		#endregion

		#region Clip DependencyProperty

		public RectangleGeometry Clip
		{
			get { return (RectangleGeometry)this.GetValue(ClipProperty); }
			set { this.SetValue(ClipProperty, value); }
		}

		public static DependencyProperty ClipProperty { get; } =
			DependencyProperty.Register(
				"Clip",
				typeof(RectangleGeometry),
				typeof(UIElement),
				new FrameworkPropertyMetadata(
					null,
					(s, e) => ((UIElement)s)?.OnClipChanged(e)
				)
			);

		private void OnClipChanged(DependencyPropertyChangedEventArgs e)
		{
			var oldValue = e.OldValue as RectangleGeometry;
			var newValue = e.NewValue as RectangleGeometry;
			if (oldValue is not null)
			{
				oldValue.GeometryChanged -= ApplyClip;
			}

			// The clip could change, but the new instance is equivalent to the old one.
			// In this case, we don't want to ApplyClip.
			// NOTE: This is NOT a performance optimizations.
			// On Wasm, ApplyClip invalidates arrange, so, if Clip is set during arrange, we will end up with layout cycle if we always call ApplyClip.
			// NOTE 2: It's more ideal if clip changes don't invalidate arrange in the first place.
			if (oldValue?.Rect != newValue?.Rect || oldValue?.Transform?.ToMatrix(default) != newValue?.Transform?.ToMatrix(default))
			{
				ApplyClip();
			}


			if (newValue is not null)
			{
				newValue.GeometryChanged += ApplyClip;
			}
		}

		#endregion

		#region RenderTransform Dependency Property

		/// <summary>
		/// This is a Transformation for a UIElement.  It binds the Render Transform to the View
		/// </summary>
		[GeneratedDependencyProperty(DefaultValue = null, ChangedCallback = true)]
		public partial Transform RenderTransform { get; set; }

		private void OnRenderTransformChanged(Transform _, Transform transform)
		{
			var flowDirectionTransform = _renderTransform?.FlowDirectionTransform ?? Matrix3x2.Identity;

			_renderTransform?.Dispose();

			if (transform is not null || !flowDirectionTransform.IsIdentity || _transitionTarget is not null)
			{
				_renderTransform = new NativeRenderTransformAdapter(this, transform, RenderTransformOrigin, flowDirectionTransform);
				OnRenderTransformSet();
			}
			else
			{
				// Sanity
				_renderTransform = null;
			}
		}

		internal NativeRenderTransformAdapter _renderTransform;

		partial void OnRenderTransformSet();
		#endregion

		#region RenderTransformOrigin Dependency Property

		/// <summary>
		/// This is a Transformation for a UIElement.  It binds the Render Transform to the View
		/// </summary>
		[GeneratedDependencyProperty(ChangedCallback = true)]
		public partial Point RenderTransformOrigin { get; set; }

		private static object GetRenderTransformOriginDefaultValue() => default(Point);

		private void OnRenderTransformOriginChanged(Point _, Point origin)
			=> _renderTransform?.UpdateOrigin(origin);
		#endregion

#if __SKIA__
		#region Projection Dependency Property

		private Media.Projection _projection;

		/// <summary>
		/// Gets or sets the perspective projection (3-D effect) to apply when rendering this element.
		/// </summary>
		[GeneratedDependencyProperty(DefaultValue = null, ChangedCallback = true)]
		public partial Media.Projection Projection { get; set; }

		private IDisposable _projectionChangedRegistration;

		private void OnProjectionChanged(Media.Projection oldValue, Media.Projection newValue)
		{
			if (oldValue is not null)
			{
				oldValue.Owner = null;
			}

			_projectionChangedRegistration?.Dispose();
			_projectionChangedRegistration = null;
			_projection = newValue;

			if (newValue is not null)
			{
				newValue.Owner = this;
				// Weak registration: a projection shared through a Style must not root discarded elements.
				_projectionChangedRegistration = newValue.RegisterChanged(OnProjectionPropertyChanged);
			}

			// Update the visual transform
			UpdateProjection();
		}

		private void OnProjectionPropertyChanged(object sender, EventArgs e)
		{
			UpdateProjection();
		}

		private void UpdateProjection()
		{
			// Trigger a transform update through the render transform adapter
			// The adapter will combine RenderTransform with Projection
			if (_renderTransform is not null)
			{
				_renderTransform.UpdateSize(_renderTransform.CurrentSize);
			}
			else if (_projection is not null)
			{
				// Create a minimal adapter to apply the projection
				_renderTransform = new Uno.UI.Media.NativeRenderTransformAdapter(this, RenderTransform, RenderTransformOrigin);
			}
		}

		/// <summary>
		/// Gets the current projection for internal use.
		/// </summary>
		internal Media.Projection GetProjection() => _projection;

		#endregion
#endif

		/// <summary>
		/// Attempts to set the focus on the UIElement.
		/// </summary>
		/// <param name="value">Specifies how focus was set, as a value of the enumeration.</param>
		/// <returns>True if focus was set to the UIElement, or focus was already on the UIElement. False if the UIElement is not focusable.</returns>
		public bool Focus(FocusState value) => FocusImpl(value);

		internal void Unfocus()
		{
			var hasFocus = FocusProperties.HasFocusedElement(this);
			if (hasFocus)
			{
				var focusManager = VisualTree.GetFocusManagerForElement(this);

				// Set the focus on the next focusable control.
				// If we are trying to set focus in a changing focus event handler, we will end up leaving focus on the disabled control.
				// As a result, we fail fast here. This is being tracked by Bug 9840123
				focusManager?.ClearFocus();
			}
		}

		public GeneralTransform TransformToVisual(UIElement visual)
			=> new MatrixTransform { Matrix = new Matrix(GetTransform(from: this, to: visual)) };

		protected virtual void OnVisibilityChanged(Visibility oldValue, Visibility newVisibility)
		{
			OnVisibilityChangedPartial(oldValue, newVisibility);

			// Part of the logic from MUX uielement.cpp VisibilityState
			if (newVisibility != Visibility.Visible)
			{
				var hasFocus = FocusProperties.HasFocusedElement(this);
				if (hasFocus)
				{
					var focusManager = VisualTree.GetFocusManagerForElement(this);

					// Set the focus on the next focusable control.
					// If we are trying to set focus in a changing focus event handler, we will end up leaving focus on the disabled control.
					// As a result, we fail fast here. This is being tracked by Bug 9840123
					focusManager?.SetFocusOnNextFocusableElement(focusManager.GetRealFocusStateForFocusedElement(), true);
				}
			}

			if (this.GetParent() is UIElement parent)
			{
				// Sometimes the measure algorithms are using the Visibility
				// of their children. So we need to make sure they are reevaluated
				// when visibility changes.
				parent.InvalidateMeasure();
			}
		}

		partial void OnVisibilityChangedPartial(Visibility oldValue, Visibility newValue);

		private protected void UpdateLastUsedTheme()
		{
			((DependencyObject)this).SetLastUsedTheme(Application.Current?.RequestedThemeForResources);
		}

#nullable enable
		protected virtual AutomationPeer? OnCreateAutomationPeer() => null;

		internal AutomationPeer? OnCreateAutomationPeerInternal() => OnCreateAutomationPeer();


		internal static Matrix3x2 GetTransform(UIElement from, UIElement? to)
		{
			if (from == to || !from.IsInLiveTree || (to is { IsVisualTreeRoot: false, IsInLiveTree: false }))
			{
				return Matrix3x2.Identity;
			}

#if __SKIA__
			Matrix3x2 from2To;
			var hasLayoutTransitions = Microsoft.UI.Xaml.Media.Animation.Transition.ElementsWithTransitionStoryboards > 0;
			var fromTotal = hasLayoutTransitions ? Microsoft.UI.Xaml.Media.Animation.Transition.GetTotalMatrixWithoutLayoutTransitions(from) : from.Visual.TotalMatrix;
			if (to is null || to == from.XamlRoot?.VisualTree.RootElement)
			{
				from2To = fromTotal.ToMatrix3x2();
			}
			else
			{
				var toTotal = hasLayoutTransitions ? Microsoft.UI.Xaml.Media.Animation.Transition.GetTotalMatrixWithoutLayoutTransitions(to) : to.Visual.TotalMatrix;
				Matrix4x4.Invert(toTotal /* root2To */, out var to2Root);
				from2To = (fromTotal /* root2from */ * to2Root).ToMatrix3x2();
			}

			if (from.Log().IsEnabled(LogLevel.Trace))
			{
				from.Log().Trace($"{nameof(GetTransform)} SKIA FAST PATH (from: {from.GetDebugName()}, to: {to.GetDebugName()}) = {from2To}");
			}

			return from2To;
#else
#if UNO_REFERENCE_API // Depth is defined properly only on WASM and Skia
			// If possible we try to navigate the tree upward so we have a greater chance
			// to find an element in the parent hierarchy of the other element.
			if (to is not null && from.Depth < to.Depth)
			{
				return GetTransform(to, from).Inverse();
			}
#endif

			var matrix = Matrix3x2.Identity;

			var elt = from;
			do
			{
				elt.ApplyRenderTransform(ref matrix);
				elt.ApplyLayoutTransform(ref matrix);
				elt.ApplyElementCustomTransform(ref matrix);
				elt.ApplyFlowDirectionTransform(ref matrix);
			} while (elt.TryGetParentUIElementForTransformToVisual(out elt, ref matrix) && elt != to); // If possible we stop as soon as we reach 'to'

			if (to is not null && elt != to)
			{
				// Unfortunately we didn't find the 'to' in the parent hierarchy,
				// so matrix == fromToRoot and we now have to compute the transform 'toToRoot'.
				var toToRoot = GetTransform(to, null);

				var rootToTo = toToRoot.Inverse();
				matrix *= rootToTo;
			}

			if (from.Log().IsEnabled(LogLevel.Trace))
			{
				from.Log().Trace($"{nameof(GetTransform)}(from: {from.GetDebugName()}, to: {to.GetDebugName()}) = {matrix}");
			}

			return matrix;
#endif
		}
#nullable restore

#if !__SKIA__
		/// <summary>
		/// Applies to the given matrix the transformation needed to convert from parent to local element coordinates space.
		/// </summary>
		/// <param name="matrix">The matrix into which the layout constraints should be written</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void ApplyLayoutTransform(ref Matrix3x2 matrix)
		{
			var layoutSlot = LayoutSlotWithMarginsAndAlignments;
			matrix.M31 += (float)layoutSlot.X;
			matrix.M32 += (float)layoutSlot.Y;
		}

		/// <summary>
		/// Applies to the given matrix the <see cref="RenderTransform"/>.
		/// </summary>
		/// <param name="matrix">The matrix into which the render transform should be written</param>
		/// <param name="ignoreOrigin">Indicates if the <see cref="RenderTransformOrigin"/> should be ignored or not.</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void ApplyRenderTransform(ref Matrix3x2 matrix, bool ignoreOrigin = false)
		{
			if (RenderTransform is { } transform)
			{
				var transformMatrix = transform.MatrixCore;
				if (!ignoreOrigin)
				{
					transformMatrix = transformMatrix.CenterOn(RenderTransformOrigin, LayoutSlotWithMarginsAndAlignments.Size);
				}

				matrix *= transformMatrix;
			}
		}

		/// <summary>
		/// Applies to the given matrix the constrains specific to the current element (like ScrollOffsets).
		/// </summary>
		/// <param name="matrix">The matrix into which the transformations should be written</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void ApplyElementCustomTransform(ref Matrix3x2 matrix)
		{
			if (this is ScrollViewer sv)
			{
				// Scroll offsets are handled at the SCP level using the IsScrollPort
				// TODO: ZoomFactor should also be handled at the SCP level!

				var zoom = sv.ZoomFactor;
				if (zoom != 1)
				{
					matrix *= Matrix3x2.CreateScale(zoom);
				}
			}

			if (IsScrollPort) // Managed SCP or custom scroller
			{
				matrix.M31 -= (float)ScrollOffsets.X;
				matrix.M32 -= (float)ScrollOffsets.Y;
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void ApplyFlowDirectionTransform(ref Matrix3x2 matrix)
		{
#if SUPPORTS_RTL
			if (this is FrameworkElement fe
				&& VisualTreeHelper.GetParent(this) is FrameworkElement parent
				&& fe.FlowDirection != parent.FlowDirection)
			{
				matrix *= Matrix3x2.CreateScale(-1.0f, 1.0f, new Vector2(.5f, 0f));
			}
#endif
		}
#endif

#if !__SKIA__ // This is the default implementation, but it can be customized per platform
		/// <summary>
		/// Note: Offsets are only an approximation that does not take into consideration possible transformations
		///	applied by a 'UIView' between this element and its parent UIElement.
		/// </summary>
		private bool TryGetParentUIElementForTransformToVisual(out UIElement parentElement, ref Matrix3x2 _)
		{
			var parent = VisualTreeHelper.GetParent(this);
			switch (parent)
			{
				case UIElement elt:
					parentElement = elt;
					return true;

				case null:
					parentElement = null;
					return false;

				default:
					Application.Current.RaiseRecoverableUnhandledException(new InvalidOperationException("Found a parent which is NOT a UIElement."));

					parentElement = null;
					return false;
			}
		}
#endif

		protected virtual void OnIsHitTestVisibleChanged(bool oldValue, bool newValue)
		{
			OnIsHitTestVisibleChangedPartial(oldValue, newValue);
		}

		partial void OnIsHitTestVisibleChangedPartial(bool oldValue, bool newValue);

		partial void OnOpacityChanged(DependencyPropertyChangedEventArgs args);

		private protected virtual void OnContextFlyoutChanged(FlyoutBase oldValue, FlyoutBase newValue)
		{
#if HAS_UNO // TODO: Uno specific - WinUI handles this in EnterEffectiveValue/LeaveEffectiveValue
			// because ContextFlyout is marked IsVisualTreeProperty. Remove this block when Uno's DP
			// system implements EnterEffectiveValue/LeaveEffectiveValue for IsVisualTreeProperty properties.
			// Remove this workaround when https://github.com/unoplatform/uno/issues/22949 is implemented.
			if (IsInLiveTree)
			{
				// Mirror WinUI's LeaveEffectiveValue → RemoveParent + Leave for old value,
				// then EnterEffectiveValue → AddParent + Enter for new value.
				if (oldValue is not null && ReferenceEquals(oldValue.GetParent(), this))
				{
					oldValue.SetParent(null);
				}

				// WinUI nulls out the VisualTree pointer for shared FlyoutBase (Bug 19548424).
				oldValue?.Leave(null, new LeaveParams { IsForKeyboardAccelerator = true, VisualTree = null });

				newValue?.SetParent(this);
				newValue?.Enter(null, new EnterParams { IsForKeyboardAccelerator = true, VisualTree = null });
			}
#endif

			if (newValue != null)
			{
				// Enable gesture recognition for context menu (RightTap for mouse/pen, Hold for touch).
				// This ensures the GestureRecognizer is created and configured to detect these gestures,
				// which then raise ContextRequested via ContextMenuProcessor.
				EnableContextMenuGestures();

				// Propagate VisualTree to the flyout (matches WinUI IsVisualTreeProperty behavior
				// where EnterEffectiveValue calls Enter on the new value).
				if (this.GetVisualTree() is { } visualTree)
				{
					newValue.SetVisualTree(visualTree);
				}
			}

			// NOTE: DataContext propagation to ContextFlyout is handled automatically by the
			// mentor mechanism in DependencyObject.Binder.OnDependencyPropertyChanged.
			// ContextFlyoutProperty is marked with ValueDoesNotInheritDataContext, which triggers
			// the mentor path: the flyout gets a weak reference to this UIElement as its mentor,
			// and DataContext is propagated at Inheritance precedence. This matches WinUI's
			// SetParentForInheritanceContextOnly / GetMentor pattern.
		}

		partial void EnableContextMenuGestures();

		/// <summary>
		/// Enables gesture recognition for context menu (RightTap for mouse/pen, Hold for touch).
		/// This ensures the GestureRecognizer is created and configured to detect these gestures,
		/// which then raise ContextRequested via ContextMenuProcessor.
		/// </summary>
		/// <remarks>
		/// This method is useful for text controls like TextBlock that get their default ContextFlyout
		/// via GetDefaultValue (which doesn't trigger OnContextFlyoutChanged).
		/// </remarks>
		private protected void EnsureContextMenuGesturesEnabled() => EnableContextMenuGestures();

		internal bool IsRenderingSuspended { get; set; }

		[ThreadStatic]
		private static bool _isInUpdateLayout; // Currently within the UpdateLayout() method (explicit managed layout request)

#pragma warning disable CS0649 // Field not used on Desktop/Tests
		[ThreadStatic]
		private static bool _isLayoutingVisualTreeRoot; // Currently in Measure or Arrange of the element flagged with IsVisualTreeRoot (layout requested by the system)
#pragma warning restore CS0649

#if !__CROSSRUNTIME__ // We need an internal accessor for the Layouter
		internal static bool IsLayoutingVisualTreeRoot
		{
			get => _isLayoutingVisualTreeRoot;
			set => _isLayoutingVisualTreeRoot = value;
		}
#endif

		internal const int MaxLayoutIterations = 250;

		// CLayoutManager::m_layoutCounter in WinUI, which also starts at 2. Advances once a root layout pass ends.
		internal static short LayoutTick { get; private set; } = 2;

		public void UpdateLayout()
		{
			if (_isInUpdateLayout || _isLayoutingVisualTreeRoot)
			{
				return;
			}

			var root = XamlRoot?.VisualTree.RootElement ?? this.GetContext().MainVisualTree?.RootElement;
			if (root is null)
			{
				return;
			}

			try
			{
				InnerUpdateLayout(root);
				return;
			}
			finally
			{
				_isInUpdateLayout = false;
			}
		}

		/// <remarks>
		/// This method contains or is called by a try/catch containing method and
		/// can be significantly slower than other methods as a result on WebAssembly.
		/// See https://github.com/dotnet/runtime/issues/56309
		/// </remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void InnerUpdateLayout(UIElement root)
		{
			_isInUpdateLayout = true;

			// On UWP, the UpdateLayout method has an overload which accepts the desired size used by the window/app to layout the visual tree,
			// then this overload without parameter is only using the internally cached last desired size.
			// With Uno this method is not used for standard layouting passes, so we cannot properly internally cache the value,
			// and we instead could use the LayoutInformation.GetLayoutSlot(root).
			//
			// The issue is that unlike UWP which will ends by requesting an UpdateLayout with the right window bounds,
			// Uno instead exclusively relies on measure/arrange invalidation.
			// So if we invoke the `UpdateLayout()` **before** the tree has been measured at least once
			// (which is the case when using a MUX.NavigationView in the "MainPage" on iOS as OnApplyTemplate is invoked too early),
			// then the whole tree will be measured at the last known value which is 0x0 and will never be invalidated.
			//
			// To avoid this we are instead using the Window Bounds as anyway they are the same as the root's slot.

			if (root.XamlRoot is null)
			{
				// Element is not in the visual tree.
				return;
			}

			var bounds = root.XamlRoot.Bounds;


#if UNO_HAS_ENHANCED_LIFECYCLE
			var eventManager = root.GetContext().EventManager;
			if (!root.IsMeasureDirtyOrMeasureDirtyPath &&
				!root.IsArrangeDirtyOrArrangeDirtyPath &&
				!eventManager.HasPendingViewportChangedEvents)
			{
				return;
			}
#endif

			var tracingThisCall = false;
			for (var i = MaxLayoutIterations; i > 0; i--)
			{
				if (i <= 10 && Application.Current is { DebugSettings.LayoutCycleTracingLevel: not LayoutCycleTracingLevel.None })
				{
					_traceLayoutCycle = true;
					tracingThisCall = true;
					if (typeof(UIElement).Log().IsEnabled(LogLevel.Warning))
					{
						typeof(UIElement).Log().LogWarning($"[LayoutCycleTracing] Low on countdown ({i}).");
					}
				}

				if (root.IsMeasureDirtyOrMeasureDirtyPath)
				{
					root.Measure(bounds.Size);
				}
				else if (root.IsArrangeDirtyOrArrangeDirtyPath)
				{
					root.Arrange(bounds);
				}
#if UNO_HAS_ENHANCED_LIFECYCLE
				else if (eventManager.HasPendingViewportChangedEvents)
				{
					eventManager.RaiseEffectiveViewportChangedEvents();
				}
				else
				{
					if (eventManager.HasPendingSizeChangedEvents)
					{
						eventManager.RaiseSizeChangedEvents();
					}

					if (root.IsMeasureDirtyOrMeasureDirtyPath ||
						root.IsArrangeDirtyOrArrangeDirtyPath ||
						eventManager.HasPendingViewportChangedEvents)
					{
						continue;
					}

					eventManager.RaiseLayoutUpdated();

					if (!root.IsMeasureDirtyOrMeasureDirtyPath &&
						!root.IsArrangeDirtyOrArrangeDirtyPath &&
						!eventManager.HasPendingViewportChangedEvents)
					{
						if (tracingThisCall)
						{
							// Avoid setting _traceLayoutCycle to false for re-entrant calls in case it happens.
							_traceLayoutCycle = false;
						}

						return;
					}
				}
#else
				else
				{
					if (tracingThisCall)
					{
						// Avoid setting _traceLayoutCycle to false for re-entrant calls in case it happens.
						_traceLayoutCycle = false;
					}

					return;
				}
#endif
			}

			if (tracingThisCall)
			{
				// Avoid setting _traceLayoutCycle to false for re-entrant calls in case it happens.
				_traceLayoutCycle = false;
			}

			throw new LayoutCycleException("Layout cycle detected. For more information, see https://aka.platform.uno/layout-cycle");
		}

		internal void ApplyClip()
		{
#if __SKIA__
			// On Skia specifically, we separate the two types of clipping.
			// First, from Clip DP (handled in this code path)
			// That clipping propagates to Visual.Clip through ApplyNativeClip.
			// Second is clipping calculated from FrameworkElement.GetClipRect during arrange.
			// That clipping propagates to ViewBox during arrange.
			var clip = Clip;
			if (clip is null)
			{
				ApplyNativeClip(Rect.Empty, transform: null);
			}
			else
			{
				ApplyNativeClip(clip.Rect, clip.Transform);
			}

			OnViewportUpdated();

#else
			var rect = GetNativeClippedViewport();

			ApplyNativeClip(rect);
			OnViewportUpdated(rect);
#endif
		}

#if !__SKIA__
		internal Rect GetNativeClippedViewport()
		{
			Rect rect;

			if (Clip == null)
			{
				rect = Rect.Empty;

				if (NeedsClipToSlot)
				{
#if UNO_REFERENCE_API
					rect = new Rect(0, 0, RenderSize.Width, RenderSize.Height);
#else
					rect = ClippedFrame ?? Rect.Empty;
#endif
				}
			}
			else
			{
				rect = Clip.Rect;

				// Apply transform to clipping mask, if any
				if (Clip.Transform != null)
				{
					rect = Clip.Transform.TransformBounds(rect);
				}
			}

			return rect;
		}
#endif

		partial void ApplyNativeClip(Rect rect
#if __SKIA__
			, Transform transform
#endif
			);

		private protected virtual void OnViewportUpdated(
#if !__SKIA__
			Rect viewport
#endif
			) // Not "Changed" as it might be the same as previous
		{
#if !__SKIA__
			// If not clipped, we consider the viewport as infinite.
			Viewport = viewport.IsEmpty ? Rect.Infinite : viewport;
#endif
		}

		internal static object GetDependencyPropertyValueInternal(DependencyObject owner, string dependencyPropertyName)
		{
			var dp = DependencyProperty.GetProperty(owner.GetType(), dependencyPropertyName);
			return dp == null ? null : owner.GetValue(dp);
		}

		/// <summary>
		/// Sets the specified dependency property value using the format "name|value"
		/// </summary>
		/// <param name="dependencyPropertyNameAndValue">The name and value of the property</param>
		/// <returns>The currenty set value at the Local precedence</returns>
		/// <remarks>
		/// The signature of this method was chosen to work around a limitation of Xamarin.UITest with regards to
		/// parameters passing on iOS, where the number of parameters follows a unconventional set of rules. Using
		/// a single parameter with a simple delimitation format fits all platforms with little overhead.
		/// </remarks>
		[UnconditionalSuppressMessage("Trimming", "IL2077", Justification = "Types manipulated here have been marked earlier")]
		[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Types manipulated here have been marked earlier")]
		internal static string SetDependencyPropertyValueInternal(DependencyObject owner, string dependencyPropertyNameAndValue)
		{
			var s = dependencyPropertyNameAndValue;
			var index = s.IndexOf('|');

			if (index != -1)
			{
				var dependencyPropertyName = s.Substring(0, index);
				var value = s.Substring(index + 1);

				if (DependencyProperty.GetProperty(owner.GetType(), dependencyPropertyName) is DependencyProperty dp)
				{
					if (owner.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
					{
						owner.Log().LogDebug($"SetDependencyPropertyValue({dependencyPropertyName}) = {value}");
					}

					owner.SetValue(dp, XamlBindingHelper.ConvertValue(dp.Type, value));

					return owner.GetValue(dp)?.ToString();
				}
				else
				{
					if (owner.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
					{
						owner.Log().LogDebug($"Failed to find property [{dependencyPropertyName}] on [{owner}]");
					}
					return "**** Failed to find property";
				}
			}
			else
			{
				return "**** Invalid property and value format.";
			}
		}

		/// <summary>
		/// This is the <see cref="LayoutSlot"/> **after** margins and alignments has been applied.
		/// It's somehow the region into which an element renders itself in its parent (before any RenderTransform).
		/// This is the 'finalRect' of the last Arrange. However, this doesn't affect clipping (even for children).
		/// </summary>
		/// <remarks>This is expressed in parent's coordinate space.</remarks>
		internal Rect LayoutSlotWithMarginsAndAlignments { get; set; }

		internal bool NeedsClipToSlot { get; set; }

#if !__CROSSRUNTIME__
		/// <summary>
		/// Provides the size reported during the last call to Arrange (i.e. the ActualSize)
		/// </summary>
		public Size RenderSize
		{
			get => Visibility == Visibility.Collapsed ? new Size() : m_size;
			internal set
			{
				global::System.Diagnostics.Debug.Assert(value.Width >= 0, $"Invalid width ({value.Width})");
				global::System.Diagnostics.Debug.Assert(value.Height >= 0, $"Invalid height ({value.Height})");
				var previousSize = m_size;
				m_size = value;
				if (m_size != previousSize)
				{
					if (this is FrameworkElement frameworkElement)
					{
						frameworkElement.RaiseSizeChanged(new SizeChangedEventArgs(this, previousSize, m_size));
					}
				}
			}
		}
#else
		/// <summary>
		/// Provides the size reported during the last call to Arrange (i.e. the ActualSize)
		/// </summary>
		public Size RenderSize
		{
			get => HasLayoutStorage ? m_size : default;
			internal set => m_size = value;
		}
#endif


#if !UNO_REFERENCE_API

		/// <summary>
		/// This is the Frame that should be used as "available Size" for the Arrange phase.
		/// </summary>
		internal Rect? ClippedFrame;

		/// <summary>
		/// Updates the DesiredSize of a UIElement. Typically, objects that implement custom layout for their
		/// layout children call this method from their own MeasureOverride implementations to form a recursive layout update.
		/// </summary>
		/// <param name="availableSize">
		/// The available space that a parent can allocate to a child object. A child object can request a larger
		/// space than what is available; the provided size might be accommodated if scrolling or other resize behavior is
		/// possible in that particular container.
		/// </param>
		/// <returns>The measured size.</returns>
		/// <remarks>
		/// Under Uno.UI, this method should not be called during the normal layouting phase. Instead, use the
		/// <see cref="MeasureElement(View, Size)"/> methods, which handles native view properly.
		/// </remarks>
		public void Measure(Size availableSize)
		{
			EnsureLayoutStorage();

			if (this is not FrameworkElement fwe)
			{
				return;
			}

			if (double.IsNaN(availableSize.Width) || double.IsNaN(availableSize.Height))
			{
				throw new InvalidOperationException($"Cannot measure [{GetType()}] with NaN");
			}

			((ILayouterElement)fwe).Layouter.Measure(availableSize);
		}


		/// <summary>
		/// Positions child objects and determines a size for a UIElement. Parent objects that implement custom layout
		/// for their child elements should call this method from their layout override implementations to form a recursive layout update.
		/// </summary>
		/// <param name="finalRect">The final size that the parent computes for the child in layout, provided as a <see cref="Windows.Foundation.Rect"/> value.</param>
		public void Arrange(Rect finalRect)
		{
			EnsureLayoutStorage();

			if (this is not FrameworkElement fwe)
			{
				return;
			}

			var layouter = ((ILayouterElement)fwe).Layouter;
			layouter.Arrange(finalRect.DeflateBy(fwe.Margin));
			layouter.ArrangeChild(fwe, finalRect);
		}

		public void InvalidateMeasure()
		{
			OnInvalidateMeasure();
		}

		protected internal virtual void OnInvalidateMeasure()
		{
		}

		[global::Uno.NotImplemented]
		public void InvalidateArrange()
		{
			InvalidateMeasure();
		}
#endif

		/// <summary>
		/// This method has to be invoked for elements that are going to be recycled WITHOUT necessarily being unloaded / loaded.
		/// For instance, this is not expected to be invoked for elements recycled by the template pool as they are always unloaded.
		/// The main use case is for ListView and is expected to be invoked by ListView.CleanUpContainer.
		/// </summary>
		/// <remarks>This will walk the tree down to invoke this on all children!</remarks>
		internal static void PrepareForRecycle(object view)
		{
			if (view is UIElement elt)
			{
				elt.PrepareForRecycle();
			}
			else
			{
				foreach (var child in VisualTreeHelper.GetManagedVisualChildren(view))
				{
					child.PrepareForRecycle();
				}
			}
		}

		/// <summary>
		/// This method has to be invoked on elements that are going to be recycled WITHOUT necessarily being unloaded / loaded.
		/// For instance, this is not expected to be invoked for elements recycled by the template pool as they are always unloaded.
		/// The main use case is for ListView and is expected to be invoked by ListView.CleanUpContainer.
		/// </summary>
		/// <remarks>This will walk the tree down to invoke this on all children!</remarks>
		internal virtual void PrepareForRecycle()
		{
			ClearPointerStateOnRecycle();

			foreach (var child in VisualTreeHelper.GetManagedVisualChildren(this))
			{
				child.PrepareForRecycle();
			}
		}

		private partial void ClearPointerStateOnRecycle();

		internal virtual bool IsViewHit() => true;

		internal virtual bool IsEnabledOverride() => true;

		internal bool GetUseLayoutRounding()
		{
#if __SKIA__
			return UseLayoutRounding;
#else
			return false;
#endif
		}

		internal double LayoutRound(double value)
		{
#if __SKIA__
			double scaleFactor = GetScaleFactorForLayoutRounding();

			return LayoutRound(value, scaleFactor);
#else
			return value;
#endif
		}

		internal Rect LayoutRound(Rect value)
		{
#if __SKIA__
			double scaleFactor = GetScaleFactorForLayoutRounding();

			return new Rect(
				x: LayoutRound(value.X, scaleFactor),
				y: LayoutRound(value.Y, scaleFactor),
				width: LayoutRound(value.Width, scaleFactor),
				height: LayoutRound(value.Height, scaleFactor)
			);
#else
			return value;
#endif
		}

		internal Thickness LayoutRound(Thickness value)
		{
#if __SKIA__
			double scaleFactor = GetScaleFactorForLayoutRounding();

			return new Thickness(
				top: LayoutRound(value.Top, scaleFactor),
				bottom: LayoutRound(value.Bottom, scaleFactor),
				left: LayoutRound(value.Left, scaleFactor),
				right: LayoutRound(value.Right, scaleFactor)
			);
#else
			return value;
#endif
		}

		internal Vector2 LayoutRound(Vector2 value)
		{
#if __SKIA__
			double scaleFactor = GetScaleFactorForLayoutRounding();

			return new Vector2(
				x: (float)LayoutRound(value.X, scaleFactor),
				y: (float)LayoutRound(value.Y, scaleFactor)
			);
#else
			return value;
#endif
		}

		internal Size LayoutRound(Size value)
		{
#if __SKIA__
			double scaleFactor = GetScaleFactorForLayoutRounding();

			return new Size(
				width: LayoutRound(value.Width, scaleFactor),
				height: LayoutRound(value.Height, scaleFactor)
			);
#else
			return value;
#endif
		}

#if __SKIA__
		private static double LayoutRound(double value, double scaleFactor)
		{
			double returnValue = value;

			// Plateau scale is applied as a scale transform on the root element. All values computed by layout
			// will be multiplied by this scale. Layout assumes a plateau of 1, and values rounded to
			// integers at layout plateau of 1 will not be integer values when scaled by plateau transform, causing
			// sub-pixel rendering at plateau != 1. To correctly put element edges at device pixel boundaries, layout rounding
			// needs to take plateau into account and produce values that will be rounded after plateau scaling is applied,
			// i.e. multiples of 1/Plateau.
			if (scaleFactor != 1.0)
			{
				returnValue = XcpRound(returnValue * scaleFactor) / scaleFactor;
			}
			else
			{
				// Avoid unnecessary multiply/divide at scale factor 1.
				returnValue = XcpRound(returnValue);
			}

			return returnValue;
		}

		// MUX Reference inlined.cpp: XcpFloor(x + 0.5). Math.Round would round midpoints to even, placing e.g. a
		// slot centred at 28.5 one pixel off from WinUI.
		private static double XcpRound(double x) => Math.Floor(x + 0.5);
#endif

		// GetScaleFactorForLayoutRounding() returns the plateau scale in most cases. For ScrollContentPresenter children though,
		// the plateau scale gets combined with the owning ScrollViewer's ZoomFactor if headers are present.
		// Layout rounds several values per measure and arrange, and finding the scale walks to the element's root, so
		// it is kept until a scale changes or an element moves between trees (see RootScale.ScaleEpoch).
		private float _layoutRoundingScale;
		private int _layoutRoundingScaleEpoch = -1;

		internal double GetScaleFactorForLayoutRounding()
		{
			var epoch = RootScale.ScaleEpoch;
			if (_layoutRoundingScaleEpoch == epoch)
			{
				return _layoutRoundingScale;
			}

			// An element in no tree yet rounds at 1 and remembers nothing, so it looks again once it is in one.
			if (RootScale.TryGetRasterizationScaleForElement(this, out var scale))
			{
				_layoutRoundingScale = scale;
				_layoutRoundingScaleEpoch = epoch;
				return scale;
			}

			return 1.0f;
		}

		[GeneratedDependencyProperty(DefaultValue = default(XYFocusKeyboardNavigationMode))]
		public partial XYFocusKeyboardNavigationMode XYFocusKeyboardNavigation { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(XYFocusNavigationStrategy))]
		public partial XYFocusNavigationStrategy XYFocusDownNavigationStrategy { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(XYFocusNavigationStrategy))]
		public partial XYFocusNavigationStrategy XYFocusLeftNavigationStrategy { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(XYFocusNavigationStrategy))]
		public partial XYFocusNavigationStrategy XYFocusRightNavigationStrategy { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(XYFocusNavigationStrategy))]
		public partial XYFocusNavigationStrategy XYFocusUpNavigationStrategy { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(KeyboardNavigationMode))]
		public partial KeyboardNavigationMode TabFocusNavigation { get; set; }

		// This depends on the implementation of ICorePointerInputSource.PointerCursor.
		/// <summary>
		/// Gets or sets the cursor that displays when the pointer is over this element. Defaults to null, indicating no change to the cursor.
		/// </summary>
		protected InputCursor ProtectedCursor
		{
			get => _protectedCursor;
			set
			{
				_protectedCursor = value;
				// On WinUI, a disposed InputCursor causes the cursor to be hidden. The ProtectedCursor isn't cleared.
				// The the InputCursor is disposed while the cursor is currently inside the UIElement, the cursor is only
				// hidden when the cursor moves. Our implementation matches this.
				if (value is { IsDisposed: true })
				{
					CalculatedFinalCursor = null;
				}
				else if (value is InputSystemCursor c)
				{
					CalculatedFinalCursor = c.CursorShape;
				}
				else if (value is null)
				{
					this.ClearValue(CalculatedFinalCursorProperty, DependencyPropertyValuePrecedences.Local);
				}
				else
				{
					if (this.Log().IsEnabled(LogLevel.Error))
					{
						this.Log().Error($"Setting UIElement.ProtectedCursor to value of type {value.GetType().FullName} is not supported. Only Values of type {nameof(InputSystemCursor)} are currently supported.");
					}
				}

				if (value is { } cursor)
				{
					(_disposedEventDisposable ??= new()).Disposable = cursor.RegisterDisposedEvent((_, _) =>
					{
						CalculatedFinalCursor = null;
						_disposedEventDisposable.Disposable?.Dispose();
					});
				}
			}
		}

		internal void SetProtectedCursor(Microsoft.UI.Input.InputCursor cursor)
		{
			ProtectedCursor = cursor;
		}

		/// <summary>
		/// This event is not yet implemented in Uno Platform.
		/// </summary>
		/// <remarks>
		/// The code was moved here to override the LogLevel.
		/// </remarks>
		[global::Uno.NotImplemented("__SKIA__")]
		public event global::Windows.Foundation.TypedEventHandler<global::Microsoft.UI.Xaml.UIElement, global::Microsoft.UI.Xaml.Input.AccessKeyInvokedEventArgs> AccessKeyInvoked
		{
			[global::Uno.NotImplemented("__SKIA__")]
			add
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Microsoft.UI.Xaml.UIElement", "event TypedEventHandler<UIElement, AccessKeyInvokedEventArgs> UIElement.AccessKeyInvoked", LogLevel.Debug);
			}
			[global::Uno.NotImplemented("__SKIA__")]
			remove
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Microsoft.UI.Xaml.UIElement", "event TypedEventHandler<UIElement, AccessKeyInvokedEventArgs> UIElement.AccessKeyInvoked", LogLevel.Debug);
			}
		}

		private protected ContainerVisual _visual;
		private Rect _lastFinalRect;
		private Rect? _lastClippedFrame;
		private Vector3 _lastTranslation;

		public UIElement()
		{
			_isFrameworkElement = this is FrameworkElement;

			Initialize();
			InitializePointers();

			UpdateHitTest();
		}

		[GeneratedDependencyProperty(DefaultValue = true, ChangedCallbackName = nameof(OnUseLayoutRoundingChanged))]
		public partial bool UseLayoutRounding { get; set; }

		private void OnUseLayoutRoundingChanged(DependencyPropertyChangedEventArgs args) => (this as IBorderInfoProvider)?.UpdateBorderThickness();

		partial void OnOpacityChanged(DependencyPropertyChangedEventArgs args)
		{
			UpdateOpacity();
			ContentPresenter.UpdateNativeHostContentPresentersOpacities();
		}

		partial void OnIsHitTestVisibleChangedPartial(bool oldValue, bool newValue)
		{
			UpdateHitTest();
		}

		private void UpdateOpacity()
		{
			Visual.Opacity = Visibility == Visibility.Visible ? (float)GetOpacityCombined() : 0;
		}

		internal ContainerVisual Visual
		{
			get
			{

				if (_visual is null)
				{
					_visual = CreateElementVisual();
					Debug.Assert(this is not IBorderInfoProvider || _visual is BorderVisual,
						"Border info providers are expected to override CreateElementVisual and return BorderVisual, and types returning BorderVisual should be IBorderInfoProviders");
#if ENABLE_CONTAINER_VISUAL_TRACKING
					_visual.Comment = $"{this.GetDebugDepth():D2}-{this.GetDebugName()}";
#endif
					_visual.Owner = new WeakReference(this);

					// Suppress painting until the first arrange gives this element a layout slot; see
					// Visual.IsArrangePending. Set directly rather than through Visibility/IsVisible, which
					// would raise property-changed and accessibility callbacks while the element is still
					// being constructed. Only FrameworkElements reach ArrangeVisual (UIElement.Arrange
					// returns early otherwise), so anything else must never be suppressed.
					_visual.IsArrangePending = _isFrameworkElement && !IsFirstArrangeDone;
				}

				return _visual;
			}
		}

		private protected virtual ContainerVisual CreateElementVisual()
			=> ElementVisualCompositor.CreateContainerVisual();

		internal void SetElementVisualCompositor(Compositor compositor)
		{
			if (_visual is not null)
			{
				throw new InvalidOperationException("The element visual has already been created.");
			}

			_elementVisualCompositor = compositor;
		}

		internal static Action<UIElement, UIElement, int?> ExternalOnChildAdded { get; set; }
		internal static Action<UIElement, UIElement> ExternalOnChildRemoved { get; set; }

		/// <param name="relativeLocation">The point being tested, in element coordinates (i.e. top-left of element is (0,0) if not RTL)</param>
		/// <remarks>This does NOT take the clipping into account.</remarks>
		internal virtual bool HitTest(Point relativeLocation) => Visual.HitTest(relativeLocation);

		internal void AddChild(UIElement child, int? index = null)
		{
			if (child == null)
			{
				return;
			}

			var currentParent = child.GetParent() as UIElement;

			// Already ours, or set as ours by a caller (UIElementCollection.Insert) while still listed by another parent.
			if (currentParent == this && child.Visual.Parent is not null)
			{
				(_parentsWithDuplicateChildren ??= new()).AddOrUpdate(this, _duplicateChildrenMarker);
			}

			// Remove child from current parent, if any
			if (currentParent != this && currentParent != null)
			{
				// ---IMPORTANT---
				// This behavior is different than UWP:
				// On UWP the behavior would be to throw an "Element already has a logical parent" exception.

				// It is done here to align Wasm with Android and iOS where the control is
				// simply "moved" when attached to another parent.

				// This could lead to "child kidnapping", like the one happening in ComboBox & ComboBoxItem

				this.Log().Info($"{this}.AddChild({child}): Removing child {child} from its current parent {currentParent}.");
				currentParent.RemoveChild(child);
			}

			child.SetParent(this);

			if (index is { } actualIndex && actualIndex != _children.Count)
			{
				var currentVisual = _children[actualIndex];
				_children.Insert(actualIndex, child);
				TrackStubChild(child, 1);
				Visual.Children.InsertBelow(child.Visual, currentVisual.Visual);
			}
			else
			{
				_children.Add(child);
				TrackStubChild(child, 1);
				Visual.Children.InsertAtTop(child.Visual);
			}

			var enterParams = new EnterParams(IsActiveInVisualTree);
			ChildEnter(child, enterParams);

			OnChildAdded(child);
			UIElementAccessibilityHelper.ExternalOnChildAdded?.Invoke(this, child, index);

			// Reset to original (invalidated) state
			child.ResetLayoutFlags();

			// ResetLayoutFlags clears FirstArrangeDone, so the child has no layout slot under this parent
			// until it is arranged again — re-suppress it, otherwise it would keep painting at its stale
			// slot (or at the new parent's origin) in the meantime.
			if (child._isFrameworkElement)
			{
				child.Visual.IsArrangePending = true;
			}

			if (IsMeasureDirtyPathDisabled)
			{
				FrameworkElementHelper.SetUseMeasurePathDisabled(child); // will invalidate too
			}
			else
			{
				child.InvalidateMeasure();
			}

			if (IsArrangeDirtyPathDisabled)
			{
				FrameworkElementHelper.SetUseArrangePathDisabled(child); // will invalidate too
			}
			else
			{
				child.InvalidateArrange();
			}

			// Force a new measure of this element (the parent of the new child)
			InvalidateMeasure();
			InvalidateArrange();

		}

		internal void MoveChildTo(int oldIndex, int newIndex)
		{
			var view = _children[oldIndex];

			_children.RemoveAt(oldIndex);
			if (newIndex == _children.Count)
			{
				_children.Add(view);
			}
			else
			{
				_children.Insert(newIndex, view);
			}

			// Drawing follows the visual list, so it has to follow the move too: below the next child this visual lists,
			// or at the top. A child listed twice, or whose visual another parent took, is skipped.
			var visual = view.Visual;
			if (visual.Parent == Visual)
			{
				Visual next = null;
				for (var i = newIndex + 1; i < _children.Count; i++)
				{
					var candidate = _children[i].Visual;
					if (candidate != visual && candidate.Parent == Visual)
					{
						next = candidate;
						break;
					}
				}

				Visual.Children.Move(visual, next);
			}

			InvalidateMeasure();
		}

		internal bool RemoveChild(UIElement child)
		{
			var index = IndexOfChild(child);
			if (index < 0)
			{
				return false;
			}

			RemoveChildAtCore(index);
			return true;
		}

		/// <summary>
		/// Removes <paramref name="child"/>, expected at <paramref name="index"/>: without searching for it when it is there.
		/// </summary>
		internal void RemoveChildAt(int index, UIElement child)
		{
			// Otherwise, as when the child may also be listed before this index, the entry a removal by reference finds.
			if (!MayHaveDuplicateChildren && (uint)index < (uint)_children.Count && ReferenceEquals(_children[index], child))
			{
				RemoveChildAtCore(index);
			}
			else
			{
				RemoveChild(child);
			}
		}

		// Children are mostly removed at either end (a list recycling its containers, a stack of popups, a content swap).
		private int IndexOfChild(UIElement child)
		{
			var children = _children;
			var last = children.Count - 1;
			if (last >= 0 && !MayHaveDuplicateChildren)
			{
				if (ReferenceEquals(children[0], child))
				{
					return 0;
				}

				if (ReferenceEquals(children[last], child))
				{
					return last;
				}
			}

			return children.IndexOf(child);
		}

		private void RemoveChildAtCore(int index)
		{
			var child = _children[index];
			_children.RemoveAt(index);
			TrackStubChild(child, -1);
			UIElementAccessibilityHelper.ExternalOnChildRemoved?.Invoke(this, child);
			InnerRemoveChild(child, index);

			// Force a new measure of this element
			InvalidateMeasure();
		}

		// An unloading child leaves the collection and layout, but keeps its parent and visual until its transition completes.
		internal void RemoveChildKeepingVisual(UIElement child)
		{
			if (_children.Remove(child))
			{
				TrackStubChild(child, -1);
				InvalidateMeasure();
			}
		}

		internal void RemoveKeptVisualChild(UIElement child)
		{
			UIElementAccessibilityHelper.ExternalOnChildRemoved?.Invoke(this, child);
			InnerRemoveChild(child);
		}

		internal UIElement ReplaceChild(int index, UIElement child)
		{
			var previous = _children[index];

			if (!ReferenceEquals(child, previous))
			{
				RemoveChildAt(index, previous);
				AddChild(child, index);
			}

			return previous;
		}

		internal void ClearChildren()
		{
			if (_children.Count == 0)
			{
				return;
			}

			foreach (var child in _children.ToArray())
			{
				UIElementAccessibilityHelper.ExternalOnChildRemoved?.Invoke(this, child);
				InnerRemoveChild(child);
			}

			_children.Clear();
			_elementStubChildrenCount = 0;
			_parentsWithDuplicateChildren?.Remove(this);
			InvalidateMeasure();
		}

		private void TrackStubChild(UIElement child, int delta)
		{
			if (child is ElementStub)
			{
				_elementStubChildrenCount += delta;
			}
		}

		/// <param name="index">The index the child had among the children, or -1 if unknown.</param>
		private void InnerRemoveChild(UIElement child, int index = -1)
		{
			child.SetParent(null);
			if (Visual is { } visual)
			{
				// A child's visual sits at its index among the children, unless other visuals were inserted below them
				// (counted by the difference of the counts) or between them: the search covers that.
				var visuals = visual.Children;
				if (index < 0
					|| MayHaveDuplicateChildren
					|| !(visuals.RemoveIfAt(child.Visual, index)
						|| visuals.RemoveIfAt(child.Visual, index + visuals.Count - _children.Count - 1)))
				{
					visuals.Remove(child.Visual);
				}
			}
			OnChildRemoved(child);
		}

		internal UIElement FindFirstChild() => _children.FirstOrDefault();

		internal MaterializableList<UIElement> GetChildren() => _children;

		public IntPtr Handle { get; }

		partial void OnVisibilityChangedPartial(Visibility oldValue, Visibility newValue)
		{
			UpdateHitTest();
			UpdateOpacity();

			if (newValue == Visibility.Collapsed)
			{
				m_desiredSize = new Size(0, 0);
				m_size = new Size(0, 0);
			}

			if (this.GetParent() is UIElement parent)
			{
				// Need to invalidate the parent when the visibility changes to ensure its
				// algorithm is doing its layout properly.
				parent.InvalidateMeasure();
			}

			// Notify UIA clients that IsOffscreen (and potentially other properties) may have changed.
			CachedAutomationPeer?.RaiseAutomaticPropertyChanges(firePropertyChangedEvents: true);

			// Faithful to WinUI: a Visibility toggle on a live element enters/leaves the
			// composition (PC) scene, and WinUI registers a StructureChanged event for it
			// (Added when becoming visible, Removed when collapsing — see
			// CUIElement::EnterPCSceneRecursive / LeavePCSceneRecursive in uielement.cpp).
			// Collapsed elements are pruned from the automation tree (GetAPChildren filters
			// to Visible children, mirrored here by FrameworkElementAutomationPeer.ChildIsAcceptable).
			// The Skia bridge keeps a provider-level children cache that a visibility toggle
			// would otherwise leave stale, so route the toggle through the same child
			// added/removed path real tree mutations use. Without this, content revealed by a
			// horizontal scroll/resize (e.g. WCT DataGrid columns scrolled into view, which
			// flip cells from Collapsed to Visible rather than re-adding them) renders visually
			// but never materializes in the UIA tree.
			if (IsActiveInVisualTree && this.GetParent() is UIElement visibilityParent)
			{
				if (newValue == Visibility.Visible)
				{
					Uno.Helpers.UIElementAccessibilityHelper.ExternalOnChildAdded?.Invoke(visibilityParent, this, null);
				}
				else
				{
					Uno.Helpers.UIElementAccessibilityHelper.ExternalOnChildRemoved?.Invoke(visibilityParent, this);
				}
			}
		}

		partial void OnRenderTransformSet()
		{
		}

		internal void ArrangeVisual(Rect finalRect, Rect? clippedFrame = default)
		{
			LayoutSlotWithMarginsAndAlignments = finalRect;

			// This element now has a layout slot, so it may paint. Cleared before the no-change check
			// below, which would otherwise leave a first arrange that happens to match the default rect
			// permanently suppressed. A non-finite offset (e.g. Canvas.Left = NaN) is accepted as in WinUI,
			// but nothing can be painted there.
			var hasFiniteOffset = double.IsFinite(finalRect.X) && double.IsFinite(finalRect.Y);
			Visual.IsArrangePending = !hasFiniteOffset;

			if (!hasFiniteOffset && this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"{this}: ArrangeVisual({finalRect}) -- non-finite offset, element will not be rendered");
			}

			var oldFinalRect = _lastFinalRect;
			var oldClippedFrame = _lastClippedFrame;
			var oldTranslation = _lastTranslation;
			_lastFinalRect = finalRect;
			_lastClippedFrame = clippedFrame;
			_lastTranslation = _translation;

			var oldRect = oldFinalRect;
			var newRect = finalRect;

			var oldClip = oldClippedFrame;
			var newClip = clippedFrame;

			if (oldRect != newRect ||
				oldClip != newClip ||
				oldTranslation != _translation ||
				(_renderTransform?.FlowDirectionTransform ?? Matrix3x2.Identity) != GetFlowDirectionTransform())
			{
				if (
					newRect.Width < 0
					|| newRect.Height < 0
					|| double.IsNaN(newRect.Width)
					|| double.IsNaN(newRect.Height)
				)
				{
					throw new InvalidOperationException($"{this}: Invalid frame size {newRect}. No dimension should be NaN or negative value.");
				}

				OnArrangeVisual(newRect, clippedFrame);
			}
			else
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"{this}: ArrangeVisual({_lastFinalRect}) -- SKIPPED (no change)");
				}
			}
		}

		internal virtual void OnArrangeVisual(Rect rect, Rect? clip)
		{
			// Note: rect has already been rounded, if needed, during arrange.
			var visual = Visual;
			visual.ArrangeOffset = new Vector3((float)rect.X, (float)rect.Y, 0) + _translation;
			visual.Size = new Vector2((float)rect.Width, (float)rect.Height);

			var hasProjection = _projection is not null;
			if (_renderTransform is null && (!GetFlowDirectionTransform().IsIdentity || hasProjection || _transitionTarget is not null))
			{
				_renderTransform = new NativeRenderTransformAdapter(this, RenderTransform, RenderTransformOrigin);
			}

			if (_renderTransform is not null)
			{
				// Update with the new layout size - this is important for Projection calculations
				var newSize = new Size(rect.Width, rect.Height);
				if (_renderTransform.CurrentSize != newSize)
				{
					_renderTransform.UpdateSize(newSize);
				}
				else
				{
					_renderTransform.UpdateFlowDirectionTransform();
				}
			}

			if (_transitionTarget is { HasClipAnimation: true })
			{
				// The clip transform origin is relative to the element size.
				UpdateTransitionClip();
			}

			// The clipping applied by our parent due to layout constraints are pushed to the visual through the LayoutClip property
			// This allows special handling of this clipping by the compositor (cf. ContainerVisual.Render).
			if (clip is null)
			{
				visual.LayoutClip = null;
			}
			else
			{
				visual.LayoutClip = (clip.Value, ShouldApplyLayoutClipAsAncestorClip());
			}
		}

		partial void ApplyNativeClip(Rect rect, Transform transform)
		{
			if (rect.IsEmpty)
			{
				Visual.Clip = null;
			}
			else
			{
				var roundedRectClip = rect;
				if (GetUseLayoutRounding())
				{
					roundedRectClip = LayoutRound(roundedRectClip);
				}

				var compositionClip = Visual.Compositor.CreateRectangleClip(
					top: (float)roundedRectClip.Top,
					left: (float)roundedRectClip.Left,
					bottom: (float)roundedRectClip.Bottom,
					right: (float)roundedRectClip.Right
				);

				if (transform is { } clipTransform)
				{
					compositionClip.TransformMatrix = clipTransform.MatrixCore;
				}

				Visual.Clip = compositionClip;
			}
		}

		partial void ShowVisual()
			=> Visual.IsVisible = true;

		partial void HideVisual()
			=> Visual.IsVisible = false;

		public void StartAnimation(ICompositionAnimationBase animation)
		{
			if (animation is CompositionAnimation compositionAnimation)
			{
				if (compositionAnimation.Target.Equals("Translation", StringComparison.OrdinalIgnoreCase) ||
					compositionAnimation.Target.StartsWith("Translation.", StringComparison.OrdinalIgnoreCase))
				{
					ElementCompositionPreview.SetIsTranslationEnabled(this, true);
				}

				Visual.StartAnimation(compositionAnimation.Target, compositionAnimation);
			}
			else
			{
				throw new NotSupportedException("The method 'UIElement.StartAnimation' currently only supports 'CompositionAnimation'.");
			}
		}

		public void StopAnimation(ICompositionAnimationBase animation)
		{
			if (animation is CompositionAnimation compositionAnimation)
			{
				Visual.StopAnimation(compositionAnimation.Target);
			}
			else
			{
				throw new NotSupportedException("The method 'UIElement.StopAnimation' currently only supports 'CompositionAnimation'.");
			}
		}

		Visual IVisualElement2.GetVisualInternal() => ElementCompositionPreview.GetElementVisual(this);
	}
}
