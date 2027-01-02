using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;

using Uno;
using Uno.Disposables;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.Helpers.Boxes;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Input;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Uno.UI.DataBinding;
using Uno.UI.Xaml.Core;
using WinUICoreServices = Uno.UI.Xaml.Core.CoreServices;
using System.Runtime.CompilerServices;
using Microsoft.UI.Dispatching;
using Windows.System;
using View = Microsoft.UI.Xaml.UIElement;

namespace Microsoft.UI.Xaml.Controls.Primitives
{
	public partial class FlyoutBase : DependencyObject
	{
		public event EventHandler<object> Opened;
		public event EventHandler<object> Closed;
		public event EventHandler<object> Opening;
		public event TypedEventHandler<FlyoutBase, FlyoutBaseClosingEventArgs> Closing;

		private static readonly List<FlyoutBase> _openFlyouts = new List<FlyoutBase>();

		internal bool m_isPositionedAtPoint;

		private bool _isClosedPending;

		protected internal Popup _popup;
		private bool _isLightDismissEnabled = true;
		private readonly SerialDisposable _sizeChangedDisposable = new SerialDisposable();

		// MUX Reference: FlyoutBase_partial.h:359 — m_isFlyoutPresenterRequestedThemeOverridden.
		// Element-level theme forwarding is a Skia/WASM-only feature (native flyouts follow the
		// application/OS theme), so this flag is gated alongside ForwardThemeToPresenter.
		private bool m_isFlyoutPresenterRequestedThemeOverridden;

		private bool m_hasPlacementOverride;
		private FlyoutPlacementMode m_placementOverride;

		private bool m_isTargetPositionSet;
		private Point m_targetPoint;

		// TODO Uno: the presenter is sized after its PopupPanel placed it, then placed again. This goes away once FlyoutBase
		// places the presenter itself, as in WinUI (see PopupPanel.Placement.cs).
		private bool m_isPresenterWidthResized;
		private bool m_isPresenterHeightResized;
		private Size m_presenterSizeBeforeResize;
		private Size? m_lastPresenterRectSize;
		private bool m_allowPresenterResizing = true;

		internal bool IsTargetPositionSet => m_isTargetPositionSet;

		private protected bool m_isPositionedForDateTimePicker;

		private bool m_openingCanceled;

		private bool m_shouldTakeFocus = true;
		private bool m_shouldOverlayPassThroughAllInput;
		private bool m_shouldHideIfPointerMovesAway;
		private bool m_ownsOverlayInputPassThroughElement;
		private (uint PointerId, ulong Timestamp)? m_passedThroughDismissingPress;

		// MUX Reference: FlyoutBase_partial.h m_wrRootVisual, the placement target's public root visual while open.
		private WeakReference<UIElement> m_wrRootVisual;

		// Uno-specific: stands in for WinUI's m_rootVisualPointerMovedToken.
		private Input.PointerEventHandler m_rootVisualPointerMovedHandler;
		private bool m_isRootVisualPointerMovedHandlerAttached;

		// Uno-specific: until the presenter is laid out for this opening it keeps the previous opening's bounds (or none
		// the first time), so the move-away check would measure against the wrong place.
		private bool m_isPresenterLaidOutForOpening;

		private InputDeviceType m_inputDeviceTypeUsedToOpen;

		/// <summary>
		/// Whether touch was the input device that opened this flyout. Set before <see cref="Opening"/> fires.
		/// </summary>
		private protected bool WasOpenedByTouch => m_inputDeviceTypeUsedToOpen == InputDeviceType.Touch;

		internal FlyoutPlacementMode EffectivePlacement => m_hasPlacementOverride ? m_placementOverride : Placement;

		/// <summary>
		/// Gets the effective placement for the given flow direction: the side the flyout opens on is reversed for right-to-left,
		/// while edge alignments (the AlignedLeft/AlignedRight suffixes) stay physical, matching WinUI's GetEffectivePlacementMode
		/// which only mirrors the major placement.
		/// </summary>
		internal FlyoutPlacementMode GetEffectivePlacement(FlowDirection flowDirection)
			=> flowDirection is FlowDirection.RightToLeft ? MirrorPlacement(EffectivePlacement) : EffectivePlacement;

		private static FlyoutPlacementMode MirrorPlacement(FlyoutPlacementMode placement) => placement switch
		{
			FlyoutPlacementMode.Left => FlyoutPlacementMode.Right,
			FlyoutPlacementMode.Right => FlyoutPlacementMode.Left,
			FlyoutPlacementMode.LeftEdgeAlignedTop => FlyoutPlacementMode.RightEdgeAlignedTop,
			FlyoutPlacementMode.LeftEdgeAlignedBottom => FlyoutPlacementMode.RightEdgeAlignedBottom,
			FlyoutPlacementMode.RightEdgeAlignedTop => FlyoutPlacementMode.LeftEdgeAlignedTop,
			FlyoutPlacementMode.RightEdgeAlignedBottom => FlyoutPlacementMode.LeftEdgeAlignedBottom,
			_ => placement,
		};

		protected FlyoutBase()
		{
		}

		/// <summary>
		/// Propagates Enter to the flyout's content for keyboard accelerator registration.
		/// Subclasses (Flyout, MenuFlyout) override to propagate to their specific content.
		/// </summary>
		internal new virtual void Enter(DependencyObject pNamescopeOwner, EnterParams @params)
		{
		}

		/// <summary>
		/// Propagates Leave to the flyout's content for keyboard accelerator unregistration.
		/// Subclasses (Flyout, MenuFlyout) override to propagate to their specific content.
		/// </summary>
		internal new virtual void Leave(DependencyObject pNamescopeOwner, LeaveParams @params)
		{
		}

		internal static IReadOnlyList<FlyoutBase> OpenFlyouts => _openFlyouts.AsReadOnly();

		internal void EnsurePopupAndPresenter() => EnsurePopupCreated(); // TODO Uno: Approximation of WinUI EnsurePopupAndPresenter

		private void EnsurePopupCreated()
		{
			if (_popup == null)
			{
				ResourceResolver.ApplyResource(this, LightDismissOverlayBackgroundProperty, "FlyoutLightDismissOverlayBackground", isThemeResourceExtension: true, isHotReloadSupported: true);

				var child = CreatePresenter();

				if (child is FlyoutPresenter flyoutPresenter)
				{
					flyoutPresenter.SetOwnerFlyout(this);
				}

				_popup = new Popup()
				{
					Child = child,
					IsLightDismissEnabled = _isLightDismissEnabled,
					AssociatedFlyout = this,
				};

				_popup.Opened += OnPopupOpened;
				_popup.Closed += OnPopupClosed;
				_popup.LostFocus += OnPopupLostFocus;
				child.Loaded += OnPresenterLoaded;

				_popup.BindToEquivalentProperty(this, nameof(LightDismissOverlayMode));

				InitializePopupPanel();

				// The popup deliberately carries no DataContext (WinUI parity): a flyout has none, and forwarding the
				// owner's DataContext onto the kept-alive popup leaks it. The placement target's DataContext is set on
				// the presenter at show-time (ForwardTargetPropertiesToPresenter) and cleared on close instead.
				SynchronizePropertyToPopup(Popup.AllowFocusOnInteractionProperty, Boxer.Box(AllowFocusOnInteraction));
				SynchronizePropertyToPopup(Popup.AllowFocusWhenDisabledProperty, Boxer.Box(AllowFocusWhenDisabled));
			}
		}

		private void OnPresenterLoaded(object sender, RoutedEventArgs args)
		{
			var allowFocusOnInteraction = AllowFocusOnInteraction;
			DependencyObject target = this;

			if (allowFocusOnInteraction && Target is { } t)
			{
				allowFocusOnInteraction = t.AllowFocusOnInteraction;
				target = t;
			}

			var contentRoot = VisualTree.GetContentRootForElement(target);

			var focusState = contentRoot.FocusManager.GetRealFocusStateForFocusedElement();

			if (m_shouldTakeFocus && focusState != FocusState.Unfocused)
			{
				var presenter = GetPresenter();
				if (presenter.AllowFocusOnInteraction && _popup?.AssociatedFlyout.AllowFocusOnInteraction is true)
				{
					var childFocused = presenter.Focus(focusState);

					if (!childFocused)
					{
						_popup.Focus(focusState);
					}
				}
			}

			OnOpened();
		}

		protected virtual void InitializePopupPanel()
		{
			InitializePopupPanelPartial();
		}

		private protected bool IsLightDismissOverlayEnabled
		{
			get => _isLightDismissEnabled;
			set
			{
				_isLightDismissEnabled = value;

				if (_popup != null)
				{
					_popup.IsLightDismissEnabled = value;
				}
			}
		}

		partial void InitializePopupPanelPartial();

