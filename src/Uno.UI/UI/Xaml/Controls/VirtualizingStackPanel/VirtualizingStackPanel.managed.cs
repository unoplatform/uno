#nullable enable

using System;
using DirectUI;
using Microsoft.UI.Xaml.Controls.Primitives;
using Uno.UI.Xaml;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

// Not a port of WinUI's OrientedVirtualizingPanel-based VirtualizingStackPanel, which needs IScrollInfo and a working
// ItemContainerGenerator. Under a Selector (e.g. the default ListBox template) Uno borrows the ItemsStackPanel stacking
// strategy instead, like CarouselPanel. Under a plain ItemsControl the panel stacks the containers that the ItemsControl
// adds, without virtualizing, as WinUI does when the panel has no scroll owner.
// TODO Uno: port the real OrientedVirtualizingPanel-based VirtualizingStackPanel, see #26974.
public partial class VirtualizingStackPanel : ModernCollectionBasePanel, IOrientedPanel
{
	public VirtualizingStackPanel()
	{
		StackingLayoutStrategy strategy = new();
		SetLayoutStrategyBase(strategy);
		strategy.SetVirtualizationDirection(Orientation.Vertical);
	}

	/// <summary>
	/// Gets or sets a value that describes the horizontal or vertical orientation of stacked content.
	/// </summary>
	[GeneratedDependencyProperty(DefaultValue = Orientation.Vertical, ChangedCallback = true, Options = FrameworkPropertyMetadataOptions.AffectsMeasure)]
	public partial Orientation Orientation { get; set; }

	private void OnOrientationChanged(Orientation oldValue, Orientation newValue)
	{
		if (oldValue == newValue)
		{
			return;
		}

		if (IsVirtualizingLayout)
		{
			CacheFirstVisibleElementBeforeOrientationChange();
		}

		Strategy.SetVirtualizationDirection(newValue);

		if (IsVirtualizingLayout)
		{
			ReevaluateGroupHeaderStrategy();
			ProcessOrientationChange();
		}
	}

	private StackingLayoutStrategy Strategy => (StackingLayoutStrategy)GetLayoutStrategy();

	/// <summary>
	/// Whether the panel generates and virtualizes the containers itself, rather than stacking those its ItemsControl adds.
	/// </summary>
	internal bool IsVirtualizingLayout => ItemsOwner is Selector;

	private protected override bool NeedsSpecialItem() => Strategy.NeedsSpecialItem();

	private protected override bool NeedsSpecialGroup() => Strategy.NeedsSpecialGroup();

	private protected override int GetSpecialItemIndex() => Strategy.GetSpecialItemIndex();

	private protected override int GetSpecialGroupIndex() => Strategy.GetSpecialGroupIndex();

	private protected override void RegisterSpecialContainerSize(int itemIndex, Size containerDesiredSize)
		=> Strategy.RegisterSpecialContainerSize(itemIndex, containerDesiredSize);

	private protected override void RegisterSpecialHeaderSize(int groupIndex, Size headerDesiredSize)
		=> Strategy.RegisterSpecialHeaderSize(groupIndex, headerDesiredSize);

	private protected override void SetGroupHeaderStrategy(GroupHeaderStrategy strategy)
		=> Strategy.SetGroupHeaderStrategy(strategy);

	private protected override float GetAverageHeaderSize() => Strategy.GetAverageHeaderSize();

	private protected override float GetAverageContainerSize() => Strategy.GetAverageContainerSize();

	Orientation IOrientedPanel.LogicalOrientation => Orientation;

	Orientation IOrientedPanel.PhysicalOrientation => Orientation;

	internal override Orientation? PhysicalOrientation => Orientation;

	protected override Size MeasureOverride(Size availableSize)
		=> IsVirtualizingLayout ? base.MeasureOverride(availableSize) : MeasureStack(availableSize);

	protected override Size ArrangeOverride(Size finalSize)
		=> IsVirtualizingLayout ? base.ArrangeOverride(finalSize) : ArrangeStack(finalSize);

	private Size MeasureStack(Size availableSize)
	{
		var isHorizontal = Orientation == Orientation.Horizontal;
		var childAvailableSize = isHorizontal
			? new Size(double.PositiveInfinity, availableSize.Height)
			: new Size(availableSize.Width, double.PositiveInfinity);

		double stacked = 0, across = 0;
		foreach (var child in Children)
		{
			child.Measure(childAvailableSize);
			var desired = child.DesiredSize;
			stacked += isHorizontal ? desired.Width : desired.Height;
			across = Math.Max(across, isHorizontal ? desired.Height : desired.Width);
		}

		return isHorizontal ? new Size(stacked, across) : new Size(across, stacked);
	}

	private Size ArrangeStack(Size finalSize)
	{
		var isHorizontal = Orientation == Orientation.Horizontal;

		double offset = 0;
		foreach (var child in Children)
		{
			var desired = child.DesiredSize;
			child.Arrange(isHorizontal
				? new Rect(offset, 0, desired.Width, Math.Max(finalSize.Height, desired.Height))
				: new Rect(0, offset, Math.Max(finalSize.Width, desired.Width), desired.Height));
			offset += isHorizontal ? desired.Width : desired.Height;
		}

		return finalSize;
	}
}
