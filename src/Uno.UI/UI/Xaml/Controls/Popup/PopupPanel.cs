using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using DirectUI;

using Uno.Extensions;
using Uno.UI;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Uno.UI.DataBinding;
using Uno.Foundation.Logging;
using Microsoft.UI.Xaml.Input;
using Uno.Helpers;
using Uno.UI.Xaml.Core;

namespace Microsoft.UI.Xaml.Controls.Primitives;

internal partial class PopupPanel : Panel
{
	public Popup Popup { get; }

	public PopupPanel(Popup popup)
	{
		Popup = popup ?? throw new ArgumentNullException(nameof(popup));
		Visibility = Visibility.Collapsed;
		PointerPressed += OnPointerPressed;
	}

	// WinUI parents Popup.Child directly to the PopupRoot. Here this panel is the PopupRoot's child, so it takes the
	// child's place in the inheritance chain: while the popup is open, values come from the Popup and go on to the child.
	internal override DependencyObject GetLogicalParentNoRef() => Popup;

	private protected override bool OnlyForwardsInheritedValues => true;

	protected override AutomationPeer OnCreateAutomationPeer()
		=> Popup?.GetAutomationPeer() ?? base.OnCreateAutomationPeer();

	protected Size _lastMeasuredSize;

	private Matrix3x2 _lastAnchorTransform;
	private Size _lastAnchorSize;

	private void GetAnchor(out Matrix3x2 transform, out Size size)
	{
		UIElement anchor = Popup.PlacementTarget ?? (UIElement)Popup;
		transform = GetTransform(anchor, null);
		size = anchor.RenderSize;
	}

	/// <summary>
	/// Re-arranges the child if the popup (or its placement target) moved or resized since the last check,
	/// which an ancestor scrolling or re-flowing does without invalidating this panel.
	/// </summary>
	/// <remarks>
	/// The anchor is recorded here rather than in ArrangeOverride, which subclasses replace
	/// (ContentDialogPopupPanel): like WinUI's cached offsets, a re-arrange that doesn't move it ends the loop.
	/// </remarks>
	internal void InvalidateArrangeIfAnchorMoved()
	{
		if (Visibility == Visibility.Collapsed)
		{
			return;
		}

		GetAnchor(out var transform, out var size);
		if (!AreClose(transform, _lastAnchorTransform) || !AreSizesClose(size, _lastAnchorSize))
		{
			_lastAnchorTransform = transform;
			_lastAnchorSize = size;
			InvalidateArrange();
		}

		static bool AreClose(Matrix3x2 a, Matrix3x2 b)
			=> DoubleUtil.AreClose(a.M11, b.M11) && DoubleUtil.AreClose(a.M12, b.M12)
			&& DoubleUtil.AreClose(a.M21, b.M21) && DoubleUtil.AreClose(a.M22, b.M22)
			&& DoubleUtil.AreClose(a.M31, b.M31) && DoubleUtil.AreClose(a.M32, b.M32);

		static bool AreSizesClose(Size a, Size b)
			=> DoubleUtil.AreClose(a.Width, b.Width) && DoubleUtil.AreClose(a.Height, b.Height);
	}

	/// <summary>
	/// The size the open popup's child is measured with.
	/// </summary>
	private protected virtual Size GetChildMeasureSize(Size availableSize) => availableSize;

	protected override Size MeasureOverride(Size availableSize)
	{
		// Usually this check is achieved by the parent, but as this Panel
		// is injected at the root (it's a subView of the Window), we make sure
		// to enforce it here.
		var isOpen = Visibility != Visibility.Collapsed;
		if (!isOpen)
		{
			availableSize = default; // 0,0
		}

		var child = this.GetChildren().FirstOrDefault();
		if (child == null)
		{
			return availableSize;
		}

		if (!isOpen || Popup.CustomLayouter == null)
		{
			_lastMeasuredSize = MeasureElement(child, isOpen ? GetChildMeasureSize(availableSize) : availableSize);
		}
		else
		{
			Rect visibleBounds = XamlRoot?.VisualTree.VisibleBounds ?? default;
			visibleBounds.Width = Math.Min(availableSize.Width, visibleBounds.Width);
			visibleBounds.Height = Math.Min(availableSize.Height, visibleBounds.Height);

			_lastMeasuredSize = Popup.CustomLayouter.Measure(availableSize, visibleBounds.Size);
		}

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().LogDebug($"Measured PopupPanel #={GetHashCode()} ({(Popup.CustomLayouter == null ? "" : "**using custom layouter**")}) DC={Popup.DataContext} child={child} offset={Popup.HorizontalOffset},{Popup.VerticalOffset} availableSize={availableSize} measured={_lastMeasuredSize}");
		}

		// Note that we return the availableSize and not the _lastMeasuredSize. This is because this
		// Panel always take the whole screen for the dismiss layer, but it's content will not.
		return availableSize;
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		// Note: Here finalSize is expected to be the be the size of the window

		var size = _lastMeasuredSize;

		// Usually this check is achieved by the parent, but as this Panel
		// is injected at the root (it's a subView of the Window), we make sure
		// to enforce it here.
		var isOpen = Visibility != Visibility.Collapsed;
		if (!isOpen)
		{
			size = finalSize = default;
		}

		var child = this.GetChildren().FirstOrDefault();
		if (child == null)
		{
			return finalSize;
		}

