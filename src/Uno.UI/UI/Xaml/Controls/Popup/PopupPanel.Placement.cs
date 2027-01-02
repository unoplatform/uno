#nullable enable

using System;
using System.Collections.Generic;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using Uno.UI;
using Uno.Foundation.Logging;
using System.Linq;
using WinUICoreServices = Uno.UI.Xaml.Core.CoreServices;

using WindowSizeChangedEventArgs = Microsoft.UI.Xaml.WindowSizeChangedEventArgs;
using XamlWindow = Microsoft.UI.Xaml.Window;

namespace Microsoft.UI.Xaml.Controls.Primitives;

partial class PopupPanel
{
	// This is a base popup panel to calculate the placement near an anchor control.
	// This class exists mostly to reuse the same logic between a Flyout and a ToolTip.
	// This class should eventually be removed, and Uno should match WinUI's approach, where Flyout sets Popup.HorizontalOffset and VerticalOffset
	// as well as Width and Height on FlyoutPresenter when it opens, and then allows the popup layouting to do its job.

	private static readonly Dictionary<FlyoutBase.MajorPlacementMode, Memory<FlyoutBase.MajorPlacementMode>> PlacementsToTry =
		new Dictionary<FlyoutBase.MajorPlacementMode, Memory<FlyoutBase.MajorPlacementMode>>()
		{
			 {FlyoutBase.MajorPlacementMode.Top, new []
			 {
				 FlyoutBase.MajorPlacementMode.Top,
				 FlyoutBase.MajorPlacementMode.Bottom,
				 FlyoutBase.MajorPlacementMode.Left,
				 FlyoutBase.MajorPlacementMode.Right,
				 FlyoutBase.MajorPlacementMode.Top // use preferred choice if no others fit
			 }},
			 {FlyoutBase.MajorPlacementMode.Bottom, new []
			 {
				 FlyoutBase.MajorPlacementMode.Bottom,
				 FlyoutBase.MajorPlacementMode.Top,
				 FlyoutBase.MajorPlacementMode.Left,
				 FlyoutBase.MajorPlacementMode.Right,
				 FlyoutBase.MajorPlacementMode.Bottom // use preferred choice if no others fit
			 }},
			 {FlyoutBase.MajorPlacementMode.Left, new []
			 {
				 FlyoutBase.MajorPlacementMode.Left,
				 FlyoutBase.MajorPlacementMode.Right,
				 FlyoutBase.MajorPlacementMode.Top,
				 FlyoutBase.MajorPlacementMode.Bottom,
				 FlyoutBase.MajorPlacementMode.Left // use preferred choice if no others fit
			 }},
			 {FlyoutBase.MajorPlacementMode.Right, new []
			 {
				 FlyoutBase.MajorPlacementMode.Right,
				 FlyoutBase.MajorPlacementMode.Left,
				 FlyoutBase.MajorPlacementMode.Top,
				 FlyoutBase.MajorPlacementMode.Bottom,
				 FlyoutBase.MajorPlacementMode.Right // use preferred choice if no others fit
			 }},
		};

	/// <summary>
	/// This value is an arbitrary value for the placement of
	/// a popup below its anchor.
	/// TODO: To be removed in favor of HorizontalOffset and VerticalOffset.
	/// </summary>
	protected virtual int PopupPlacementTargetMargin => 0;

	private void XamlRootChanged(object sender, XamlRootChangedEventArgs e)
		=> InvalidateMeasure();

	// TODO: Use this whenever popup placement is Auto
	protected virtual PopupPlacementMode DefaultPopupPlacement { get; }

	protected virtual bool FullPlacementRequested { get; }

	internal virtual FlyoutBase? Flyout => null;

	// Like WinUI's Popup, a popup keeps the side it was first placed on while it follows its PlacementTarget.
	private FlyoutBase.MajorPlacementMode? _calculatedPlacement;

	internal void ResetCalculatedPlacement() => _calculatedPlacement = null;

