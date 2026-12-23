using Uno.UI.DataBinding;
using System;
using Windows.Foundation;
using Uno.UI;
using Uno.UI.Helpers.Boxes;
using Windows.System;

namespace Microsoft.UI.Xaml.Controls
{
	public partial class ScrollContentPresenter : ContentPresenter
	{
		public ScrollContentPresenter()
		{
			InitializePartial();
			RegisterAsScrollPort(this);

			InitializeScrollContentPresenter();
		}

		partial void InitializePartial();

		#region ScrollOwner
		private ManagedWeakReference _scroller;

		public object ScrollOwner
		{
			get => _scroller?.Target;
			set
			{
				if (_scroller is { } oldScroller)
				{
					if (oldScroller.Target is ScrollViewer oldScrollerTarget)
					{
						UnhookScrollEvents(oldScrollerTarget);
					}
					WeakReferencePool.ReturnWeakReference(this, oldScroller);
				}

				_scroller = WeakReferencePool.RentWeakReference(this, value);
				if (IsInLiveTree && value is ScrollViewer newTarget)
				{
					HookScrollEvents(newTarget);
				}
			}
		}
		#endregion

		private ScrollViewer Scroller => ScrollOwner as ScrollViewer;

		internal double TargetHorizontalOffset =>
			HorizontalOffset;

		internal double TargetVerticalOffset =>
			VerticalOffset;

		public static DependencyProperty SizesContentToTemplatedParentProperty { get; } = DependencyProperty.Register(
			nameof(SizesContentToTemplatedParent),
			typeof(bool),
			typeof(ScrollContentPresenter),
			new FrameworkPropertyMetadata(BoolBoxes.False, FrameworkPropertyMetadataOptions.AffectsMeasure));

		public bool SizesContentToTemplatedParent
		{
			get => (bool)GetValue(SizesContentToTemplatedParentProperty);
			set => SetValue(SizesContentToTemplatedParentProperty, value);
		}

		public Rect MakeVisible(UIElement visual, Rect rectangle)
		{
			// Simulate a BringIntoView request
			var args = new BringIntoViewRequestedEventArgs()
			{
				AnimationDesired = true,
				TargetRect = rectangle,
				TargetElement = visual,
				OriginalSource = visual
			};
			OnBringIntoViewRequested(args);

			return args.TargetRect;
		}

#if __SKIA__
		bool _forceChangeToCurrentView;
		internal bool ForceChangeToCurrentView
		{
			get => _forceChangeToCurrentView;
			set => _forceChangeToCurrentView = value;
		}
#endif

		private void InitializeScrollContentPresenter()
		{
			this.RegisterParentChangedCallbackStrong(this, OnParentChanged);
		}

		private void OnParentChanged(object instance, object key, DependencyObjectParentChangedEventArgs args)
		{
			// Set Content to null when we are removed from TemplatedParent. Otherwise Content.RemoveFromSuperview() may
			// be called when it is attached to a different view.
			if (args.NewParent == null)
			{
				Content = null;
			}
		}

		public double ViewportHeight => DesiredSize.Height - Margin.Top - Margin.Bottom;

		public double ViewportWidth => DesiredSize.Width - Margin.Left - Margin.Right;

