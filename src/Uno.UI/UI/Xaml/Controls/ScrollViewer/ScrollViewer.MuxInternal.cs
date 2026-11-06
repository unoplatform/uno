#nullable enable

using System;
using DirectUI;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Uno.Disposables;
using Uno.UI.DataBinding;
using Uno.UI.Xaml.Controls;
using Uno.UI.Xaml.Core;
using Uno.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace Microsoft.UI.Xaml.Controls
{
	partial class ScrollViewer
	{
		private IDisposable? _directManipulationHandlerSubscription;

		// MUX Reference ScrollViewer_Partial.cpp, IsContentScrollable, tag winui3/release/2.5.1
		// Determine if content can be scrolled.
		// It can, if for either dimension scrolling is enabled AND content size is greater than size of viewport.
		internal void IsContentScrollable(
			bool ignoreScrollMode,
			bool ignoreScrollBarVisibility,
			out bool isContentHorizontallyScrollable,
			out bool isContentVerticallyScrollable)
		{
			isContentHorizontallyScrollable = false;
			isContentVerticallyScrollable = false;

			if (IsEnabled)
			{
				// TODO Uno: no IScrollInfo, the viewport and extent always come from the ScrollViewer itself.
				// TODO Uno: GetEffective*ScrollMode is not ported, Auto counts as enabled.
				double minOffset = 0.0;

				var horizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
				var verticalScrollBarVisibility = ScrollBarVisibility.Disabled;

				if (!ignoreScrollBarVisibility)
				{
					horizontalScrollBarVisibility = HorizontalScrollBarVisibility;
					verticalScrollBarVisibility = VerticalScrollBarVisibility;
				}

				if ((ignoreScrollMode || VerticalScrollMode != ScrollMode.Disabled) &&
					(ignoreScrollBarVisibility || verticalScrollBarVisibility != ScrollBarVisibility.Disabled) &&
					(ExtentHeight - minOffset) > ViewportHeight)
				{
					isContentVerticallyScrollable = true;
				}

				if ((ignoreScrollMode || HorizontalScrollMode != ScrollMode.Disabled) &&
					(ignoreScrollBarVisibility || horizontalScrollBarVisibility != ScrollBarVisibility.Disabled) &&
					(ExtentWidth - minOffset) > ViewportWidth)
				{
					isContentHorizontallyScrollable = true;
				}
			}
		}

		private bool m_isPointerLeftButtonPressed;

		internal bool m_templatedParentHandlesMouseButton;

		// MUX Reference ScrollViewer_Partial.h, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// A value indicating whether the ScrollViewer should ignore any input that would be used by a SemanticZoom to navigate between views.
		internal bool m_ignoreSemanticZoomNavigationInput;

		// MUX Reference ScrollViewer_Partial.h, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// A value indicating whether the ScrollViewer should ignore any input whatsoever (so that it does not conflict with the sezo animation).
		internal bool m_inSemanticZoomAnimation;

		// MUX Reference ScrollViewer_Partial.h, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Used by internal controls to apply a pseudo-LayoutTransform
		// to the ScrollViewer.Content element.
		// This layout size is treated by the ScrollContentPresenter as the desiredsize of its child.
		private Size m_layoutSize;

#if !HAS_UNO
		// TODO Uno: Only used by the DirectManipulation zoom boundaries override, which is not available in Uno.
		private float m_overridingMinZoomFactor;
		private float m_overridingMaxZoomFactor;
#endif

		// Allow to set focus on ScrollViewer itself. For example, Flyout inner ScrollViewer.
		internal bool m_isFocusableOnFlyoutScrollViewer;

		// Indicates whether ScrollViewer should ignore mouse wheel scroll events (not zoom).
		internal bool ArePointerWheelEventsIgnored { get; set; }
		// Uno drives touch scrolling, its inertia and snapping from the presenter rather than through DirectManipulation.
		internal bool IsInManipulation => IsInDirectManipulation || m_isInConstantVelocityPan || (_presenter as ScrollContentPresenter)?.IsInMotion == true;

		/// <summary>
		/// Gets or set whether the <see cref="ScrollViewer"/> will allow scrolling outside of the ScrollViewer's Child bound.
		/// </summary>
		///
		private bool _forceChangeToCurrentView;
		internal bool ForceChangeToCurrentView
		{
			get => _forceChangeToCurrentView;
			set
			{
				_forceChangeToCurrentView = value;

#if __SKIA__
				if (_presenter != null)
				{
					_presenter.ForceChangeToCurrentView = value;
				}
#endif
			}
		}
		internal bool IsInDirectManipulation { get; }
		internal bool TemplatedParentHandlesScrolling { get; set; }
		internal Func<AutomationPeer>? AutomationPeerFactoryIndex { get; set; }

		internal bool BringIntoViewport(Rect bounds,
			bool skipDuringTouchContact,
			bool skipAnimationWhileRunning,
			bool animate)
		{
			return ChangeView(bounds.X, bounds.Y, null, !animate);
		}

		internal void SetDirectManipulationStateChangeHandler(IDirectManipulationStateChangeHandler? handler)
		{
			_directManipulationHandlerSubscription?.Dispose();

			if (handler is null)
			{
				return;
			}

			var weakHandler = WeakReferencePool.RentWeakReference(this, handler);
			UpdatesMode = ScrollViewerUpdatesMode.Synchronous;
			ViewChanged += OnViewChanged;
			_directManipulationHandlerSubscription = Disposable.Create(() =>
			{
				ViewChanged -= OnViewChanged;
				WeakReferencePool.ReturnWeakReference(this, weakHandler);
			});

			void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
			{
				if (args.IsIntermediate)
				{
					return;
				}

				if (weakHandler.Target is IDirectManipulationStateChangeHandler h)
				{
					h.NotifyStateChange(DMManipulationState.DMManipulationCompleted, default, default, default, default, default, default, default, default);
				}
			}
		}

		// MUX Reference ScrollViewer_Partial.h, tag winui3/release/2.7.2, commit 1b5b1a0cc
		internal Size GetLayoutSize() => m_layoutSize;

		// MUX Reference ScrollViewer_Partial.cpp, line 1802, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Scrolls the content within the ScrollViewer to the specified
		// horizontal offset position.
		internal void ScrollToHorizontalOffsetInternal(double offset)
		{
#if HAS_UNO
			// TODO Uno: HandleHorizontalScroll is an empty stub in Uno; ChangeView without animation is the equivalent of a ThumbPosition scroll.
			ChangeView(offset, null, null, disableAnimation: true);
#else
			HandleHorizontalScroll(ScrollEventType.ThumbPosition, offset);
#endif
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 1832, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Scrolls the content within the ScrollViewer to the specified vertical
		// offset position.
		internal void ScrollToVerticalOffsetInternal(double offset)
		{
#if HAS_UNO
			// TODO Uno: HandleVerticalScroll is an empty stub in Uno; ChangeView without animation is the equivalent of a ThumbPosition scroll.
			ChangeView(null, offset, null, disableAnimation: true);
#else
			HandleVerticalScroll(ScrollEventType.ThumbPosition, offset);
#endif
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 5606, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Gets the horizontal extent in pixels even for logical scrolling scenarios.
		internal double ComputePixelExtentWidth(
			bool ignoreZoomFactor,
			object? pProvider /* IManipulationDataProvider */)
		{
			double pValue;

#if !HAS_UNO
			// TODO Uno: IManipulationDataProvider is not available in Uno.
			if (pProvider is not null)
			{
				pProvider.ComputePixelExtent(ignoreZoomFactor, out pValue);
			}
			else
#endif
			{
				pValue = ExtentWidth;
				if (ignoreZoomFactor && _presenter is not null)
				{
#if HAS_UNO
					// TODO Uno: ScrollContentPresenter.GetLastZoomFactorApplied is not available; ZoomFactor reflects the presenter's zoom factor.
					pValue /= ZoomFactor;
#else
					pValue /= _presenter.GetLastZoomFactorApplied();
#endif
				}
			}

			return pValue;
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 5633, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Gets the horizontal extent in pixels even for logical scrolling scenarios.
		// Overload that attempts to determine the potential inner horizontal IManipulationDataProvider.
		internal double ComputePixelExtentWidth()
		{
			object? spProvider = null;

#if !HAS_UNO
			// TODO Uno: IManipulationDataProvider is not available in Uno.
			GetInnerManipulationDataProvider(true /*isForHorizontalOrientation*/, out spProvider);
#endif

			return ComputePixelExtentWidth(false /*ignoreZoomFactor*/, spProvider);
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 5651, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Gets the vertical extent in pixels even for logical scrolling scenarios.
		internal double ComputePixelExtentHeight(
			bool ignoreZoomFactor,
			object? pProvider /* IManipulationDataProvider */)
		{
			double pValue;

#if !HAS_UNO
			// TODO Uno: IManipulationDataProvider is not available in Uno.
			if (pProvider is not null)
			{
				pProvider.ComputePixelExtent(ignoreZoomFactor, out pValue);
			}
			else
#endif
			{
				pValue = ExtentHeight;
				if (ignoreZoomFactor && _presenter is not null)
				{
#if HAS_UNO
					// TODO Uno: ScrollContentPresenter.GetLastZoomFactorApplied is not available; ZoomFactor reflects the presenter's zoom factor.
					pValue /= ZoomFactor;
#else
					pValue /= _presenter.GetLastZoomFactorApplied();
#endif
				}
			}

			return pValue;
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 5678, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Gets the vertical extent in pixels even for logical scrolling scenarios.
		// Overload that attempts to determine the potential inner vertical IManipulationDataProvider.
		internal double ComputePixelExtentHeight()
		{
			object? spProvider = null;

#if !HAS_UNO
			// TODO Uno: IManipulationDataProvider is not available in Uno.
			GetInnerManipulationDataProvider(false /*isForHorizontalOrientation*/, out spProvider);
#endif

			return ComputePixelExtentHeight(false /*ignoreZoomFactor*/, spProvider);
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 5696, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Gets the viewport width in pixels even for logical scrolling scenarios.
		// When isProviderSet is True, the provided pProvider param is valid even when NULL.
		internal double ComputePixelViewportWidth(
			object? pProvider /* IManipulationDataProvider */,
			bool isProviderSet)
		{
			object? spProviderLocal = pProvider;
			double viewportWidth = 0.0;

#if !HAS_UNO
			// TODO Uno: IManipulationDataProvider is not available in Uno.
			if (spProviderLocal is null && !isProviderSet)
			{
				GetInnerManipulationDataProvider(true /*isForHorizontalOrientation*/, out spProviderLocal);
			}
#endif

			if (spProviderLocal is FrameworkElement spFE)
			{
				viewportWidth = spFE.ActualWidth;
			}
			else
			{
				viewportWidth = ViewportWidth;
				if (viewportWidth == DoubleUtil.PositiveInfinity && _presenter is not null)
				{
					// Since IScrollInfo reports an infinite horizontal viewport, fallback to using the
					// m_trElementScrollContentPresenter's width
					viewportWidth = _presenter.ActualWidth;
				}
			}

			return viewportWidth;
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 5739, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Gets the viewport height in pixels even for logical scrolling scenarios.
		// When isProviderSet is True, the provided pProvider param is valid even when NULL.
		internal double ComputePixelViewportHeight(
			object? pProvider /* IManipulationDataProvider */,
			bool isProviderSet)
		{
			double viewportHeight = 0.0;
			object? spProviderLocal = pProvider;

#if !HAS_UNO
			// TODO Uno: IManipulationDataProvider is not available in Uno.
			if (spProviderLocal is null && !isProviderSet)
			{
				GetInnerManipulationDataProvider(false /*isForHorizontalOrientation*/, out spProviderLocal);
			}
#endif

			if (spProviderLocal is FrameworkElement spFE)
			{
				viewportHeight = spFE.ActualHeight;
			}
			else
			{
				viewportHeight = ViewportHeight;
				if (viewportHeight == DoubleUtil.PositiveInfinity && _presenter is not null)
				{
					// Since IScrollInfo reports an infinite vertical viewport, fallback to using the
					// m_trElementScrollContentPresenter's height
					viewportHeight = _presenter.ActualHeight;
				}
			}

			return viewportHeight;
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 6518, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Called internally to update the zoom factor property without batching the ViewChanged notifications.
		// Returns whether the zoom factor changed (pZoomChanged).
		internal bool ZoomToFactorInternal(
			float value,
			bool delayAndFlushViewChanged)
		{
			float minZoomFactor = 0.0f;
			float maxZoomFactor = 0.0f;
			float zoomFactor = 0.0f;
			bool zoomChanged = false;

#if !HAS_UNO
			// TODO Uno: The batching of ViewChanged notifications (DelayViewChanged/FlushViewChanged) is not available in Uno.
			if (delayAndFlushViewChanged)
			{
				DelayViewChanged();
			}
#endif

			zoomFactor = ZoomFactor;

			if (value != zoomFactor)
			{
				minZoomFactor = MinZoomFactor;
				maxZoomFactor = MaxZoomFactor;

				// Value gets put into the [MinZoomFactor, MaxZoomFactor] range,
				// in accordance to what ScrollToHorizontalOffset does for instance.
				if (value < minZoomFactor)
				{
					value = minZoomFactor;
				}
				else if (value > maxZoomFactor)
				{
					value = maxZoomFactor;
				}

				if (value != zoomFactor)
				{
#if HAS_UNO
					// TODO Uno: ZoomFactor has no setter and there is no DirectManipulation in Uno; ChangeView applies the zoom
					// factor through the ScrollContentPresenter, which keeps it at 1 while ZoomMode is Disabled (unlike WinUI,
					// where a programmatic zoom factor change is applied whatever the ZoomMode).
					zoomChanged = ChangeView(null, null, value, disableAnimation: true);
#else
					if (m_isDirectManipulationZoomFactorChange || !IsInDirectManipulation() || m_currentZoomMode != ZoomMode.Disabled)
					{
						// Zoom factor change is triggered by DManip feedback,
						// or occurs outside a DManip operation,
						// or is a programmatic zoom factor change request that needs to cancel DManip,
						put_ZoomFactor(value);
						zoomChanged = true;
					}
					else
					{
						// Zoom factor change is programmatic, during a DManip operation
						var result = ChangeViewInternal(
							null  /*pHorizontalOffset*/,
							null  /*pVerticalOffset*/,
							value,
							null  /*pOldZoomFactor*/,
							false /*forceChangeToCurrentView*/,
							false /*adjustWithMandatorySnapPoints*/,
							false /*skipDuringTouchContact*/,
							false /*skipAnimationWhileRunning*/,
							true  /*disableAnimation*/,
							true  /*applyAsManip*/,
							false /*transformIsInertiaEnd*/,
							false /*isForMakeVisible*/);

						if (result)
						{
							zoomChanged = true;
							if (!m_isTargetZoomFactorValid || m_targetZoomFactor != value)
							{
								// Raise the ViewChanging event with the new target zoom factor. This will set m_isTargetZoomFactorValid to True and
								// m_targetZoomFactor to value, allowing m_targetZoomFactor to be used in any potential imminent call to ChangeViewInternal.
								NotifyZoomFactorChanging(value);
							}
						}
					}
#endif
				}
			}

#if !HAS_UNO
			if (delayAndFlushViewChanged)
			{
				FlushViewChanged();
			}
#endif

			return zoomChanged;
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 8802, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Temporary workaround for DManip bug 799346
		// Called by internal controls to override the MinZoomFactor or MaxZoomFactor value
		internal void SetDirectManipulationOverridingZoomBoundaries()
		{
#if !HAS_UNO
			// TODO Uno: DirectManipulation (m_hManipulationHandler, ManipulationHandler_GetPrimaryContentTransform,
			// OnPrimaryContentAffectingPropertyChanged) is not available in Uno.
			float translationX = 0.0f;
			float translationY = 0.0f;
			float uncompressedZoomFactor = 1.0f;
			float zoomFactorX = 1.0f;
			float zoomFactorY = 1.0f;
			float minZoomFactor = 1.0f;
			float maxZoomFactor = 1.0f;

			if (m_hManipulationHandler)
			{
				var spContentUIElement = GetContentUIElement();
				if (spContentUIElement is not null)
				{
					CoreImports.ManipulationHandler_GetPrimaryContentTransform(
						m_hManipulationHandler,
						spContentUIElement,
						false /*fForBringIntoViewport*/,
						out translationX,
						out translationY,
						out uncompressedZoomFactor,
						out zoomFactorX,
						out zoomFactorY);

					minZoomFactor = MinZoomFactor;
					maxZoomFactor = MaxZoomFactor;

					if (uncompressedZoomFactor < minZoomFactor)
					{
						m_overridingMinZoomFactor = Math.Max(ScrollViewerMinimumZoomFactor, uncompressedZoomFactor - ScrollViewerZoomRoundingTolerance);
						m_overridingMaxZoomFactor = 0.0f;
					}
					else if (uncompressedZoomFactor > maxZoomFactor)
					{
						m_overridingMinZoomFactor = 0.0f;
						m_overridingMaxZoomFactor = uncompressedZoomFactor + ScrollViewerZoomRoundingTolerance;
					}
					else
					{
						m_overridingMinZoomFactor = 0.0f;
						m_overridingMaxZoomFactor = 0.0f;
					}

					OnPrimaryContentAffectingPropertyChanged(
						false /*boundsChanged*/,
						false /*horizontalAlignmentChanged*/,
						false /*verticalAlignmentChanged*/,
						true  /*zoomFactorBoundaryChanged*/);
				}
			}
#endif
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 8873, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Temporary workaround for DManip bug 799346
		// Called by internal controls to undo the overriding of the MinZoomFactor or MaxZoomFactor value
		internal void ResetDirectManipulationOverridingZoomBoundaries()
		{
#if !HAS_UNO
			// TODO Uno: The DirectManipulation zoom boundaries override is not available in Uno.
			m_overridingMinZoomFactor = 0.0f;
			m_overridingMaxZoomFactor = 0.0f;
#endif
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 8889, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Called by internal controls to apply a pseudo-LayoutTransform
		// to the ScrollViewer.Content element.
		// That transform is a scale transform with identical X and Y factors: layoutScale.
		// That layout scale is treated by the ScrollContentPresenter like the DM ZoomFactor.
		// The scale center is always the left/top corner.
		internal void SetLayoutSize(
			Size layoutSize)
		{
			if (layoutSize.Width != m_layoutSize.Width || layoutSize.Height != m_layoutSize.Height)
			{
				double viewport = 0;
				Size availableSize = new Size(0.0f, 0.0f);

				m_layoutSize = layoutSize;

				if (_presenter is not null)
				{
					// TODO Uno: The ScrollContentPresenter does not consume GetLayoutSize() (WinUI uses it in
					// ScrollContentPresenter::MeasureOverride and CanUseActualWidthAsExtent/CanUseActualHeightAsExtent),
					// so the extent is not stretched to the layout size.
					_presenter.InvalidateMeasure();

					viewport = ComputePixelViewportWidth(null /*pProvider*/, false /*isProviderSet*/);
					availableSize.Width = (float)viewport;
					viewport = ComputePixelViewportHeight(null /*pProvider*/, false /*isProviderSet*/);
					availableSize.Height = (float)viewport;
					_presenter.Measure(availableSize);
				}
			}
		}

		// MUX Reference ScrollViewer_Partial.cpp, line 8955, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// Register this instance as being under control of a semantic zoom.
		internal void RegisterAsSemanticZoomHost()
		{
			m_ignoreSemanticZoomNavigationInput = true;

			if (_presenter is not null)
			{
				_presenter.RegisterAsSemanticZoomPresenter();
			}
		}

		// MUX Reference ScrollViewer_Partial.cpp, lines 51-55, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// These keycodes are undefined in the VirtualKey enum, so define them here.
		// - (on number row)
		private const VirtualKey SCROLLVIEWER_KEYCODE_MINUS = (VirtualKey)189;
		// = (on number row)
		private const VirtualKey SCROLLVIEWER_KEYCODE_EQUALS = (VirtualKey)187;

		// MUX Reference ScrollViewer_Partial.cpp, line 14460, tag winui3/release/2.7.2, commit 1b5b1a0cc
		//-------------------------------------------------------------------------
		//
		//  Function:   ScrollViewer::GetKeyboardMessageZoomAction
		//
		//  Synopsis:
		//    Obtains the zoom action (if any) DM will attempt if given the provided key combination.
		//
		//-------------------------------------------------------------------------
		internal static ZoomDirection GetKeyboardMessageZoomAction(
			VirtualKeyModifiers keyModifiers,
			VirtualKey key)
		{
			ZoomDirection messageZoomDirection = ZoomDirection.ZoomDirection_None;

			// Filter out the shift key, we are not sensitive to it.
			// This is the design for now, will be reviewed for RC.
			keyModifiers &= ~VirtualKeyModifiers.Shift;

			if (keyModifiers == VirtualKeyModifiers.Control)
			{
				if (key == VirtualKey.Subtract
					|| key == SCROLLVIEWER_KEYCODE_MINUS)
				{
					messageZoomDirection = ZoomDirection.ZoomDirection_Out;
				}
				else if (key == VirtualKey.Add
					|| key == SCROLLVIEWER_KEYCODE_EQUALS)
				{
					messageZoomDirection = ZoomDirection.ZoomDirection_In;
				}
			}

			return messageZoomDirection;
		}

		protected override void OnPointerPressed(PointerRoutedEventArgs pArgs)
		{
			// If our templated parent is handling mouse button, we should not take
			// focus away.  They're handling it, not us.
			if (m_templatedParentHandlesMouseButton)
			{
				return;
			}

			var spPointerPoint = pArgs.GetCurrentPoint(this);
			var spPointerProperties = spPointerPoint.Properties;
			m_isPointerLeftButtonPressed = spPointerProperties.IsLeftButtonPressed;

			// Don't handle PointerPressed event to raise up
		}

		protected override void OnPointerReleased(PointerRoutedEventArgs args)
		{
			base.OnPointerReleased(args);
			var handled = args.Handled;
			if (handled)
			{
				return;
			}

			if (m_isPointerLeftButtonPressed)
			{
				//GestureModes gestureFollowing = GestureModes.None;

				// Reset the pointer left button pressed state
				m_isPointerLeftButtonPressed = false;

				//var gestureFollowing = args.GestureFollowing;

				//if (gestureFollowing == GestureModes.RightTapped)
				//{
				//	// Schedule the focus change for OnRightTappedUnhandled.
				//	m_shouldFocusOnRightTapUnhandled = true;
				//}
				//else
				{
					bool isFocusedOnLightDismissPopupOfFlyout = false;

					// Set focus on the Flyout inner ScrollViewer to dismiss IHM.
					if (m_isFocusableOnFlyoutScrollViewer)
					{
						isFocusedOnLightDismissPopupOfFlyout = ScrollContentControl_SetFocusOnFlyoutLightDismissPopupByPointer(this);
					}
					if (isFocusedOnLightDismissPopupOfFlyout)
					{
						args.Handled = true;
					}
					else
					{
						bool scrollViewerIsFocusAncestor = false;
						var scrollViewerIsTabStop = IsTabStop;

						if (VisualTree.GetFocusManagerForElement(this) is FocusManager focusManager)
						{
							if (focusManager.FocusedElement is DependencyObject currentFocusedElement)
							{
								scrollViewerIsFocusAncestor = this.IsAncestorOf(currentFocusedElement);
							}
						}

						if (!scrollViewerIsTabStop && scrollViewerIsFocusAncestor)
						{
							// Do not take focus when:
							// - ScrollViewer.IsTabStop is False and
							// - Currently focused element is within this ScrollViewer.
							// In that case, leave the focus as is by marking this event handled.
							args.Handled = true;
						}
						else
						{
							// Focus now.
							// Set focus to the ScrollViewer to capture key input for scrolling
							var focused = Focus(FocusState.Pointer);
							args.Handled = focused;
						}
					}
				}
			}
		}

		private static bool ScrollContentControl_SetFocusOnFlyoutLightDismissPopupByPointer(UIElement pScrollContentControl)
		{
			PopupRoot? pPopupRoot = null;
			Popup? pPopup = null;

			if (pScrollContentControl.GetRootOfPopupSubTree() is not null)
			{
				pPopupRoot = VisualTree.GetPopupRootForElement(pScrollContentControl);
				if (pPopupRoot is not null)
				{
					pPopup = pPopupRoot.GetTopmostPopup(PopupRoot.PopupFilter.LightDismissOnly);
					// Uno-specific: We don't yet have GetSavedFocusState()
					if (pPopup is not null && FocusSelection.ShouldUpdateFocus(pPopup.Child, pPopup.FocusState/*.GetSavedFocusState()*/) && pPopup.IsForFlyout)
					{
						bool wasFocusUpdated = pPopup.Focus(FocusState.Pointer, false /*animateIfBringIntoView*/);
						return wasFocusUpdated;
					}
				}
			}

			return false;
		}
	}

	// MUX Reference IScrollOwner.h, tag winui3/release/2.7.2, commit 1b5b1a0cc
	// Represents the zoom action that will be generated by an input event.
	// Used to selectively ignore pure inertia zoom related input events to allow zoom chaining
	// (which DM unfortunately doesn't implement with pure inertia manipulations - i.e., Ctrl-+,
	// as opposed to non-inertia manipulations which are chained for us).
	internal enum ZoomDirection
	{
		ZoomDirection_None,
		ZoomDirection_In,
		ZoomDirection_Out,
	}

	internal interface IDirectManipulationStateChangeHandler
	{
		// zCumulativeFactor: if the zoom factor was 1.5 at the beginning of the manipulation,
		// and the current zoom factor is 3.0, then zCumulativeFactor is 2.0.
		// xCenter/yCenter: these coordinates are in relation to the top/left corner of the
		// manipulated element. They might be negative if the ScrollViewer content is smaller
		// than the viewport.
		void NotifyStateChange(
			DMManipulationState state,
			float xCumulativeTranslation,
			float yCumulativeTranslation,
			float zCumulativeFactor,
			float xCenter,
			float yCenter,
			bool isInertial,
			bool isTouchConfigurationActivated,
			bool isBringIntoViewportConfigurationActivated);
	}
}