		private void OnPopupOpened(object sender, object e)
		{
			if (_popup.Child is FrameworkElement child)
			{
				SizeChangedEventHandler handler = (_, __) => SetPopupPosition(Target, PopupPositionInTarget);

				child.SizeChanged += handler;

				_sizeChangedDisposable.Disposable = Disposable
					.Create(() => child.SizeChanged -= handler);
			}
		}

		public bool IsOpen
		{
			get => (bool)GetValue(IsOpenProperty);
			private set => SetValue(IsOpenProperty, value);
		}
		public static DependencyProperty IsOpenProperty { get; } =
			DependencyProperty.Register(
				nameof(IsOpen), typeof(bool),
				typeof(FlyoutBase),
				new FrameworkPropertyMetadata(BoolBoxes.False));

		#region Placement

		/// <summary>
		/// Preferred placement of the flyout.
		/// </summary>
		/// <remarks>
		/// If there's not enough place, the following logic will be used:
		/// https://docs.microsoft.com/en-us/previous-versions/windows/apps/dn308515(v=win.10)#placing-a-flyout
		/// </remarks>
		public FlyoutPlacementMode Placement
		{
			get { return (FlyoutPlacementMode)GetValue(PlacementProperty); }
			set { SetValue(PlacementProperty, value); }
		}

		public static DependencyProperty PlacementProperty { get; } =
			DependencyProperty.Register(
				"Placement",
				typeof(FlyoutPlacementMode),
				typeof(FlyoutBase),
				new FrameworkPropertyMetadata(default(FlyoutPlacementMode))
			);

		#endregion

		public LightDismissOverlayMode LightDismissOverlayMode
		{
			get
			{
				return (LightDismissOverlayMode)this.GetValue(LightDismissOverlayModeProperty);
			}
			set
			{
				this.SetValue(LightDismissOverlayModeProperty, value);
			}
		}

		public static DependencyProperty LightDismissOverlayModeProperty { get; } =
		Microsoft.UI.Xaml.DependencyProperty.Register(
			"LightDismissOverlayMode", typeof(LightDismissOverlayMode),
			typeof(FlyoutBase),
			new FrameworkPropertyMetadata(default(LightDismissOverlayMode)));


		/// <summary>
		/// Sets the light-dismiss colour, if the overlay is enabled. The external API for modifying this is to override the PopupLightDismissOverlayBackground, etc, static resource values.
		/// </summary>
		internal Brush LightDismissOverlayBackground
		{
			get { return (Brush)GetValue(LightDismissOverlayBackgroundProperty); }
			set { SetValue(LightDismissOverlayBackgroundProperty, value); }
		}

		internal static DependencyProperty LightDismissOverlayBackgroundProperty { get; } =
			DependencyProperty.Register("LightDismissOverlayBackground", typeof(Brush), typeof(FlyoutBase), new FrameworkPropertyMetadata(null, (s, e) => ((FlyoutBase)s).OnLightDismissOverlayBackgroundChanged(e)));

		private void OnLightDismissOverlayBackgroundChanged(DependencyPropertyChangedEventArgs e)
		{
			if (_popup is Popup winUIPopup)
			{
				winUIPopup.LightDismissOverlayBackground = (Brush)e.NewValue;
			}
		}

		public DependencyObject OverlayInputPassThroughElement
		{
			get => (DependencyObject)GetValue(OverlayInputPassThroughElementProperty);
			set => SetValue(OverlayInputPassThroughElementProperty, value);
		}

		public static DependencyProperty OverlayInputPassThroughElementProperty { get; } =
			DependencyProperty.Register(
				nameof(OverlayInputPassThroughElement),
				typeof(DependencyObject),
				typeof(FlyoutBase),
				new FrameworkPropertyMetadata(
					null,
					FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext,
					// MUX Reference: FlyoutBase_partial.cpp OnPropertyChanged2, FlyoutBase_OverlayInputPassThroughElement.
					propertyChangedCallback: (s, e) => ((FlyoutBase)s).m_ownsOverlayInputPassThroughElement = false));

		/// <summary>
		/// Gets or sets whether a disabled control can receive focus.
		/// </summary>
		[GeneratedDependencyProperty(DefaultValue = false, Options = FrameworkPropertyMetadataOptions.Inherits, ChangedCallback = true)]
		public partial bool AllowFocusWhenDisabled { get; set; }

		private void OnAllowFocusWhenDisabledChanged(bool oldValue, bool newValue) =>
			SynchronizePropertyToPopup(Popup.AllowFocusWhenDisabledProperty, Boxer.Box(AllowFocusWhenDisabled));

		/// <summary>
		/// Gets or sets a value that indicates whether the element automatically gets focus when the user interacts with it.
		/// </summary>
		[GeneratedDependencyProperty(DefaultValue = true, Options = FrameworkPropertyMetadataOptions.Inherits, ChangedCallback = true)]
		public partial bool AllowFocusOnInteraction { get; set; }

		/// <summary>
		/// Gets or sets a value that indicates how a flyout behaves when shown.
		/// </summary>
		public FlyoutShowMode ShowMode
		{
			get => (FlyoutShowMode)this.GetValue(ShowModeProperty);
			set => this.SetValue(ShowModeProperty, value);
		}

		/// <summary>
		/// Identifies the ShowMode dependency property.
		/// </summary>
		public static DependencyProperty ShowModeProperty { get; } =
			DependencyProperty.Register(
				nameof(ShowMode),
				typeof(FlyoutShowMode),
				typeof(FlyoutBase),
				new FrameworkPropertyMetadata(FlyoutShowMode.Standard, OnShowModePropertyChanged));

		private static void OnShowModePropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
		{
			// UpdateStateToShowMode normalizes Auto → Standard and writes back to ShowMode,
			// but DependencyProperty coalescing prevents infinite recursion.
			if (sender is FlyoutBase flyoutBase)
			{
				flyoutBase.UpdateStateToShowMode((FlyoutShowMode)args.NewValue);
			}
		}

		/// <summary>
		/// Gets a value that indicates whether the flyout should show commands
		/// as primary (toolbar) based on the input device used to open it.
		/// </summary>
		public bool InputDevicePrefersPrimaryCommands
		{
			get => (bool)GetValue(InputDevicePrefersPrimaryCommandsProperty);
			private set => SetValue(InputDevicePrefersPrimaryCommandsProperty, value);
		}

		/// <summary>
		/// Identifies the InputDevicePrefersPrimaryCommands dependency property.
		/// </summary>
		public static DependencyProperty InputDevicePrefersPrimaryCommandsProperty { get; } =
			DependencyProperty.Register(
				nameof(InputDevicePrefersPrimaryCommands),
				typeof(bool),
				typeof(FlyoutBase),
				new FrameworkPropertyMetadata(BoolBoxes.False));

		private void OnAllowFocusOnInteractionChanged(bool oldValue, bool newValue) =>
			SynchronizePropertyToPopup(Popup.AllowFocusOnInteractionProperty, Boxer.Box(AllowFocusOnInteraction));

		// In WinUI, Target is declared as a back-reference (weak reference) in
		// IsDependencyPropertyBackReference(). Using ManagedWeakReference (via WeakReferencePool)
		// prevents shared flyouts from leaking the previous placement target's ViewModel
		// via FlyoutBase → Target → DataContext, and avoids per-show allocations.
		private ManagedWeakReference _targetWeakRef;

		public FrameworkElement Target
		{
			get => _targetWeakRef?.IsAlive == true ? _targetWeakRef.Target as FrameworkElement : null;
			private set
			{
				// MUX Reference: FlyoutBase_Partial.cpp SetPlacementTarget (lines 2973-3008)
				// Detach ActualThemeChanged from old target on reassignment
				if (_targetWeakRef?.IsAlive == true && _targetWeakRef.Target is FrameworkElement oldTarget)
				{
					oldTarget.ActualThemeChanged -= OnPlacementTargetActualThemeChanged;
				}

				WeakReferencePool.ReturnWeakReference(this, _targetWeakRef);
				_targetWeakRef = value is not null ? WeakReferencePool.RentWeakReference(this, value) : null;
			}
		}

		// Hook up an event handler that will forward any theme changes to the flyout.
		// MUX Reference: FlyoutBase_Partial.cpp SetPlacementTarget (lines 3000-3005)
		private void OnPlacementTargetActualThemeChanged(FrameworkElement sender, object args)
		{
			ForwardThemeToPresenter();
		}

		/// <summary>
		/// Defines an optional position of the popup in the <see cref="Target"/> element.
		/// </summary>
		internal Point? PopupPositionInTarget => m_isPositionedAtPoint ? m_targetPoint : default(Point?);

		public void Hide()
		{
			Hide(canCancel: true);
		}