	private Size PlacementArrangeOverride(Popup popup, Size finalSize)
	{
		foreach (var child in Children)
		{
			var placementSize = Flyout?.GetPresenterPlacementSize(child.DesiredSize) ?? child.DesiredSize;
			var rect = CalculatePopupPlacement(popup, child, placementSize);

			if (Flyout?.IsTargetPositionSet ?? false)
			{
				rect = Flyout.UpdateTargetPosition(GetAvailableWindowRect(popup), placementSize, rect);
			}
			else
			{
				Flyout?.OnPresenterPlaced(placementSize, new Size(rect.Width, rect.Height), child.DesiredSize);
			}

			child.Arrange(rect);
		}

		return finalSize;
	}

	private Rect GetAnchorRect(Popup popup)
	{
		return popup.PlacementTarget.GetBoundsRectRelativeTo(this);
	}

	private Rect CalculatePopupPlacement(Popup popup, UIElement child, Size childDesiredSize)
	{
		var maxSize = new Size(double.PositiveInfinity, double.PositiveInfinity);
		var minSize = default(Size);
		if (child is FrameworkElement fe)
		{
			maxSize = fe.GetMaxSize();// UWP takes FlyoutPresenter's MaxHeight and MaxWidth into consideration, but ignores Height and Width
			minSize = new Size(fe.MinWidth, fe.MinHeight);
		}

		return CalculatePopupPlacement(popup, childDesiredSize, maxSize, minSize);
	}

	protected virtual Rect CalculatePopupPlacement(Popup popup, Size childDesiredSize, Size maxSize, Size minSize)
	{
		var anchorRect = GetAnchorRect(popup);

		var visibleBounds = GetAvailableWindowRect(popup);

		// Make sure the desiredSize fits in the panel
		childDesiredSize.Width = Math.Min(childDesiredSize.Width, visibleBounds.Width);
		childDesiredSize.Height = Math.Min(childDesiredSize.Height, visibleBounds.Height);

		// Try all placements...
		var preferredPlacement = FlyoutBase.GetMajorPlacementFromPlacement(popup.DesiredPlacement, FullPlacementRequested);
		var placementsToTry = PlacementsToTry.TryGetValue(preferredPlacement, out var p)
			? p
			: new[] { preferredPlacement };

		// Flyouts compute their placement themselves, both here and in WinUI.
		var keepsPlacement = Flyout is null;
		if (keepsPlacement && _calculatedPlacement is { } calculated)
		{
			// Each list starts with its own placement.
			placementsToTry = PlacementsToTry.TryGetValue(calculated, out var c) ? c.Slice(0, 1) : new[] { calculated };
		}

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().LogDebug($"Calculating actual placement for preferredPlacement={preferredPlacement} with justification={FlyoutBase.GetJustificationFromPlacementMode(popup.DesiredPlacement, FullPlacementRequested)} from PopupPlacement={popup.DesiredPlacement}, for childDesiredSize={childDesiredSize}, maxSize={maxSize}, minSize={minSize} in visibleBounds={visibleBounds}");
		}

		var halfAnchorWidth = anchorRect.Width / 2;
		var halfAnchorHeight = anchorRect.Height / 2;
		var halfChildWidth = childDesiredSize.Width / 2;
		var halfChildHeight = childDesiredSize.Height / 2;

		// Like WinUI's TestAgainstLimitsAndPlace, the flyout is kept within the available area: a target beyond it
		// (e.g. behind the input pane) gets the flyout placed against that area's edge.
		var anchorTop = Math.Min(anchorRect.Top, visibleBounds.Bottom);
		var anchorBottom = Math.Max(anchorRect.Bottom, visibleBounds.Top);
		var anchorLeft = Math.Min(anchorRect.Left, visibleBounds.Right);
		var anchorRight = Math.Max(anchorRect.Right, visibleBounds.Left);

		var finalRect = default(Rect);
		var placementFits = false;
		var actualPlacement = preferredPlacement;