		protected override Size MeasureOverride(Size availableSize)
		{
			if (Content is UIElement child)
			{
				var (minSize, maxSize) = Scroller.GetMinMax();

				var slotSize = availableSize
					.AtMost(maxSize)
					.AtLeast(minSize);

				bool sizesContentToTemplatedParent = SizesContentToTemplatedParent;

				if (ScrollOwner is ScrollViewer scrollViewer)
				{
					if (sizesContentToTemplatedParent)
					{
						slotSize = scrollViewer.ViewportMeasureSize;
					}
				}

				// when set to true, this means that we wanted to set to infinity but were blocked in doing it.
				bool childPreventsInfiniteAvailableWidth = false;
				bool childPreventsInfiniteAvailableHeight = false;

				// The decision to allow the content to overflow during measure is driven by ScrollBarVisibility,
				// not by Can[H|V]erticallyScroll. The latter is tied to ScrollMode (user-input gate) and is used by
				// the pointer-wheel and direct-manipulation paths; gating layout on it would also disable layout overflow
				// whenever ScrollMode is Disabled (e.g. PipsPager), which then traps the content inside a viewport-sized
				// layout slot and produces a LayoutClip that masks any content that scrolls in via programmatic
				// ChangeView / BringIntoView.
				var allowVerticalOverflow = ScrollOwner is not ScrollViewer verticallyOwningScrollViewer
					|| verticallyOwningScrollViewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled;
				var allowHorizontalOverflow = ScrollOwner is not ScrollViewer horizontallyOwningScrollViewer
					|| horizontallyOwningScrollViewer.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled;

				if (allowVerticalOverflow)
				{
					childPreventsInfiniteAvailableHeight = !child.WantsScrollViewerToObscureAvailableSizeBasedOnScrollBarVisibility(Orientation.Vertical);
					// An infinite available height is given to the child unless:
					// - this ScrollContentPresenter belongs to a SemanticZoom control.
					// - the child FrameworkElement blocks an infinite available height - this is the case for a ModernCollectionBasePanel that is virtualizing horizontally.
					// - this ScrollContentPresenter's SizesContentToTemplatedParent property is set to True.
					if (!m_isSemanticZoomPresenter && !sizesContentToTemplatedParent && !childPreventsInfiniteAvailableHeight)
					{
						slotSize.Height = double.PositiveInfinity;
					}
				}
				if (allowHorizontalOverflow)
				{
					childPreventsInfiniteAvailableWidth = !child.WantsScrollViewerToObscureAvailableSizeBasedOnScrollBarVisibility(Orientation.Horizontal);
					// An infinite available width is given to the child unless:
					// - this ScrollContentPresenter belongs to a SemanticZoom control.
					// - the child FrameworkElement blocks an infinite available width - this is the case for a ModernCollectionBasePanel that is virtualizing vertically.
					// - this ScrollContentPresenter's SizesContentToTemplatedParent property is set to True.
					if (!m_isSemanticZoomPresenter && !sizesContentToTemplatedParent && !childPreventsInfiniteAvailableWidth)
					{
						slotSize.Width = double.PositiveInfinity;
					}
				}

				if (child is ItemsPresenter itemsPresenter)
				{
					itemsPresenter.EvaluateAndSetNonClippingBehavior(childPreventsInfiniteAvailableWidth || childPreventsInfiniteAvailableHeight);
				}

				child.Measure(slotSize);

				var desired = child.DesiredSize;

				// Give opportunity to the the content to define the viewport size itself
				(child as ICustomScrollInfo)?.ApplyViewport(ref desired);

				// Mirror of ScrollViewer_Partial.cpp:9440 OnScrollContentPresenterMeasured.
				// When the SCP is (re-)measured and the owning ScrollViewer has anchoring active,
				// force ArrangeOverride to re-run so the anchoring offset correction fires.
				Scroller?.OnScrollContentPresenterMeasured();

				return new Size(
					Math.Min(availableSize.Width, desired.Width),
					Math.Min(availableSize.Height, desired.Height)
				);
			}

			return new Size(0, 0);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			if (Content is UIElement child)
			{
				Rect childRect = default;

				var desiredSize = child.DesiredSize;

				childRect.Width = Math.Max(finalSize.Width, desiredSize.Width);
				childRect.Height = Math.Max(finalSize.Height, desiredSize.Height);

				child.Arrange(childRect);

				// Give opportunity to the the content to define the viewport size itself
				(child as ICustomScrollInfo)?.ApplyViewport(ref finalSize);
			}

			return finalSize;
		}