		internal bool Hide(bool canCancel)
		{
			var cancel = false;
			if (canCancel)
			{
				OnClosing(ref cancel);
			}

			if (!cancel && canCancel)
			{
				HideChildFlyouts();
			}

			if (!cancel)
			{
				// Detach ActualThemeChanged on close to avoid holding the flyout alive
				if (_targetWeakRef?.IsAlive == true && _targetWeakRef.Target is FrameworkElement closingTarget)
				{
					closingTarget.ActualThemeChanged -= OnPlacementTargetActualThemeChanged;
				}

				m_openingCanceled = true;

				RemoveRootVisualPointerMovedHandler();

				if (_popup?.Child is FrameworkElement closingPresenter)
				{
					closingPresenter.LayoutUpdated -= OnPresenterLaidOutForOpening;
				}

				m_wrRootVisual = null;

				// Uno-specific: WinUI keeps the root it set until the next Standard show. Letting go of it on close keeps a
				// flyout that outlives its window from holding that window's tree.
				if (m_ownsOverlayInputPassThroughElement)
				{
					OverlayInputPassThroughElement = null;
				}

				if (_popup != null)
				{
					_popup.IsOpen = false;
				}
				IsOpen = false;

				OnClosed();

				RemoveFromOpenFlyouts();
			}

			return cancel;
		}

		private protected void RemoveFromOpenFlyouts()
		{
			if (_openFlyouts.Count > 0 && _openFlyouts[0] == this)
			{
				_openFlyouts.Remove(this);

				_isClosedPending = true;

				// TODO Uno: Closed should occur on PresenterUnloaded,
				// but that requires aligned loading/unloading lifecycle. #2895
				_ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
				{
					Closed?.Invoke(this, EventArgs.Empty);
					_isClosedPending = false;

					HideChildFlyouts();
				});
			}
		}

		private void HideChildFlyouts()
		{
			if (_openFlyouts.Count == 0 || (_openFlyouts.Count == 1 && _openFlyouts[0] == this))
			{
				return;
			}

			// Hide changes _openFlyouts, and this flyout is already out of it when called from the Closed callback
			foreach (var flyout in _openFlyouts.ToArray())
			{
				if (flyout != this && flyout.IsPlacedInside(this))
				{
					flyout.Hide(canCancel: true);
				}
			}
		}

		private bool IsPlacedInside(FlyoutBase other)
		{
			if (other._popup?.Child is not { } presenter)
			{
				return false;
			}

			for (DependencyObject node = Target; node is not null; node = VisualTreeHelper.GetParent(node))
			{
				if (node == presenter)
				{
					return true;
				}
			}

			return false;
		}

		public void ShowAt(FrameworkElement placementTarget)
		{
			ShowAt(placementTarget, null);
		}

		public void ShowAt(DependencyObject placementTarget, FlyoutShowOptions showOptions)
		{
			FrameworkElement visualRoot;
			// Show at the target element, if target is null use the frame as target
			if (placementTarget is not null)
			{
				visualRoot = placementTarget as FrameworkElement;
			}
			else
			{
				UIElement rootElement = XamlRoot?.Content;
				visualRoot = rootElement as FrameworkElement;
			}
			EnsureAssociatedXamlRoot(placementTarget);
			ShowAtCore(visualRoot, showOptions);
		}

		private void EnsureAssociatedXamlRoot(DependencyObject placementTarget)
		{
			VisualTree visualTree = VisualTree.GetUniqueVisualTreeNoRef(
				this,
				placementTarget,
				null);

			if (visualTree is not null)
			{
				visualTree.AttachElement(this);
			}
		}

		private protected virtual void ShowAtCore(FrameworkElement placementTarget, FlyoutShowOptions showOptions)
		{
			EnsurePopupCreated();

			// Not on Hide: the dismissing press closes the flyout before it reaches the element under it.
			m_passedThroughDismissingPress = null;

			m_hasPlacementOverride = false;

			if (_isClosedPending)
			{
				return;
			}

			if (IsOpen)
			{
				if (placementTarget == Target)
				{
					return;
				}
				else
				{
					// Close at previous placement target before opening at new one (without raising Closing)
					Hide(canCancel: false);
				}
			}

			Target = placementTarget;

			// Attach ActualThemeChanged while open so flyout tracks target's theme
			if (placementTarget is not null)
			{
				placementTarget.ActualThemeChanged += OnPlacementTargetActualThemeChanged;
			}

			ForwardTargetPropertiesToPresenter();
			ForwardPopupFlowDirection();

			// Capture the input device that triggered this flyout (mirrors WinUI ValidateAndSetParameters)
			var contentRoot = VisualTree.GetContentRootForElement(placementTarget);
			if (contentRoot is not null)
			{
				m_inputDeviceTypeUsedToOpen = contentRoot.InputManager.LastInputDeviceType;
			}

			XamlRoot = placementTarget?.XamlRoot;
			_popup.XamlRoot = XamlRoot;
			_popup.PlacementTarget = placementTarget;
			UpdatePopupPanelSizePartial();

			if (showOptions != null)
			{
				if (showOptions.Position is { } positionValue)
				{
					m_isPositionedAtPoint = true;

					if (placementTarget != null)
					{
						// Uno TODO: Calling TransformToVisual(null) on an element within the main visual tree will include the status bar height, which we don't
						// want because the status bar is otherwise excluded from layout calculations. We get the transform relative to the managed root view instead.
						UIElement reference =
							null;

						var transformToRoot = placementTarget.TransformToVisual(reference);
						positionValue = transformToRoot.TransformPoint(positionValue);
					}

					if (double.IsNaN(positionValue.X) || double.IsNaN(positionValue.Y))
					{
						throw new ArgumentException("Invalid flyout position");
					}

					var xamlRoot = XamlRoot ?? placementTarget?.XamlRoot;
					Rect visibleBounds = xamlRoot.VisualTree.VisibleBounds;
					positionValue = new Point(
						Math.Clamp(positionValue.X, visibleBounds.Left, visibleBounds.Right),
						Math.Clamp(positionValue.Y, visibleBounds.Top, visibleBounds.Bottom));

					SetTargetPosition(positionValue);
				}

				if (showOptions.Placement != FlyoutPlacementMode.Auto)
				{
					m_hasPlacementOverride = true;
					m_placementOverride = showOptions.Placement;
				}
			}

			// Placements are expressed relative to the target's flow direction, so horizontal ones are reversed for right-to-left targets
			// (WinUI: GetEffectivePlacementMode). The popup panel positions the popup in left-to-right window coordinates.
			_popup.DesiredPlacement = GetEffectivePlacement(placementTarget?.FlowDirection ?? FlowDirection.LeftToRight) switch
			{
				FlyoutPlacementMode.Top => PopupPlacementMode.Top,
				FlyoutPlacementMode.Bottom => PopupPlacementMode.Bottom,
				FlyoutPlacementMode.Left => PopupPlacementMode.Left,
				FlyoutPlacementMode.Right => PopupPlacementMode.Right,
				FlyoutPlacementMode.TopEdgeAlignedLeft => PopupPlacementMode.TopEdgeAlignedLeft,
				FlyoutPlacementMode.TopEdgeAlignedRight => PopupPlacementMode.TopEdgeAlignedRight,
				FlyoutPlacementMode.BottomEdgeAlignedLeft => PopupPlacementMode.BottomEdgeAlignedLeft,
				FlyoutPlacementMode.BottomEdgeAlignedRight => PopupPlacementMode.BottomEdgeAlignedRight,
				FlyoutPlacementMode.LeftEdgeAlignedTop => PopupPlacementMode.LeftEdgeAlignedTop,
				FlyoutPlacementMode.LeftEdgeAlignedBottom => PopupPlacementMode.LeftEdgeAlignedBottom,
				FlyoutPlacementMode.RightEdgeAlignedTop => PopupPlacementMode.RightEdgeAlignedTop,
				FlyoutPlacementMode.RightEdgeAlignedBottom => PopupPlacementMode.RightEdgeAlignedBottom,
				_ => PopupPlacementMode.Auto,
			};

			UpdateStateToShowMode(showOptions?.ShowMode ?? FlyoutShowMode.Standard);

			// MUX Reference: FlyoutBase_partial.cpp Open, which keeps the placement target's public root visual
			// and sets the light dismiss behavior before raising Opening.
			m_wrRootVisual = VisualTree.GetForElement(placementTarget)?.PublicRootVisual is { } rootVisual
				? new WeakReference<UIElement>(rootVisual)
				: null;

			SetPopupLightDismissBehavior();

			ResetPresenterSize();

			// MUX Reference FlyoutBase_partial.cpp, tag winui3/release/2.4.0, commit e8442d07a
			// FlyoutBase::Open. Only FlyoutBasePopupPanel measures the presenter with an infinite size and sizes it to its place
			// (OnPresenterPlaced), so only its presenters get Open's sizes.
			// TODO Uno: the date and time picker flyouts keep the plain PopupPanel, which measures with the window's size rather than
			// an infinite one (CPopupRoot::MeasureOverride), and doesn't size the presenter to its place. Their LoopingSelectors would
			// fill it, so their presenters keep their own size and the Width of their style, where WinUI's are NaN: placed, they come
			// out at their MinWidth (the same value); Full, at the area's width.
			if (GetPresenter() is { } presenter && _popup?.PopupPanel is FlyoutBasePopupPanel)
			{
				if (EffectivePlacement == FlyoutPlacementMode.Full && CanResizePresenter)
				{
					// In full mode we don't need to measure the presenter's size to determine placement.
					// By default Popup will give it infinite size, which we don't want for perf reasons.
					// The actual size will be set after the popup is loaded. For now we'll just set size to 1.
					presenter.Width = 1;
					presenter.Height = 1;
					m_isPresenterWidthResized = true;
					m_isPresenterHeightResized = true;
					m_presenterSizeBeforeResize = new Size(1, 1);
				}
				else
				{
					// Reset forced resizing of width/height to get content's auto dimensions.
					presenter.Width = double.NaN;
					presenter.Height = double.NaN;
				}
			}

			try
			{
				OnOpening();
			}
			catch
			{
				// Uno-specific: an Opening handler that throws leaves the flyout closed; don't keep the window's root.
				m_wrRootVisual = null;
				if (m_ownsOverlayInputPassThroughElement)
				{
					OverlayInputPassThroughElement = null;
				}

				throw;
			}

			if (m_openingCanceled)
			{
				return;
			}

			if (m_shouldHideIfPointerMovesAway)
			{
				AddRootVisualPointerMovedHandler();
			}

			m_isPresenterLaidOutForOpening = false;
			if (_popup.Child is FrameworkElement openingPresenter)
			{
				openingPresenter.LayoutUpdated -= OnPresenterLaidOutForOpening;
				openingPresenter.LayoutUpdated += OnPresenterLaidOutForOpening;
			}

			Open();
			IsOpen = true;

			// **************************************************************************************
			// UNO-FIX: Defer the raising of the Opened event to ensure everything is well
			// initialized before opening it.
			// **************************************************************************************
			_ = Dispatcher.RunAsync(CoreDispatcherPriority.Idle, () =>
			// **************************************************************************************
			{
				if (IsOpen)
				{
					OnOpened();
					Opened?.Invoke(this, EventArgs.Empty);
				}
			});
		}