		for (var i = 0; i < placementsToTry.Length; i++)
		{
			var placement = placementsToTry.Span[i];
			actualPlacement = placement;

			Point finalPosition;

			switch (placement)
			{
				case FlyoutBase.MajorPlacementMode.Top:
					finalPosition = new Point(
						x: anchorRect.Left + halfAnchorWidth - halfChildWidth + popup.HorizontalOffset,
						y: anchorTop - PopupPlacementTargetMargin - childDesiredSize.Height + popup.VerticalOffset);
					break;
				case FlyoutBase.MajorPlacementMode.Bottom:
					finalPosition = new Point(
						x: anchorRect.Left + halfAnchorWidth - halfChildWidth + popup.HorizontalOffset,
						y: anchorBottom + PopupPlacementTargetMargin + popup.VerticalOffset);
					break;
				case FlyoutBase.MajorPlacementMode.Left:
					finalPosition = new Point(
						x: anchorLeft - PopupPlacementTargetMargin - childDesiredSize.Width + popup.HorizontalOffset,
						y: anchorRect.Top + halfAnchorHeight - halfChildHeight + popup.VerticalOffset);
					break;
				case FlyoutBase.MajorPlacementMode.Right:
					finalPosition = new Point(
						x: anchorRight + PopupPlacementTargetMargin + popup.HorizontalOffset,
						y: anchorRect.Top + halfAnchorHeight - halfChildHeight + popup.VerticalOffset);
					break;
				case FlyoutBase.MajorPlacementMode.Full:
					if (FeatureConfiguration.Popup.ConstrainByVisibleBounds)
					{
						childDesiredSize = visibleBounds.Size;
					}
					else
					{
						// When ConstrainByVisibleBounds is false, we let the flyout to occupy the entire area available,
						// as dictated by the root skia-canvas. This extends into the status bar, and bottom bar if present.
#if __SKIA__
						childDesiredSize = m_unclippedDesiredSize;
#else
						childDesiredSize = DesiredSize;
#endif
					}

					if (Flyout is not null)
					{
						var fullRect = GetFullFlyoutRect(childDesiredSize, visibleBounds, maxSize);
						childDesiredSize = fullRect.Size;
						finalPosition = new Point(fullRect.X, fullRect.Y);
						break;
					}

					finalPosition = new Point(
#if __SKIA__
						x: FindOptimalOffset(childDesiredSize.Width, visibleBounds.X, visibleBounds.Width, (Parent as FrameworkElement)?.ActualWidth ?? ActualWidth),
						y: FindOptimalOffset(childDesiredSize.Height, visibleBounds.Y, visibleBounds.Height, (Parent as FrameworkElement)?.ActualHeight ?? ActualHeight)
#else
						x: FindOptimalOffset(childDesiredSize.Width, visibleBounds.X, visibleBounds.Width, ActualWidth),
						y: FindOptimalOffset(childDesiredSize.Height, visibleBounds.Y, visibleBounds.Height, ActualHeight)
#endif
					);

					double FindOptimalOffset(double desired, double visibleOffset, double visibleLength, double constraint)
					{
						// Center the flyout inside the first area that fits: within visible bounds, below status bar, the screen
						if (visibleLength >= desired)
						{
							return visibleOffset + (visibleLength - desired) / 2;
						}
						if (constraint - visibleOffset >= desired)
						{
							return visibleOffset + ((constraint - visibleOffset) - desired) / 2;
						}
						else
						{
							return constraint == 0 ? 0 : (constraint - desired) / 2;
						}
					}
					break;
				default: // Other unsupported placements
					finalPosition = new Point(
						x: (visibleBounds.Width - childDesiredSize.Width) / 2.0,
						y: (visibleBounds.Height - childDesiredSize.Height) / 2.0);
					break;
			}

			var justification = FlyoutBase.GetJustificationFromPlacementMode(popup.DesiredPlacement, FullPlacementRequested);

			var fits = true;
			if (!FullPlacementRequested)
			{
				if (IsPlacementModeVertical(placement))
				{
					fits = TestAndCenterAlignWithinLimits(
						anchorRect.X,
						anchorRect.Width,
						childDesiredSize.Width,
						visibleBounds.Left,
						visibleBounds.Right,
						justification,
						out var controlXPos
					);
					finalPosition.X = controlXPos;
				}
				else
				{
					fits = TestAndCenterAlignWithinLimits(
						anchorRect.Y,
						anchorRect.Height,
						childDesiredSize.Height,
						visibleBounds.Top,
						visibleBounds.Bottom,
						justification,
						out var controlYPos
					);
					finalPosition.Y = controlYPos;
				}
			}

			finalRect = new Rect(finalPosition, childDesiredSize);

			if (fits && RectHelper.Union(visibleBounds, finalRect).Equals(visibleBounds))
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug($"Accepted placement {placement} (choice {i}) with finalRect={finalRect} in visibleBounds={visibleBounds}");
				}
				placementFits = true;
				break; // this placement is acceptable
			}
		}

		if (keepsPlacement && _calculatedPlacement is null && childDesiredSize.Width > 0 && childDesiredSize.Height > 0)
		{
			_calculatedPlacement = actualPlacement;
		}

		// Like WinUI's CalculatePlacementPrivate, a flyout that fits nowhere is resized next to its target, from the preferred placement.
		// TODO Uno: Uno resizes as soon as the rect leaves the area, while WinUI's TestAgainstLimitsAndPlace only checks the room
		// between the target and the area's edge (above the target for Top), so WinUI keeps a target behind the input pane unresized.
		// A full flyout isn't: CalculatePlacementPrivate returns its area before any fallback.
		if (!placementFits
			&& preferredPlacement != FlyoutBase.MajorPlacementMode.Full
			&& Flyout is { CanResizePresenter: true }
			&& visibleBounds.Width > 0
			&& visibleBounds.Height > 0)
		{
			var resizedPlacement = preferredPlacement;
			var position = new Point(finalRect.X, finalRect.Y);
			var size = new Size(finalRect.Width, finalRect.Height);
			FlyoutBase.ResizeToFit(ref resizedPlacement, anchorRect, visibleBounds, minSize, PopupPlacementTargetMargin, ref position, ref size);
			finalRect = new Rect(position, size);

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"No placement fits: resized on the {resizedPlacement} side to finalRect={finalRect} in visibleBounds={visibleBounds}");
			}
		}

		// Like WinUI's TestAgainstLimitsAndPlace, a flyout that fits nowhere and can't be resized (CalendarDatePicker's, which opts out as in
		// WinUI) keeps its size and is kept within the available area, covering its target. Flyouts shown at a point are placed by
		// UpdateTargetPosition, and a Full placement is already centered in the area.
		// TODO Uno: the area is the window's (WinUI's CalendarDatePicker flyout is windowed), the margin isn't added after the clamp,
		// and the presenter is measured against the window, so it still overflows an area smaller than the window.
		if (!placementFits && Flyout is { AllowsPresenterResizing: false, IsTargetPositionSet: false } && preferredPlacement != FlyoutBase.MajorPlacementMode.Full)
		{
			finalRect.X = Math.Max(visibleBounds.X, Math.Min(finalRect.X, visibleBounds.Right - finalRect.Width));
			finalRect.Y = Math.Max(visibleBounds.Y, Math.Min(finalRect.Y, visibleBounds.Bottom - finalRect.Height));

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"No placement fits and the presenter can't be resized: kept at finalRect={finalRect} in visibleBounds={visibleBounds}");
			}
		}

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().LogDebug($"Calculated placement, finalRect={finalRect}");
		}

		// Ensure the popup is not positioned fully beyond visible bounds.
		// This can happen for example when the user is trying to show a flyout at
		// Window.Current.Content - which will match Top position, which would be outside
		// the visible bounds (negative Y).

		if (finalRect.Bottom < visibleBounds.Top)
		{
			finalRect = new Rect(
				finalRect.Left,
				visibleBounds.Top,
				finalRect.Width,
				finalRect.Height);
		}

		if (finalRect.Top > visibleBounds.Bottom)
		{
			finalRect = new Rect(
				finalRect.Left,
				visibleBounds.Bottom - finalRect.Height,
				finalRect.Width,
				finalRect.Height);
		}

		if (finalRect.Right < visibleBounds.Left)
		{
			finalRect = new Rect(
				visibleBounds.Left,
				finalRect.Top,
				finalRect.Width,
				finalRect.Height);
		}

		if (finalRect.Left > visibleBounds.Right)
		{
			finalRect = new Rect(
				visibleBounds.Right - finalRect.Width,
				finalRect.Top,
				finalRect.Width,
				finalRect.Height);
		}

		return finalRect;
	}

	// MUX Reference FlyoutBase_partial.cpp, tag winui3/release/2.4.0, commit e8442d07a
	// FlyoutBase::CalculateAvailableWindowRect gives a full flyout the visible bounds less the input pane (container), and
	// CalculatePlacementPrivate gives the presenter that rect, capped at its MaxWidth/MaxHeight and centered in it. It's never
	// resized next to a target (ResizeToFit).
	// Uno differs for a presenter whose maximum size reaches the window's on both axes: unless
	// FeatureConfiguration.Popup.ConstrainByVisibleBounds, it covers the window, a phone's bars included, as apps use it for a
	// full-screen surface. With the input pane up, it ends at the pane.
	private static Rect GetFullFlyoutRect(Size window, Rect container, Size maxSize)
	{
		var stretched = !FeatureConfiguration.Popup.ConstrainByVisibleBounds && maxSize.Width >= window.Width && maxSize.Height >= window.Height;
		if (stretched)
		{
			var inputPaneUp = RectHelper.Intersect(new Rect(default, window), InputPane.GetForCurrentView().OccludedRect).Height > 0;
			var bottom = inputPaneUp ? container.Bottom : window.Height;
			return new Rect(0, 0, window.Width, Math.Max(0, bottom));
		}

		var width = Math.Min(maxSize.Width, container.Width);
		var height = Math.Min(maxSize.Height, container.Height);
		return new Rect(container.X + (container.Width - width) / 2, container.Y + (container.Height - height) / 2, width, height);
	}

	// Return true if placement is along vertical axis, false otherwise.
	private static bool IsPlacementModeVertical(
		FlyoutBase.MajorPlacementMode placementMode)
	{
		// We are safe even if placementMode is Full. because the case for placementMode is Full has already been put in another if branch in function PerformPlacement.
		// if necessary, we can add another function : IsPlacementModeHorizontal
		return (placementMode == FlyoutBase.MajorPlacementMode.Top ||
				placementMode == FlyoutBase.MajorPlacementMode.Bottom);
	}

	// Align centers of anchor and control while keeping control coordinates within limits.
	private static bool TestAndCenterAlignWithinLimits(
		double anchorPos,
		double anchorSize,
		double controlSize,
		double lowLimit,
		double highLimit,
		FlyoutBase.PreferredJustification justification,
		out double controlPos
	)
	{
		bool fits = true;

		if (anchorSize == 0 && typeof(PopupPanel).Log().IsEnabled(LogLevel.Warning))
		{
			typeof(PopupPanel).Log().LogWarning($"{nameof(anchorSize)} is 0");
		}

		if (controlSize == 0 && typeof(PopupPanel).Log().IsEnabled(LogLevel.Warning))
		{
			typeof(PopupPanel).Log().LogWarning($"{nameof(controlSize)} is 0");
		}

		if ((highLimit - lowLimit) > controlSize &&
			anchorSize >= 0.0 &&
			controlSize >= 0.0)
		{

			if (justification == FlyoutBase.PreferredJustification.Center)
			{
				controlPos = anchorPos + 0.5 * (anchorSize - controlSize);
			}
			else if (justification == FlyoutBase.PreferredJustification.Top || justification == FlyoutBase.PreferredJustification.Left)
			{
				controlPos = anchorPos;
			}
			else if (justification == FlyoutBase.PreferredJustification.Bottom || justification == FlyoutBase.PreferredJustification.Right)
			{
				controlPos = anchorPos + (anchorSize - controlSize);
			}
			else
			{
				throw new InvalidOperationException("Unsupported FlyoutBase.PreferredJustification");
			}

			if (controlPos < lowLimit)
			{
				controlPos = lowLimit;
			}
			else if (controlPos + controlSize > highLimit)
			{
				controlPos = highLimit - controlSize;
			}
		}
		else
		{
			controlPos = lowLimit;
			fits = false;
		}

		return fits;
	}

	private Rect GetVisibleBounds() => XamlRoot?.VisualTree.VisibleBounds ?? default;

	// Like WinUI's FlyoutBase::PerformPlacement, a flyout is placed within the area left visible by the input pane.
	private Rect GetAvailableWindowRect(Popup popup) => Flyout is { } flyout
		? FlyoutBase.CalculateAvailableWindowRect(flyout is MenuFlyout, popup, popup.PlacementTarget, flyout.IsTargetPositionSet, default, FullPlacementRequested)
		: GetVisibleBounds();
}