		internal override bool IsViewHit()
			=> true;

#if __CROSSRUNTIME__
		// This may need to be adjusted if/when CanContentRenderOutsideBounds is implemented.
		private protected override Rect? GetClipRect(bool needsClipToSlot, Point visualOffset, Rect finalRect, Size maxSize, Thickness margin)
			=> new Rect(default, RenderSize);
#endif

		private void PointerWheelScroll(object sender, Input.PointerRoutedEventArgs e)
		{
			// Wheel input invalidates any previously-armed offset intent so the recompute step
			// in ScrollViewer.UpdateDimensionProperties does not push the offset back toward the
			// intent (which would visibly fight the user's wheel direction). Mirrors the user's
			// requirement: "mouse wheel ticks must never trigger automatic ChangeView counter-shifts".
			Scroller?.ClearOffsetIntents();

			var properties = e.GetCurrentPoint(null).Properties;

			if (Content is UIElement)
			{
				var canScrollHorizontally = CanHorizontallyScroll;
				var canScrollVertically = CanVerticallyScroll;
				var delta = IsPointerWheelReversed
					? -properties.MouseWheelDelta
					: properties.MouseWheelDelta;

				var success = false;

				if (e.KeyModifiers == VirtualKeyModifiers.Control)
				{
#if UNO_HAS_MANAGED_SCROLL_PRESENTER
					// MUX Reference ScrollViewer_Partial.cpp, OnPointerWheelChanged: Ctrl+wheel zoom input is left to a hosting SemanticZoom (m_ignoreSemanticZoomNavigationInput).
					if (Scroller?.ZoomMode == ZoomMode.Enabled && !(Scroller?.m_ignoreSemanticZoomNavigationInput ?? false))
					{
						// Calculate zoom change (positive delta = zoom in, negative = zoom out)
						// WinUI zooms toward viewport center for Ctrl+Wheel (not cursor position)
						var zoomDelta = delta > 0 ? 1.1f : 0.9f; // 10% zoom per wheel tick
						var newZoom = Math.Clamp(_zoomFactor * zoomDelta, _minZoomFactor, _maxZoomFactor);

						if (Math.Abs(newZoom - _zoomFactor) > 0.001f)
						{
							// Zoom toward viewport center - adjust offsets to keep center point fixed
							var zoomRatio = newZoom / _zoomFactor;
							var viewportCenterX = ViewportWidth / 2;
							var viewportCenterY = ViewportHeight / 2;

							// Offsets are expressed in scaled (screen) pixels, so the content point under the
							// viewport center scales with the zoom ratio: newOffset = (oldOffset + center) * zoomRatio - center
							var newHOffset = (HorizontalOffset + viewportCenterX) * zoomRatio - viewportCenterX;
							var newVOffset = (VerticalOffset + viewportCenterY) * zoomRatio - viewportCenterY;

							success = Set(
								horizontalOffset: newHOffset,
								verticalOffset: newVOffset,
								zoomFactor: newZoom,
								disableAnimation: false);
						}
					}
#endif
				}
				else if (canScrollHorizontally && (properties.IsHorizontalMouseWheel || e.KeyModifiers == VirtualKeyModifiers.Shift))
				{
					// IsHorizontalMouseWheel already carries the correct sign (positive = right). A Shift-redirected
					// vertical wheel uses the vertical convention (positive = up), so negate to get positive = right.
					var horizontalDelta = properties.IsHorizontalMouseWheel ? delta : -delta;

					// Trackpad/touchpad-style scroll events can arrive at display-refresh rate (~60/s) with precise
					// pixel-level deltas. The 1-second composition animation is NOT suitable because:
					// 1. When many events have accumulated the target far ahead of the visual, the animation's
					// first step jumps (target-visual)*0.149 pixels, causing a blank frame before items can be realized for the new position.
					// 2. VerticalOffset accumulates the target at 68px*60fps, hitting ScrollableHeight quickly and making scroll appear to stop prematurely.
					// Immediate updates (DisableAnimation:true, IsIntermediate:false) ensure that:
					// visual == logical == new position, one small per-event delta, no animation lag.
					// On iOS/macOS, all wheel events currently take this immediate path because we do not have a reliable
					// signal to distinguish touchpad/precise scrolling from discrete mouse-wheel input.
					if (OperatingSystem.IsIOS() || OperatingSystem.IsMacOS())
					{
						// Continuous trackpad scroll sends small per-frame deltas (|delta| < 120)
						// that the GetScrollWheelDelta formula (designed for discrete 120-unit notches)
						// would shrink by up to 60%, making fast scroll sluggish and LoopingSelector
						// (inline pickers) nearly unresponsive. Use delta directly as pixel offset
						// for 1:1 trackpad-to-scroll mapping. Discrete mouse wheel (|delta| >= 120)
						// still uses the standard formula for correct per-notch distance.
						var hScrollAmount = Math.Abs(horizontalDelta) < ScrollViewerDefaultMouseWheelDelta
							? (double)horizontalDelta
							: GetHorizontalScrollWheelDelta(DesiredSize, horizontalDelta);
						success = Set(
							horizontalOffset: HorizontalOffset + hScrollAmount,
							options: new(DisableAnimation: true, IsIntermediate: false));
					}
					else
					{
						success = AddWheelImpulse(GetHorizontalScrollWheelDelta(DesiredSize, horizontalDelta), 0);
					}
				}
				else if (canScrollVertically && !properties.IsHorizontalMouseWheel)
				{
					if (OperatingSystem.IsIOS() || OperatingSystem.IsMacOS())
					{
						var vScrollAmount = Math.Abs(delta) < ScrollViewerDefaultMouseWheelDelta
							? (double)(-delta)
							: GetVerticalScrollWheelDelta(DesiredSize, -delta);
						success = Set(
							verticalOffset: VerticalOffset + vScrollAmount,
							options: new(DisableAnimation: true, IsIntermediate: false));
					}
					else
					{
						success = AddWheelImpulse(0, GetVerticalScrollWheelDelta(DesiredSize, -delta));
					}
				}

				// This is not similar to what WinUI is doing, since we already differ quite a bit from
				// the way WinUI does SCP scrolling. On WinUI, ScrollViewer is the PointerWheelChanged receiver
				// and is the one that decides when to mark as handled. However, this alternative is visually
				// close (even though not identical)
				e.Handled = success;

				if (success)
				{
					// On WinUI the offset change shows the indicators, so they stay while the wheel scrolls under a still pointer.
					// MUX Reference: ScrollViewer::InvalidateScrollInfoImpl and ScrollViewer::OnPointerWheelChanged (ScrollViewer_Partial.cpp)
					Scroller?.ShowScrollIndicator(Microsoft.UI.Input.PointerDeviceType.Mouse);
				}
			}
		}

		public void SetVerticalOffset(double offset)
		{
			// Direct offset setters represent an explicit programmatic request, equivalent to
			// ScrollViewer.ChangeView. Update the Scroller's offset intent so the post-layout
			// recompute respects this value rather than chasing a stale intent left over from a
			// prior ChangeView/Set call.
			Scroller?.SetVerticalOffsetIntent(offset);
			Set(verticalOffset: offset, disableAnimation: true);
		}

		public void SetHorizontalOffset(double offset)
		{
			Scroller?.SetHorizontalOffsetIntent(offset);
			Set(horizontalOffset: offset, disableAnimation: true);
		}

		// Ensure the offset we're scrolling to is valid.
		private double ValidateInputOffset(double offset, int minOffset, double maxOffset)
		{
			if (offset.IsNaN())
			{
				throw new InvalidOperationException($"Invalid scroll offset value");
			}

			return Math.Max(minOffset, Math.Min(offset, maxOffset));
		}

	}
}