		partial void UpdatePopupPanelSizePartial();

		private void SetTargetPosition(Point targetPoint)
		{
			m_isTargetPositionSet = true;
			m_targetPoint = targetPoint;
		}

		private void ApplyTargetPosition()
		{
			if (m_isTargetPositionSet && _popup != null)
			{
				_popup.HorizontalOffset = m_targetPoint.X;
				_popup.VerticalOffset = m_targetPoint.Y;
			}
		}

		private void UpdateStateToShowMode(FlyoutShowMode showMode)
		{
			if (showMode == FlyoutShowMode.Auto)
			{
				showMode = FlyoutShowMode.Standard;
			}

			ShowMode = showMode;

			var oldShouldHideIfPointerMovesAway = m_shouldHideIfPointerMovesAway;

			switch (showMode)
			{
				case FlyoutShowMode.Standard:
					m_shouldTakeFocus = true;
					m_shouldHideIfPointerMovesAway = false;
					m_shouldOverlayPassThroughAllInput = false;
					break;
				case FlyoutShowMode.Transient:
					m_shouldTakeFocus = false;
					m_shouldHideIfPointerMovesAway = false;
					m_shouldOverlayPassThroughAllInput = true;
					break;
				case FlyoutShowMode.TransientWithDismissOnPointerMoveAway:
					m_shouldTakeFocus = false;
					m_shouldHideIfPointerMovesAway = true;
					m_shouldOverlayPassThroughAllInput = true;
					break;
			}

			if (_popup is { IsOpen: true })
			{
				SetPopupLightDismissBehavior();

				if (m_shouldHideIfPointerMovesAway && !oldShouldHideIfPointerMovesAway)
				{
					AddRootVisualPointerMovedHandler();
				}
				else if (!m_shouldHideIfPointerMovesAway && oldShouldHideIfPointerMovesAway)
				{
					RemoveRootVisualPointerMovedHandler();
				}
			}
		}

		// MUX Reference: FlyoutBase_partial.cpp AddRootVisualPointerMovedHandler.
		// Uno-specific: the handler also goes on the flyout's light-dismiss panel. It covers the window while the flyout is
		// open and receives the moves, where WinUI's light-dismiss layer lets them through to the root visual.
		private void AddRootVisualPointerMovedHandler()
		{
			if (!m_isRootVisualPointerMovedHandlerAttached)
			{
				m_rootVisualPointerMovedHandler ??= OnRootVisualPointerMoved;

				if (m_wrRootVisual is not null && m_wrRootVisual.TryGetTarget(out var rootVisual))
				{
					rootVisual.PointerMoved += m_rootVisualPointerMovedHandler;
				}

				if (_popup?.PopupPanel is { } popupPanel)
				{
					popupPanel.PointerMoved += m_rootVisualPointerMovedHandler;
				}

				m_isRootVisualPointerMovedHandlerAttached = true;
			}
		}

		// MUX Reference: FlyoutBase_partial.cpp RemoveRootVisualPointerMovedHandler.
		private void RemoveRootVisualPointerMovedHandler()
		{
			if (m_isRootVisualPointerMovedHandlerAttached)
			{
				if (m_wrRootVisual is not null && m_wrRootVisual.TryGetTarget(out var rootVisual))
				{
					rootVisual.PointerMoved -= m_rootVisualPointerMovedHandler;
				}

				if (_popup?.PopupPanel is { } popupPanel)
				{
					popupPanel.PointerMoved -= m_rootVisualPointerMovedHandler;
				}

				m_isRootVisualPointerMovedHandlerAttached = false;
			}
		}

		private void OnPresenterLaidOutForOpening(object sender, object args)
		{
			m_isPresenterLaidOutForOpening = true;

			if (_popup?.Child is FrameworkElement presenter)
			{
				presenter.LayoutUpdated -= OnPresenterLaidOutForOpening;
			}
		}

		// MUX Reference: FlyoutBase_partial.cpp OnRootVisualPointerMoved.
		// Hides the flyout in TransientWithDismissOnPointerMoveAway mode when the pointer moves more than 80 pixels away.
		private void OnRootVisualPointerMoved(object sender, Input.PointerRoutedEventArgs args)
		{
			// The flyout is hidden when the pointer is moved more than 80 pixels
			// away from its bounds. This is the square of that threshold distance.
			const double hidingThreshold = 6400;

			if (_popup?.Child is not FrameworkElement presenter || !m_isPresenterLaidOutForOpening)
			{
				return;
			}

			// Uno-specific: moves of a pointer captured inside the flyout bubble up to its light-dismiss panel. In WinUI
			// they reach the popup root, not the root visual, so they never hide the flyout.
			if (PointerCapture.TryGet(args.Pointer, out var capture) && capture.ExplicitTarget is { } captureTarget)
			{
				for (DependencyObject element = captureTarget; element is not null; element = VisualTreeHelper.GetParent(element))
				{
					if (element == presenter)
					{
						return;
					}
				}
			}

			var pointerPosition = args.GetCurrentPoint(null).Position;

			var presenterBounds = new Rect(0, 0, presenter.ActualWidth, presenter.ActualHeight);
			var rootPresenterBounds = presenter.TransformToVisual(null).TransformBounds(presenterBounds);

			var left = rootPresenterBounds.X;
			var top = rootPresenterBounds.Y;
			var right = left + rootPresenterBounds.Width;
			var bottom = top + rootPresenterBounds.Height;
			double xDistance = 0;
			double yDistance = 0;

			if (pointerPosition.X < left)
			{
				xDistance = left - pointerPosition.X;
			}
			else if (pointerPosition.X > right)
			{
				xDistance = pointerPosition.X - right;
			}

			if (pointerPosition.Y < top)
			{
				yDistance = top - pointerPosition.Y;
			}
			else if (pointerPosition.Y > bottom)
			{
				yDistance = pointerPosition.Y - bottom;
			}

			if (xDistance * xDistance + yDistance * yDistance > hidingThreshold)
			{
				Hide();
			}
		}

		// Uno-specific: the press that dismissed this flyout and was passed on to the element under it. That element
		// receives it once the flyout has closed, and can use this to tell the flyout was open when the press began.
		internal void OnDismissingPressPassedThrough(Input.PointerRoutedEventArgs args)
			=> m_passedThroughDismissingPress = GetPressKey(args);

		internal bool WasDismissedBy(Input.PointerRoutedEventArgs args)
			=> m_passedThroughDismissingPress is { } press && press == GetPressKey(args);