		if (!isOpen)
		{
			ArrangeElement(child, default);

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"Arranged PopupPanel #={GetHashCode()} **closed** DC={Popup.DataContext} child={child} finalSize={finalSize}");
			}
		}
		else if (Popup.CustomLayouter == null)
		{
			// Gets the location of the popup (or its Anchor) in the VisualTree, so we will align Top/Left with it
			// Note: we do not prevent overflow of the popup on any side as UWP does not!
			//		 (And actually it also lets the view appear out of the window ...)
			Point anchorLocation = default;
			if (Popup.PlacementTarget is { } anchor)
			{
				anchorLocation = anchor.TransformToVisual(this).TransformPoint(default);
			}
			else
			{
				anchorLocation = Popup.TransformToVisual(null).TransformPoint(default);
			}

			var finalFrame = new Rect(
				anchorLocation.X + (float)Popup.HorizontalOffset,
				anchorLocation.Y + (float)Popup.VerticalOffset,
				size.Width,
				size.Height);

			// TODO: For now, the layouting logic for managed DatePickerFlyout or TimePickerFlyout does not correctly work
			// against the placement target approach.
			var isFlyoutManagedDatePicker =
				(Popup.AssociatedFlyout is DatePickerFlyout || Popup.AssociatedFlyout is TimePickerFlyout)
				;

			if ((!isFlyoutManagedDatePicker
				 || !MathHelpers.DoesRectContainRect(GetVisibleBounds(), finalFrame) // if the finalFrame spills out of the window, always use PlacementArrangeOverride
				) && Popup.PlacementTarget is not null
			   )
			{
				return PlacementArrangeOverride(Popup, finalSize);
			}

			ArrangeElement(child, finalFrame);

			// Temporary workaround to avoid layout cycle on iOS. This block was added specifically for a bug on Android's
			// MenuFlyout so, for now, we restrict to to only Android
			// This can be re-evaluated and removed after https://github.com/unoplatform/uno/pull/18261 merges
			var updatedFinalFrame = new Rect(
				anchorLocation.X + (float)Popup.HorizontalOffset,
				anchorLocation.Y + (float)Popup.VerticalOffset,
				size.Width,
				size.Height);

			if (updatedFinalFrame != finalFrame)
			{
				// Workraround:
				// The HorizontalOffset is updated to the correct value in CascadingMenuHelper.OnPresenterSizeChanged
				// This update appears to be happening *during* ArrangeElement which was already passed wrong finalFrame.
				// We re-arrange with the new updated finalFrame.
				// Note: This might be a lifecycle issue, so this workaround needs to be revised in the future and deleted if possible.
				// See MenuFlyoutSubItem_Placement sample.
				ArrangeElement(child, updatedFinalFrame);
			}

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"Arranged PopupPanel #={GetHashCode()} DC={Popup.DataContext} child={child} popupLocation={anchorLocation} offset={Popup.HorizontalOffset},{Popup.VerticalOffset} finalSize={finalSize} childFrame={finalFrame}");
			}
		}
		else
		{
			// Defer to the popup owner the responsibility to place the popup (e.g. ComboBox)

			Rect visibleBounds = XamlRoot?.VisualTree.VisibleBounds ?? default;

			visibleBounds.Width = Math.Min(finalSize.Width, visibleBounds.Width);
			visibleBounds.Height = Math.Min(finalSize.Height, visibleBounds.Height);

			Popup.CustomLayouter.Arrange(
				finalSize,
				visibleBounds,
				_lastMeasuredSize
			);

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"Arranged PopupPanel #={GetHashCode()} **using custom layouter** DC={Popup.DataContext} child={child} finalSize={finalSize}");
			}
		}

		return finalSize;
	}

	private protected override void OnLoaded()
	{
		base.OnLoaded();

		this.XamlRoot.Changed += XamlRootChanged;
	}

	private protected override void OnUnloaded()
	{
		base.OnUnloaded();

		if (XamlRoot is { } xamlRoot)
		{
			xamlRoot.Changed -= XamlRootChanged;
		}
	}

	// TODO: pointer handling should really go on PopupRoot. For now it's easier to put here because PopupRoot doesn't track open popups, and also we
	// need to support native popups on Android that don't use PopupRoot.
	private void OnPointerPressed(object sender, PointerRoutedEventArgs args)
	{
		// Make sure we are the original source.  We do not want to handle PointerPressed on the Popup itself.
		if (args.OriginalSource == this && Popup is { } popup)
		{
			// CommandBars in WinUI don't rely on IsLightDismissEnabled, instead there's IsSticky.
			// Instead of handling it here, CommandBar should handle it using an LTE (look at the comment
			// in AppBar.SetupOverlayState) but we don't have the logic implemented in Uno yet, so we
			// rely on this workaround to close CommandBar's popup.
			if (popup.GetTemplatedParent() is CommandBar cb)
			{
				cb.TryDismissInlineAppBarInternal();
			}
			// The check is here because ContentDialogPopupPanel returns true for IsViewHit() even though light-dismiss is always
			// disabled for ContentDialogs.
			else if (popup.IsLightDismissEnabled)
			{
				OnPointerPressedDismissed(args);
				ClosePopup(popup);
			}
			args.Handled = true;
		}
	}

	private protected virtual void OnPointerPressedDismissed(PointerRoutedEventArgs args) { }

	private static void ClosePopup(Popup popup)
	{
		// Give the popup an opportunity to cancel closing.
		var cancel = false;
		popup.OnClosing(ref cancel);
		if (!cancel)
		{
			popup.IsOpen = false;
		}
	}

	internal override bool IsViewHit()
	{
		// CommandBars in WinUI don't rely on IsLightDismissEnabled, instead there's IsSticky.
		// Instead of handling it here, CommandBar should handle it using an LTE (look at the comment
		// in AppBar.SetupOverlayState) but we don't have the logic implemented in Uno yet, so we
		// rely on this workaround to close CommandBar's popup.
		if (Popup?.GetTemplatedParent() is CommandBar { IsSticky: false } and not CommandBarFlyoutCommandBar)
		{
			return true;
		}

		return Popup?.IsLightDismissEnabled ?? false;
	}
}