		private static (uint PointerId, ulong Timestamp) GetPressKey(Input.PointerRoutedEventArgs args)
		{
			var point = args.GetCurrentPoint(null);
			return (point.PointerId, point.Timestamp);
		}

		// MUX Reference: FlyoutBase_partial.cpp SetPopupLightDismissBehavior. The popup's IsLightDismissEnabled is kept in
		// sync by IsLightDismissOverlayEnabled instead.
		private void SetPopupLightDismissBehavior()
		{
			if (m_shouldOverlayPassThroughAllInput)
			{
				if (OverlayInputPassThroughElement is null
					&& m_wrRootVisual is not null
					&& m_wrRootVisual.TryGetTarget(out var rootVisual))
				{
					OverlayInputPassThroughElement = rootVisual;
					m_ownsOverlayInputPassThroughElement = true;
				}
			}
			else if (m_ownsOverlayInputPassThroughElement)
			{
				OverlayInputPassThroughElement = null;
			}
		}

		private protected virtual void OnOpening()
		{
			// Set InputDevicePrefersPrimaryCommands based on input device type (mirrors WinUI OnOpening)
			switch (m_inputDeviceTypeUsedToOpen)
			{
				case InputDeviceType.None:
				case InputDeviceType.Mouse:
				case InputDeviceType.Keyboard:
				case InputDeviceType.GamepadOrRemote:
					InputDevicePrefersPrimaryCommands = false;
					break;
				case InputDeviceType.Touch:
				case InputDeviceType.Pen:
					InputDevicePrefersPrimaryCommands = true;
					break;
			}

			m_openingCanceled = false;
			Opening?.Invoke(this, EventArgs.Empty);
		}

		private protected virtual void OnClosing(ref bool cancel)
		{
			var closing = new FlyoutBaseClosingEventArgs();
			Closing?.Invoke(this, closing);
			cancel = closing.Cancel;
		}

		private protected virtual void OnClosed()
		{
			m_isTargetPositionSet = false;
			InputDevicePrefersPrimaryCommands = false;

			// Clear PlacementTarget to break the strong reference chain
			// FlyoutBase → Popup → PlacementTarget → control → DataContext → ViewModel.
			// Target itself is a WeakReference (matching WinUI's back-reference), so it
			// doesn't need explicit clearing — GC can collect the target once removed from tree.
			// We intentionally do NOT clear Target here because commands (e.g., in
			// TextCommandBarFlyout) may still access Target after the flyout closes.
			if (_popup is { } popup)
			{
				popup.PlacementTarget = null;

				if (popup.Child is FrameworkElement presenter)
				{
					presenter.ClearValue(FrameworkElement.DataContextProperty);
				}
			}

		}

		/// <summary>
		/// Forwards the placement target's flow direction to the popup so that the flyout content is laid out (and mirrored) like the target.
		/// Ported from WinUI: FlyoutBase_partial.cpp ForwardPopupFlowDirection.
		/// </summary>
		private void ForwardPopupFlowDirection()
		{
			if (_popup is not null)
			{
				// The popup is reused across openings, so a missing target resets the direction rather than keeping the previous target's.
				_popup.FlowDirection = Target?.FlowDirection ?? FlowDirection.LeftToRight;
			}
		}

		/// <summary>
		/// Forwards DataContext, flow direction and theme from the placement target to the presenter.
		/// Ported from WinUI: FlyoutBase_partial.cpp ForwardTargetPropertiesToPresenter.
		/// </summary>
		private void ForwardTargetPropertiesToPresenter()
		{
			if (_popup?.Child is FrameworkElement presenter)
			{
				if (Target is { } target)
				{
					presenter.DataContext = target.DataContext;
				}

				// The presenter is reused across openings, so a missing target resets the direction rather than keeping the previous target's.
				presenter.FlowDirection = Target?.FlowDirection ?? FlowDirection.LeftToRight;
			}

			ForwardThemeToPresenter();
		}

		// MUX Reference: FlyoutBase_Partial.cpp FlyoutBase::ForwardThemeToPresenter (lines 1534-1592).
		// Forwards the placement target's theme to the presenter and popup so the flyout matches the region
		// it was opened from. Element-level theme forwarding is Skia/WASM-only; native targets support
		// OS + application theme, so on native this is a no-op and the flyout follows the app/OS theme.
		private void ForwardThemeToPresenter()
		{
			if (_popup?.Child is not Control presenter)
			{
				return;
			}

			// Ensure the Flyout matches the theme of its placement target.
			var requestedThemeProperty = FrameworkElement.RequestedThemeProperty;

			// We'll only override the requested theme on the presenter if its value hasn't been explicitly set.
			// Otherwise, we'll abide by its existing value.
			if (presenter.GetCurrentHighestValuePrecedence(requestedThemeProperty) == DependencyPropertyValuePrecedences.DefaultValue ||
				m_isFlyoutPresenterRequestedThemeOverridden)
			{
				var currentFlyoutPresenterTheme = presenter.RequestedTheme;
				var requestedTheme = ElementTheme.Default;

				// Walk up the tree from the placement target until we find an element with a RequestedTheme.
				DependencyObject spCurrent = Target;
				while (spCurrent is not null)
				{
					var spCurrentAsFE = spCurrent as FrameworkElement;

					requestedTheme = spCurrentAsFE?.RequestedTheme ?? ElementTheme.Default;

					if (requestedTheme != ElementTheme.Default)
					{
						break;
					}

					var spParent = VisualTreeHelper.GetParent(spCurrent);
					// Uno: an open Popup's Child is visually hosted in the uno-internal PopupPanel under
					// PopupRoot — WinUI parents Popup.Child directly to PopupRoot — so WinUI's
					// "parent is PopupRoot" check maps to the PopupPanel (PopupRoot kept for safety).
					if (spParent is PopupPanel or PopupRoot)
					{
						// If the target is in a Popup and the Popup is in the Visual Tree, we want to inherit the theme
						// from that Popup's parent. Otherwise we will get the App's theme, which might not be what
						// is expected.
						spParent = spCurrentAsFE?.Parent;
					}

					spCurrent = spParent;
				}

				if (requestedTheme != currentFlyoutPresenterTheme)
				{
					presenter.RequestedTheme = requestedTheme;
					m_isFlyoutPresenterRequestedThemeOverridden = true;
				}

				// Also set the popup's theme. If there is a SystemBackdrop on the menu, it'll be watching the theme on the
				// popup itself rather than the presenter set as the popup's child.
				_popup.RequestedTheme = requestedTheme;
			}
		}

		private protected virtual void OnOpened() { }

		protected virtual Control CreatePresenter() => null;

		private void OnPopupClosed(object sender, object e)
		{
			Hide(canCancel: false);
			_sizeChangedDisposable.Disposable = null;
		}

		// Ported from WinUI: FlyoutBase_partial.cpp OnPopupLostFocus (lines 2349-2434)
		private void OnPopupLostFocus(object sender, RoutedEventArgs args)
		{
			if (_popup is not { IsOpen: true })
			{
				return;
			}

			var contentRoot = VisualTree.GetContentRootForElement(this);
			if (contentRoot?.FocusManager.FocusedElement is not UIElement focusedElement)
			{
				return;
			}

			// Walk up from the focused element (WinUI: FlyoutBase_partial.cpp lines 2394-2420).
			// GetUIElementAdjustedParentInternal handles the popup jump (PopupPanel -> Popup),
			// so this walk correctly finds Popup ancestors.
			var currentElement = focusedElement;
			Popup popupAncestor = null;
			bool popupRootExists = false;
			bool popupAncestorIsLightDismiss = false;

			while (currentElement != null)
			{
				// WinUI: FlyoutBase_partial.cpp lines 2396-2401
				if (currentElement is PopupRoot)
				{
					popupRootExists = true;
					currentElement = currentElement.GetUIElementAdjustedParentInternal(false);
					continue;
				}

				if (currentElement is Popup popup)
				{
					popupAncestor = popup;
					// WinUI: IsSelfOrAncestorLightDismiss() = m_fIsLightDismiss || m_fIsSubMenu
					popupAncestorIsLightDismiss = popup.IsLightDismissEnabled || popup.IsSubMenu;
					break;
				}

				currentElement = currentElement.GetUIElementAdjustedParentInternal(false);
			}

			// WinUI: FlyoutBase_partial.cpp lines 2422-2429
			if (!popupRootExists && (popupAncestor == null || !popupAncestorIsLightDismiss))
			{
				Hide();
			}
		}

		internal virtual void Open()
		{
			EnsurePopupCreated();

			// Forward the target's DataContext (and theme) to the presenter, as ShowAtCore does — the popup no
			// longer carries the DataContext.
			ForwardTargetPropertiesToPresenter();

			SetPopupPosition(Target, PopupPositionInTarget);
			ApplyTargetPosition();

			if (XamlRoot is not null && _popup.XamlRoot is null)
			{
				_popup.XamlRoot = XamlRoot;
			}
			UpdatePopupPanelSizePartial();

			_popup.SetShouldTakeFocus(m_shouldTakeFocus);
			_popup.IsOpen = true;

			AddToOpenFlyouts();
		}

		private protected void AddToOpenFlyouts()
		{
			if (!_openFlyouts.Contains(this))
			{
				_openFlyouts.Add(this);
			}
		}

		private void SetPopupPosition(FrameworkElement placementTarget, Point? positionInTarget)
		{
			_popup.PlacementTarget = placementTarget;

			if (positionInTarget is Point position)
			{
				_popup.HorizontalOffset = position.X;
				_popup.VerticalOffset = position.Y;
			}
		}

		private void SynchronizePropertyToPopup(DependencyProperty property, object value)
		{
			// This is present to force properties to be propagated to the popup of the flyout
			// since it is not directly a child in the visual tree of the flyout.
			_popup?.SetValue(property, value, precedence: DependencyPropertyValuePrecedences.Local);
		}

		public static FlyoutBase GetAttachedFlyout(FrameworkElement element)
		{
			return (FlyoutBase)element.GetValue(AttachedFlyoutProperty);
		}

		public static void SetAttachedFlyout(FrameworkElement element, FlyoutBase value)
		{
			element.SetValue(AttachedFlyoutProperty, value);
		}

		public static DependencyProperty AttachedFlyoutProperty
		{
			[DynamicDependency(nameof(GetAttachedFlyout))]
			[DynamicDependency(nameof(SetAttachedFlyout))]
			get;
		} = DependencyProperty.RegisterAttached(
				"AttachedFlyout",
				typeof(FlyoutBase),
				typeof(FlyoutBase),
				new FrameworkPropertyMetadata(null));

		public static void ShowAttachedFlyout(FrameworkElement flyoutOwner)
		{
			var flyout = GetAttachedFlyout(flyoutOwner);

			// FlyoutBase has no DataContext of its own (it is a DependencyObject, not a FrameworkElement — WinUI parity).
			// ShowAt → ShowAtCore → ForwardTargetPropertiesToPresenter forwards the owner's DataContext to the presenter;
			// content and items then resolve their {Binding}s through normal visual-tree inheritance from the presenter.
			flyout?.ShowAt(flyoutOwner);
		}

		internal static Rect CalculateAvailableWindowRect(bool isMenuFlyout, Popup popup, object placementTarget, bool hasTargetPosition, Point positionPoint, bool isFull)
		{
#if HAS_UNO // This is a significantly simplified version of the WinUI logic.
			// UNO TODO: UWP also uses values coming from the app bars, if any.
			var availableRect = XamlRoot.GetImplementationForElement(popup)?.VisualTree.VisibleBounds ?? default;

			var intersectionRect = RectHelper.Intersect(availableRect, InputPane.GetForCurrentView().OccludedRect);
			if (intersectionRect.Height > 0)
			{
				availableRect.Height -= intersectionRect.Height;
			}

			return availableRect;
#endif
		}

		/// <summary>
		/// Places the open flyout again once the input pane shows or hides, so it stays above the pane.
		/// </summary>
		internal void NotifyInputPaneStateChange(bool isInputPaneVisible)
		{
			// A full presenter keeps its size: it's placed again in the new area (FlyoutBase::NotifyInputPaneStateChange).
			if (!isInputPaneVisible && EffectivePlacement != FlyoutPlacementMode.Full)
			{
				// The presenter's size was reduced by us to fit it on screen.
				// Now that the IHM is going away, let it size itself again.
				ResetPresenterSize();
			}

			// Uno places the presenter when its popup panel arranges, which resizes it again if needed (OnPresenterPlaced).
			// A presenter that can't be resized is measured with the area above the pane (FlyoutBasePopupPanel), so measure it again.
			if (!m_allowPresenterResizing)
			{
				_popup?.PopupPanel?.InvalidateMeasure();
			}

			_popup?.PopupPanel?.InvalidateArrange();
		}

		/// <summary>
		/// Whether the presenter is sized to its place, as WinUI's PerformPlacement does: shrunk to fit next to its target
		/// (ResizeToFit), or given the area of a full flyout.
		/// </summary>
		/// <remarks>
		/// Uno leaves out the flyouts shown at a point: their popup panel places them from their own size.
		/// </remarks>
		internal bool CanResizePresenter => m_allowPresenterResizing && !m_isTargetPositionSet;

		/// <summary>
		/// The size the presenter is placed from: its size before being shrunk on each axis it was shrunk on, so it keeps the
		/// side and the size it was given, and its desired size on the other axis, so it can still grow there.
		/// </summary>
		internal Size GetPresenterPlacementSize(Size desiredSize) => new(
			m_isPresenterWidthResized ? m_presenterSizeBeforeResize.Width : desiredSize.Width,
			m_isPresenterHeightResized ? m_presenterSizeBeforeResize.Height : desiredSize.Height);

		/// <summary>
		/// Called once the popup panel placed the presenter, before it arranges it. When that place doesn't match the presenter's
		/// size, the presenter is sized to it, as WinUI does in PerformPlacement when the presenter, its target or the input pane
		/// change.
		/// </summary>
		/// <remarks>
		/// WinUI sizes the presenter in its SizeChanged handler. Uno updates effective viewports while it arranges, so it sizes the
		/// presenter before arranging it: arranged first at the unconstrained size it was measured at, the presenter would let a
		/// virtualizing panel in it realize all its items, which doesn't happen on WinUI.
		/// </remarks>
		internal void OnPresenterPlaced(Size placementSize, Size presenterRectSize, Size desiredSize)
		{
			if (!CanResizePresenter || AreClose(presenterRectSize, desiredSize))
			{
				return;
			}

			// The last size given to the presenter ends the loop when the presenter can't take it (e.g. its MaxHeight).
			// An empty place (no window yet, or an input pane covering it all) would latch a zero-size presenter.
			var skipReason =
				m_lastPresenterRectSize is { } lastPresenterRectSize && AreClose(presenterRectSize, lastPresenterRectSize) ? "it was already given that size"
				: presenterRectSize.Width <= 0 || presenterRectSize.Height <= 0 ? "the place is empty"
				: null;
			if (skipReason is not null)
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug($"Presenter not resized to {presenterRectSize} (desired {desiredSize}): {skipReason}.");
				}

				return;
			}

			PerformPlacement(placementSize, presenterRectSize);
		}

		// MUX Reference FlyoutBase_partial.cpp (PerformPlacement), commit b9fa30e549de859f15fb84f153cc6136b981d10a: only the
		// presenter sizing is ported, as Uno computes the presenter's place when its popup panel arranges.
		private void PerformPlacement(Size presenterSize, Size presenterRectSize)
		{
			if (!CanResizePresenter
				|| _popup is not { IsOpen: true }
				|| GetPresenter() is not { } presenter)
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug($"Presenter sizing skipped: {(CanResizePresenter ? "the flyout is closed" : "resizing is not allowed")}.");
				}

				return;
			}

			var margin = presenter.Margin;
			m_isPresenterWidthResized = SetPresenterLength(presenter, FrameworkElement.WidthProperty, m_isPresenterWidthResized, presenterSize.Width, presenterRectSize.Width, margin.Left + margin.Right);
			m_isPresenterHeightResized = SetPresenterLength(presenter, FrameworkElement.HeightProperty, m_isPresenterHeightResized, presenterSize.Height, presenterRectSize.Height, margin.Top + margin.Bottom);
			m_presenterSizeBeforeResize = presenterSize;
			m_lastPresenterRectSize = presenterRectSize;

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug(m_isPresenterWidthResized || m_isPresenterHeightResized
					? $"Presenter resized from {presenterSize} to {presenterRectSize} (width {m_isPresenterWidthResized}, height {m_isPresenterHeightResized})."
					: $"Presenter back to its own size {presenterSize}.");
			}

			static bool SetPresenterLength(Control presenter, DependencyProperty property, bool wasResized, double length, double placedLength, double margins)
			{
				if (AreClose(placedLength, length))
				{
					if (wasResized)
					{
						presenter.SetValue(property, double.NaN);
					}

					return false;
				}

				presenter.SetValue(property, Boxer.Box(Math.Max(0, placedLength - margins)));
				return true;
			}
		}

		private void ResetPresenterSize()
		{
			if ((m_isPresenterWidthResized || m_isPresenterHeightResized) && this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"Presenter size reset (was resized from {m_presenterSizeBeforeResize}).");
			}

			if (GetPresenter() is { } presenter)
			{
				// As WinUI, the presenter's own size is NaN, whatever its style sets (FlyoutBase::Open).
				if (m_isPresenterWidthResized)
				{
					presenter.Width = double.NaN;
				}

				if (m_isPresenterHeightResized)
				{
					presenter.Height = double.NaN;
				}
			}

			m_isPresenterWidthResized = false;
			m_isPresenterHeightResized = false;
			m_lastPresenterRectSize = null;
		}

		// As WinUI's PerformPlacement, which compares the presenter's size with its place exactly.
		private static bool AreClose(double value1, double value2) => value1 == value2;

		private static bool AreClose(Size size1, Size size2) => AreClose(size1.Width, size2.Width) && AreClose(size1.Height, size2.Height);

		internal void SetPresenterStyle(
			Control pPresenter,
			Style pStyle)
		{
			Debug.Assert(pPresenter != null);

			if (pStyle != null)
			{
				pPresenter.Style = pStyle;
			}
			else
			{
				pPresenter.ClearValue(Control.StyleProperty);
			}
		}

		internal virtual Control GetPresenter() => _popup?.Child as Control;

		internal Rect UpdateTargetPosition(Rect availableWindowRect, Size presenterSize, Rect presenterRect)
		{
			double horizontalOffset = 0.0;
			double verticalOffset = 0.0;
			double maxWidth = double.NaN;
			double maxHeight = double.NaN;
			bool isMenuFlyout = this is MenuFlyout;
			bool preferTopPlacement = false;

			Debug.Assert(_popup != null);
			Debug.Assert(m_isTargetPositionSet);

			horizontalOffset = m_targetPoint.X;
			verticalOffset = m_targetPoint.Y;

			FlowDirection flowDirection = _popup.FlowDirection;
			bool isRightToLeft = flowDirection is FlowDirection.RightToLeft;
			FlyoutPlacementMode placementMode = EffectivePlacement;

			// We want to preserve existing MenuFlyout behavior - it will continue to ignore the Placement property.
			// We also don't want to adjust anything if we've been positioned for a DatePicker or TimePicker -
			// in those cases, we've already been put at exactly the position we want to be at.
			if (!isMenuFlyout && !m_isPositionedForDateTimePicker)
			{
				switch (placementMode)
				{
					case FlyoutPlacementMode.Top:
						horizontalOffset -= presenterSize.Width / 2;
						verticalOffset -= presenterSize.Height;
						break;
					case FlyoutPlacementMode.Bottom:
						horizontalOffset -= presenterSize.Width / 2;
						break;
					case FlyoutPlacementMode.Left:
						horizontalOffset -= presenterSize.Width;
						verticalOffset -= presenterSize.Height / 2;
						break;
					case FlyoutPlacementMode.Right:
						verticalOffset -= presenterSize.Height / 2;
						break;
					case FlyoutPlacementMode.TopEdgeAlignedLeft:
					case FlyoutPlacementMode.RightEdgeAlignedBottom:
						verticalOffset -= presenterSize.Height;
						break;
					case FlyoutPlacementMode.TopEdgeAlignedRight:
					case FlyoutPlacementMode.LeftEdgeAlignedBottom:
						horizontalOffset -= presenterSize.Width;
						verticalOffset -= presenterSize.Height;
						break;
					case FlyoutPlacementMode.BottomEdgeAlignedLeft:
					case FlyoutPlacementMode.RightEdgeAlignedTop:
						// Nothing changes in this case - we want the point to be the top-left corner of the flyout,
						// which it already is.
						break;
					case FlyoutPlacementMode.BottomEdgeAlignedRight:
					case FlyoutPlacementMode.LeftEdgeAlignedTop:
						horizontalOffset -= presenterSize.Width;
						break;
				}
			}

			if (isRightToLeft && !m_isPositionedForDateTimePicker)
			{
				// Uno: WinUI positions a right-to-left popup by its top-right corner, so the offset computed above (with the placement
				// not mirrored) is the presenter's right edge there. Uno works in left-to-right window coordinates, so convert it to the
				// left edge. A menu thus opens towards the left of its point.
				horizontalOffset -= presenterSize.Width;
			}

			preferTopPlacement = (m_inputDeviceTypeUsedToOpen == InputDeviceType.Touch) && isMenuFlyout;
			//bool useHandednessPlacement = (m_inputDeviceTypeUsedToOpen == DirectUI.InputDeviceType.Pen) && isMenuFlyout;
			//var useHandednessPlacement = false; // Uno TODO

			if (preferTopPlacement)
			{
				verticalOffset -= presenterSize.Height;
			}

			// Uno TODO: support ExclusionRect
			//// If the desired placement of the flyout is inside the exclusion area, we'll shift it in the direction of the placement direction
			//// so that it no longer is inside that area.
			//if (!RectUtil.AreDisjoint(m_exclusionRect, { (float)(horizontalOffset), (float)(verticalOffset), presenterSize.Width, presenterSize.Height }))
			//{
			//	FlyoutBase.MajorPlacementMode majorPlacementMode = preferTopPlacement
			//		? FlyoutBase.MajorPlacementMode.Top
			//		: GetMajorPlacementFromPlacement(placementMode);

			//	switch (majorPlacementMode)
			//	{
			//		case FlyoutBase.MajorPlacementMode.Top:
			//			verticalOffset = m_exclusionRect.Y - presenterSize.Height;
			//			break;
			//		case FlyoutBase.MajorPlacementMode.Bottom:
			//			verticalOffset = m_exclusionRect.Y + m_exclusionRect.Height;
			//			break;
			//		case FlyoutBase.MajorPlacementMode.Left:
			//			horizontalOffset = m_exclusionRect.X - presenterSize.Width;
			//			break;
			//		case FlyoutBase.MajorPlacementMode.Right:
			//			horizontalOffset = m_exclusionRect.X + m_exclusionRect.Width;
			//			break;
			//	}
			//}

			//bool isRTL = (flowDirection == xaml.FlowDirection_RightToLeft);
			//bool shiftLeftForRightHandedness = useHandednessPlacement && (IsRightHandedHandedness() != isRTL);
			//if (shiftLeftForRightHandedness)
			//{
			//	if (!isRTL)
			//	{
			//		horizontalOffset -= presenterSize.Width;
			//	}
			//	else
			//	{
			//		horizontalOffset += presenterSize.Width;
			//	}
			//}

			// Get the current presenter max width/height
			maxWidth = (GetPresenter() as Control).MaxWidth;
			maxHeight = (GetPresenter() as Control).MaxHeight;

			// Uno TODO: windowed popup mode
			//// Set the target position to the out of Xaml window if it is a windowed Popup.
			//// Set the target position to the inner Xaml window position if it isn't.
			//if (IsWindowedPopup())
			//{
			//	wf.Point targetPoint = { (FLOAT)(horizontalOffset), (FLOAT)(verticalOffset) };
			//	wf.Rect availableMonitorRect = default;

			//	// Calculate the available monitor bounds to set the target position within the monitor bounds
			//	(DXamlCore.GetCurrent().CalculateAvailableMonitorRect(m_tpPopup as Popup, targetPoint, &availableMonitorRect));

			//	// Set the max width and height with the available monitor bounds
			//	(m_tpPresenter as Control.put_MaxWidth(
			//		double.IsNaN(maxWidth) ? availableMonitorRect.Width : Math.Min(maxWidth, availableMonitorRect.Width)));
			//	(m_tpPresenter as Control.put_MaxHeight(
			//		double.IsNaN(maxHeight) ? availableMonitorRect.Height : Math.Min(maxHeight, availableMonitorRect.Height)));

			//	// Adjust the target position if the current target is out of the monitor bounds
			//	if (flowDirection == FlowDirection.LeftToRight)
			//	{
			//		if (targetPoint.X + presenterSize.Width > (availableMonitorRect.X + availableMonitorRect.Width))
			//		{
			//			// Update the target horizontal position if the target is out of the available monitor.
			//			// If the presenter width is greater than the current target left point from the screen,
			//			// the menu target left position is set to the begin of the screen position.
			//			horizontalOffset -= Math.Min(
			//				presenterSize.Width,
			//				Math.Max(0, targetPoint.X - availableMonitorRect.X));
			//		}
			//	}
			//	else
			//	{
			//		if (targetPoint.X - availableMonitorRect.X < presenterSize.Width)
			//		{
			//			// Update the target horizontal position if the target is outside the available monitor
			//			// if the presenter width is greater than the current target right point from the screen,
			//			// the menu target left position is set to the end of the screen position.
			//			horizontalOffset += Math.Min(
			//				presenterSize.Width,
			//				Math.Max(0, availableMonitorRect.Width - targetPoint.X + availableMonitorRect.X));
			//		}
			//	}

			//	// If we couldn't actually fit to the left, flip back to show right.
			//	if (shiftLeftForRightHandedness)
			//	{
			//		if (!isRTL && targetPoint.X < availableMonitorRect.X)
			//		{
			//			horizontalOffset += presenterSize.Width;
			//			targetPoint.X += presenterSize.Width;
			//		}
			//		else if (isRTL && targetPoint.X + presenterSize.Width >= availableMonitorRect.Width)
			//		{
			//			horizontalOffset -= presenterSize.Width;
			//			targetPoint.X -= presenterSize.Width;
			//		}
			//	}

			//	if (preferTopPlacement && targetPoint.Y < availableMonitorRect.Y)
			//	{
			//		verticalOffset += presenterSize.Height;
			//		targetPoint.Y += presenterSize.Height;

			//		// Nudge down if necessary to avoid the exclusion rect
			//		if (!RectUtil.AreDisjoint(m_exclusionRect, { (float)(horizontalOffset), (float)(verticalOffset), presenterSize.Width, presenterSize.Height }))
			//         {
			//			verticalOffset = m_exclusionRect.Y + m_exclusionRect.Height;
			//		}
			//	}

			//	if (targetPoint.Y + presenterSize.Height > (availableMonitorRect.Y + availableMonitorRect.Height))
			//	{
			//		// Update the target vertical position if the target is out of the available monitor.
			//		// If the presenter height is greater than the current target top point from the screen,
			//		// the menu target top position is set to the begin of the screen position.
			//		if (verticalOffset > 0)
			//		{
			//			verticalOffset = verticalOffset - Math.Min(
			//				presenterSize.Height,
			//				Math.Max(0, targetPoint.Y - availableMonitorRect.Y));
			//		}
			//		else // if it spans two monitors, make it start at the second.
			//		{
			//			verticalOffset = 0;
			//		}
			//	}
			//	(m_tpPopup.HorizontalOffset = horizontalOffset);
			//	(m_tpPopup.VerticalOffset = verticalOffset);
			//}
			//else
			{
				// Uno TODO: currently the Flyout layout calculations are done from the popup panel's ArrangeOverride(), which is too late to be setting MaxWidth/MaxHeight.
				//// Set the max width and height with the available windows bounds
				//(m_tpPresenter as Control.put_MaxWidth(
				//	double.IsNaN(maxWidth) ? availableWindowRect.Width : Math.Min(maxWidth, availableWindowRect.Width)));
				//(m_tpPresenter as Control.put_MaxHeight(
				//	double.IsNaN(maxHeight) ? availableWindowRect.Height : Math.Min(maxHeight, availableWindowRect.Height)));

				// Adjust the target position if the current target is out of the Xaml window bounds
				if (horizontalOffset + presenterSize.Width > availableWindowRect.X + availableWindowRect.Width)
				{
					if (m_isPositionedAtPoint)
					{
						// Update the target horizontal position if the target is out of the available rect
						horizontalOffset -= Math.Min(presenterSize.Width, horizontalOffset);
					}
					else
					{
						// Used for date and time picker flyouts
						horizontalOffset = availableWindowRect.X + availableWindowRect.Width - presenterSize.Width;
					}
				}
				else if (isRightToLeft && horizontalOffset < availableWindowRect.X)
				{
					if (m_isPositionedAtPoint)
					{
						// Like WinUI's non-windowed branch, only right-to-left opens towards the other side of the point when the
						// presenter doesn't fit on its left. Left-to-right is clamped below.
						horizontalOffset += Math.Min(presenterSize.Width, availableWindowRect.X + availableWindowRect.Width - (horizontalOffset + presenterSize.Width));
					}
				}

				horizontalOffset = Math.Max(availableWindowRect.X, horizontalOffset);

				// If opening up would cause the flyout to get clipped, we fall back to opening down:
				if (preferTopPlacement && verticalOffset < availableWindowRect.Y)
				{
					verticalOffset += presenterSize.Height;

					//// Nudge down if necessary to avoid the exclusion rect
					//if (!RectUtil.AreDisjoint(m_exclusionRect, { (float)(horizontalOffset), (float)(verticalOffset), presenterSize.Width, presenterSize.Height }))
					//       {
					//	verticalOffset = m_exclusionRect.Y + m_exclusionRect.Height;
					//}
				}

				if (verticalOffset + presenterSize.Height > availableWindowRect.Y + availableWindowRect.Height)
				{
					// Update the target vertical position if the target is out of the available rect
					if (m_isPositionedAtPoint)
					{
						verticalOffset -= Math.Min(presenterSize.Height, verticalOffset);
					}
					else
					{
						verticalOffset = availableWindowRect.Y + availableWindowRect.Height - presenterSize.Height;
					}
				}

				verticalOffset = Math.Max(availableWindowRect.Y, verticalOffset);
				// Uno TODO: scrap PlacementPopupPanel and rely on setting Popup.HOffset/VOffset
				//m_tpPopup.HorizontalOffset = horizontalOffset;
				//m_tpPopup.VerticalOffset = verticalOffset;
			}

			// Uno TODO: WinUI first restores the original placement when the presenter is still off-screen after accounting for the exclusion rect.
			// That step is only meaningful with ExclusionRect, which isn't supported yet.
			// Now we'll nudge the popup into view, as long as it fits in the available area
			if (presenterSize.Width <= availableWindowRect.Width)
			{
				// Uno: unlike WinUI, the offset is the left edge in right-to-left too.
				if (horizontalOffset < availableWindowRect.X)
				{
					horizontalOffset = availableWindowRect.X;
				}
				else if (horizontalOffset + presenterSize.Width > availableWindowRect.X + availableWindowRect.Width)
				{
					horizontalOffset = availableWindowRect.X + availableWindowRect.Width - presenterSize.Width;
				}
			}

			if (presenterSize.Height <= availableWindowRect.Height)
			{
				if (verticalOffset < availableWindowRect.Y)
				{
					verticalOffset = availableWindowRect.Y;
				}
				else if (verticalOffset + presenterSize.Height > availableWindowRect.Y + availableWindowRect.Height)
				{
					verticalOffset = availableWindowRect.Y + availableWindowRect.Height - presenterSize.Height;
				}
			}

			presenterRect.X = horizontalOffset;
			presenterRect.Y = verticalOffset;
			presenterRect.Width = presenterSize.Width;
			presenterRect.Height = presenterSize.Height;

			return presenterRect;
		}

		internal static PreferredJustification GetJustificationFromPlacementMode(PopupPlacementMode placement, bool fullPlacementRequested)
		{
			if (fullPlacementRequested)
			{
				return PreferredJustification.Center;
			}

			switch (placement)
			{
				case PopupPlacementMode.Top:
				case PopupPlacementMode.Bottom:
				case PopupPlacementMode.Left:
				case PopupPlacementMode.Right:
					return PreferredJustification.Center;
				case PopupPlacementMode.TopEdgeAlignedLeft:
				case PopupPlacementMode.BottomEdgeAlignedLeft:
					return PreferredJustification.Left;
				case PopupPlacementMode.TopEdgeAlignedRight:
				case PopupPlacementMode.BottomEdgeAlignedRight:
					return PreferredJustification.Right;
				case PopupPlacementMode.LeftEdgeAlignedTop:
				case PopupPlacementMode.RightEdgeAlignedTop:
					return PreferredJustification.Top;
				case PopupPlacementMode.LeftEdgeAlignedBottom:
				case PopupPlacementMode.RightEdgeAlignedBottom:
					return PreferredJustification.Bottom;
				default:
					if (typeof(FlyoutBase).Log().IsEnabled(LogLevel.Error))
					{
						typeof(FlyoutBase).Log().LogError("Unsupported PopupPlacementMode");
					}
					return PreferredJustification.Center;
			}
		}

		internal static MajorPlacementMode GetMajorPlacementFromPlacement(PopupPlacementMode placement, bool fullPlacementRequested)
		{
			if (fullPlacementRequested)
			{
				return MajorPlacementMode.Full;
			}

			switch (placement)
			{
				case PopupPlacementMode.Top:
				case PopupPlacementMode.TopEdgeAlignedLeft:
				case PopupPlacementMode.TopEdgeAlignedRight:
					return MajorPlacementMode.Top;
				case PopupPlacementMode.Bottom:
				case PopupPlacementMode.BottomEdgeAlignedLeft:
				case PopupPlacementMode.BottomEdgeAlignedRight:
					return MajorPlacementMode.Bottom;
				case PopupPlacementMode.Left:
				case PopupPlacementMode.LeftEdgeAlignedTop:
				case PopupPlacementMode.LeftEdgeAlignedBottom:
					return MajorPlacementMode.Left;
				case PopupPlacementMode.Right:
				case PopupPlacementMode.RightEdgeAlignedTop:
				case PopupPlacementMode.RightEdgeAlignedBottom:
					return MajorPlacementMode.Right;
				default:
					if (typeof(FlyoutBase).Log().IsEnabled(LogLevel.Error))
					{
						typeof(FlyoutBase).Log().LogError("Unsupported PopupPlacementMode");
					}
					return MajorPlacementMode.Full;
			}
		}
	}
}
