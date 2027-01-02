#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using Combinatorial.MSTest;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_ListViewBase_ItemsSource
{
	private const int LongCount = 300;
	private const double ItemLength = 40;
	private const double ViewportLength = 300;
	private const double ScrolledOffset = 1500;

	public enum Host
	{
		ListView,
		ListViewWithHeader,
		ListViewHorizontal,
		ItemsControlStackPanel,
		ItemsRepeater,
	}

	public enum Change
	{
		// ItemsSource set to another collection.
		NewSourceLong,
		NewSourceShort,
		// ItemsSource set to null, then to another collection, in the same tick.
		NullThenNewSource,
		// The same collection raises Reset, with the same items or with other ones.
		ResetSameItems,
		ResetOtherItems,
		// ObservableCollection.Clear (a Reset) followed by new items.
		ClearAndAdd,
		// One item replaced in place (Replace), above the viewport.
		ReplaceItem,
	}

	public enum ListCase
	{
		// Reset after the first visible item was removed; the items after it are still there.
		ResetFirstVisibleRemoved,
		// Reset with the same items, where the first visible item is null.
		ResetNullFirstVisible,
		// With a header taller than the viewport: Reset after an item below the viewport was removed.
		TallHeaderResetItemBelowViewRemoved,
		// With a header: Reset after the third item on screen was removed.
		HeaderResetThirdVisibleRemoved,
		// With a header: Reset after every item on screen was removed.
		HeaderResetVisibleItemsRemoved,
		// Two Resets with the same items before the next layout pass.
		TwoResetsSameTick,
		// A new ItemsSource while the list is collapsed.
		NewSourceWhileCollapsed,
	}

	private enum Expected
	{
		Top,
		Kept,
		Clamped,
	}

	[TestMethod]
	[CombinatorialData]
	public async Task When_Items_Change_While_Scrolled(Host host, Change change)
	{
		var source = new ResettableList(Enumerable.Range(0, LongCount).Select(i => $"A{i}"));
		var sut = CreateSut(host, source);

		await UITestHelper.Load(sut.Root);

		var scrollViewer = sut.ScrollViewer;
		scrollViewer.Should().NotBeNull();

		await ScrollTo(sut, ScrolledOffset);
		var before = GetOffset(sut);
		before.Should().BeApproximately(ScrolledOffset, 1, $"the list must be scrolled down before the change (scrollable={GetScrollable(sut):F1})");

		switch (change)
		{
			case Change.NewSourceLong:
				SetItemsSource(sut, new ResettableList(Enumerable.Range(0, LongCount).Select(i => $"B{i}")));
				break;
			case Change.NewSourceShort:
				SetItemsSource(sut, new ResettableList(Enumerable.Range(0, 3).Select(i => $"C{i}")));
				break;
			case Change.NullThenNewSource:
				SetItemsSource(sut, null);
				SetItemsSource(sut, new ResettableList(Enumerable.Range(0, LongCount).Select(i => $"B{i}")));
				break;
			case Change.ResetSameItems:
				source.RaiseReset();
				break;
			case Change.ResetOtherItems:
				source.ReplaceAllAndReset(Enumerable.Range(0, LongCount).Select(i => $"B{i}"));
				break;
			case Change.ClearAndAdd:
				source.Clear();
				foreach (var item in Enumerable.Range(0, LongCount).Select(i => $"B{i}"))
				{
					source.Add(item);
				}
				break;
			case Change.ReplaceItem:
				source[2] = "R2";
				break;
		}

		await WaitForStableOffset(sut);

		var after = GetOffset(sut);
		var scrollable = GetScrollable(sut);
		var expected = GetExpected(host, change);
		var diagnostics = $"host={host}, change={change}, before={before:F1}, after={after:F1}, scrollable={scrollable:F1}, expected={expected}";

		switch (expected)
		{
			case Expected.Top:
				after.Should().BeApproximately(0, 1, diagnostics);
				var first = GetElement(sut, 0);
				first.Should().NotBeNull("the first item must be realized at the top. " + diagnostics);
				var firstStart = GetStartInViewport(sut, first!);
				firstStart.Should().BeInRange(-1, ViewportLength - 1, "the first item must be in view. " + diagnostics);
				break;
			case Expected.Kept:
				after.Should().BeApproximately(before, 1, diagnostics);
				break;
			case Expected.Clamped:
				after.Should().BeApproximately(scrollable, 1, diagnostics);
				break;
		}
	}

	// Measured on native WinUI:
	// - ResetFirstVisibleRemoved, ResetNullFirstVisible: WinUI keeps the first item still there (A38) where it was on
	//   screen (ModernCollectionBasePanel::OnCollectionReset); Uno keeps the offset. Either way A38 stays on screen.
	// - TallHeaderResetItemBelowViewRemoved, TwoResetsSameTick: the offset is kept.
	// - HeaderResetThirdVisibleRemoved: the first item on screen is still there, so the offset is kept (WinUI by source).
	// - HeaderResetVisibleItemsRemoved: nothing on screen is left, so the view goes back to the top.
	// - NewSourceWhileCollapsed: back to the top, as for any new ItemsSource.
	[TestMethod]
	[CombinatorialData]
	public async Task When_ListView_Changes_While_Scrolled(ListCase listCase)
	{
		var headerLength = listCase switch
		{
			ListCase.TallHeaderResetItemBelowViewRemoved => 500,
			ListCase.HeaderResetThirdVisibleRemoved or ListCase.HeaderResetVisibleItemsRemoved => 100,
			_ => 0,
		};
		var source = new ResettableList(Enumerable.Range(0, LongCount).Select(i => listCase == ListCase.ResetNullFirstVisible && i == 37 ? null : $"A{i}"));
		var list = new ListView
		{
			Width = 200,
			Height = ViewportLength,
			ItemTemplate = (DataTemplate)XamlReader.Load("""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Height="40"><TextBlock Text="{Binding}" /></Border>
				</DataTemplate>
				"""),
			ItemContainerStyle = CreateContainerStyle(typeof(ListViewItem)),
			ItemsSource = source,
			Header = headerLength > 0 ? new Border { Height = headerLength } : null,
		};

		await UITestHelper.Load(list);
		var sut = new Sut(Host.ListView, list, list, null);

		// No header: items 37 to 44 are on screen (37 from 1480 to 1520). Tall header: items 2 to 9.
		// 100 high header: items 35 to 42 (35 from 1500 to 1540 with the header).
		var offset = headerLength == 500 ? 600 : ScrolledOffset;
		await ScrollTo(sut, offset);
		var before = GetOffset(sut);
		before.Should().BeApproximately(offset, 1, "the list must be scrolled down before the change");

		switch (listCase)
		{
			case ListCase.ResetFirstVisibleRemoved:
				source.RemoveSilently(37, 1);
				source.RaiseReset();
				break;
			case ListCase.ResetNullFirstVisible:
				source.RaiseReset();
				break;
			case ListCase.TallHeaderResetItemBelowViewRemoved:
				source.RemoveSilently(15, 1);
				source.RaiseReset();
				break;
			case ListCase.HeaderResetThirdVisibleRemoved:
				source.RemoveSilently(37, 1);
				source.RaiseReset();
				break;
			case ListCase.HeaderResetVisibleItemsRemoved:
				source.RemoveSilently(35, 8);
				source.RaiseReset();
				break;
			case ListCase.TwoResetsSameTick:
				source.RaiseReset();
				source.RaiseReset();
				break;
			case ListCase.NewSourceWhileCollapsed:
				list.Visibility = Visibility.Collapsed;
				await TestServices.WindowHelper.WaitForIdle();
				list.ItemsSource = new ResettableList(Enumerable.Range(0, LongCount).Select(i => $"B{i}"));
				list.Visibility = Visibility.Visible;
				break;
		}

		await WaitForStableOffset(sut);

		var after = GetOffset(sut);
		var diagnostics = $"case={listCase}, before={before:F1}, after={after:F1}";

		switch (listCase)
		{
			case ListCase.ResetFirstVisibleRemoved:
			case ListCase.ResetNullFirstVisible:
				after.Should().BeGreaterThan(1000, diagnostics);
				var anchor = list.ContainerFromItem("A38") as FrameworkElement;
				anchor.Should().NotBeNull("A38 must still be realized. " + diagnostics);
				GetStartInViewport(sut, anchor!).Should().BeInRange(-ItemLength + 1, ViewportLength - 1, "A38 must stay on screen. " + diagnostics);
				break;
			case ListCase.TallHeaderResetItemBelowViewRemoved:
			case ListCase.HeaderResetThirdVisibleRemoved:
			case ListCase.TwoResetsSameTick:
				after.Should().BeApproximately(before, 1, diagnostics);
				break;
			case ListCase.HeaderResetVisibleItemsRemoved:
				after.Should().BeApproximately(0, 1, diagnostics);
				break;
			case ListCase.NewSourceWhileCollapsed:
				after.Should().BeApproximately(0, 1, diagnostics);
				break;
		}
	}

	// As on native WinUI, where every row of this test passes:
	// - ModernCollectionBasePanel (ItemsStackPanel) goes to 0,0 on Refresh, which a new ItemsSource causes
	//   (ItemsControl::OnItemsSourceChanged > ClearContainers > RefreshImpl).
	// - On a Reset it keeps the first visible item that the new items still have, else it goes to 0,0
	//   (ModernCollectionBasePanel::OnCollectionReset).
	// - Other panels and ItemsRepeater don't move the offset; the ScrollViewer only coerces it into the new range.
	private static Expected GetExpected(Host host, Change change)
	{
		var isModernPanel = host is not (Host.ItemsControlStackPanel or Host.ItemsRepeater);

		if (isModernPanel)
		{
			return change switch
			{
				Change.NewSourceLong or Change.NewSourceShort or Change.NullThenNewSource or Change.ResetOtherItems or Change.ClearAndAdd => Expected.Top,
				_ => Expected.Kept,
			};
		}

		return change switch
		{
			Change.NewSourceShort => Expected.Clamped,
			_ => Expected.Kept,
		};
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // No injected input on native WinUI in this suite.
	[CombinatorialData]
	public async Task When_Wheel_Scrolled_And_ItemsSource_Replaced_Then_First_Items_Are_In_View(bool shortSource)
	{
		var list = new ListView
		{
			Width = 200,
			Height = ViewportLength,
			ItemsSource = Enumerable.Range(0, 100).Select(i => $"A{i}").ToList(),
			ItemTemplate = (DataTemplate)XamlReader.Load("""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Height="40"><TextBlock Text="{Binding}" /></Border>
				</DataTemplate>
				"""),
		};

		await UITestHelper.Load(list);
		var scrollViewer = list.FindVisualChildByType<ScrollViewer>();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using (var mouse = injector.GetMouse())
		{
			var bounds = list.GetAbsoluteBounds();
			mouse.MoveTo(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
			for (var i = 0; i < 100 && scrollViewer.VerticalOffset < 1000; i++)
			{
				mouse.WheelDown();
				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			}
		}

		scrollViewer.VerticalOffset.Should().BeGreaterThanOrEqualTo(1000);

		list.ItemsSource = Enumerable.Range(0, shortSource ? 3 : 100).Select(i => $"B{i}").ToList();
		await TestServices.WindowHelper.WaitForIdle();

		scrollViewer.VerticalOffset.Should().Be(0);
		var first = list.ContainerFromIndex(0) as FrameworkElement;
		first.Should().NotBeNull();
		first!.TransformToVisual(scrollViewer).TransformPoint(new Point(0, 0)).Y.Should().BeApproximately(0, 1);
	}

	private sealed record Sut(Host Host, FrameworkElement Root, ItemsControl? ItemsControl, ItemsRepeater? Repeater)
	{
		public ScrollViewer ScrollViewer => Root as ScrollViewer ?? Root.FindVisualChildByType<ScrollViewer>();

		public bool IsHorizontal => Host == Host.ListViewHorizontal;
	}

	private static Sut CreateSut(Host host, IList source)
	{
		var itemTemplate = (DataTemplate)XamlReader.Load(host switch
		{
			Host.ListViewHorizontal => """
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Width="40" Height="40"><TextBlock Text="{Binding}" /></Border>
				</DataTemplate>
				""",
			_ => """
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Height="40"><TextBlock Text="{Binding}" /></Border>
				</DataTemplate>
				""",
		});

		switch (host)
		{
			case Host.ListView:
			case Host.ListViewWithHeader:
			case Host.ListViewHorizontal:
				{
					var list = new ListView
					{
						Width = host == Host.ListViewHorizontal ? ViewportLength : 200,
						Height = host == Host.ListViewHorizontal ? 100 : ViewportLength,
						ItemTemplate = itemTemplate,
						ItemContainerStyle = CreateContainerStyle(typeof(ListViewItem)),
						ItemsSource = source,
					};

					if (host == Host.ListViewWithHeader)
					{
						list.Header = new Border { Height = 100 };
					}

					if (host == Host.ListViewHorizontal)
					{
						list.ItemsPanel = (ItemsPanelTemplate)XamlReader.Load("""
							<ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
								<ItemsStackPanel Orientation="Horizontal" />
							</ItemsPanelTemplate>
							""");
						ScrollViewer.SetHorizontalScrollMode(list, ScrollMode.Enabled);
						ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
						ScrollViewer.SetVerticalScrollMode(list, ScrollMode.Disabled);
						ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
					}

					return new Sut(host, list, list, null);
				}

			case Host.ItemsControlStackPanel:
				{
					var itemsControl = new ItemsControl
					{
						ItemTemplate = itemTemplate,
						ItemsSource = source,
					};

					var scrollViewer = new ScrollViewer { Width = 200, Height = ViewportLength, Content = itemsControl };

					return new Sut(host, scrollViewer, itemsControl, null);
				}

			case Host.ItemsRepeater:
				{
					var repeater = new ItemsRepeater
					{
						ItemTemplate = itemTemplate,
						ItemsSource = source,
					};

					var scrollViewer = new ScrollViewer { Width = 200, Height = ViewportLength, Content = repeater };

					return new Sut(host, scrollViewer, null, repeater);
				}

			default:
				throw new ArgumentOutOfRangeException(nameof(host));
		}
	}

	// Containers exactly as tall (or wide) as the item, so offsets are easy to reason about.
	private static Style CreateContainerStyle(Type targetType)
	{
		var style = new Style(targetType);
		style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 0d));
		style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 0d));
		style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
		style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
		return style;
	}

	private static void SetItemsSource(Sut sut, IList? source)
	{
		if (sut.Repeater is { } repeater)
		{
			repeater.ItemsSource = source;
		}
		else
		{
			sut.ItemsControl!.ItemsSource = source;
		}
	}

	private static double GetOffset(Sut sut)
		=> sut.IsHorizontal ? sut.ScrollViewer.HorizontalOffset : sut.ScrollViewer.VerticalOffset;

	private static double GetScrollable(Sut sut)
		=> sut.IsHorizontal ? sut.ScrollViewer.ScrollableWidth : sut.ScrollViewer.ScrollableHeight;

	private static async Task ScrollTo(Sut sut, double offset)
	{
		if (sut.IsHorizontal)
		{
			sut.ScrollViewer.ChangeView(offset, null, null, disableAnimation: true);
		}
		else
		{
			sut.ScrollViewer.ChangeView(null, offset, null, disableAnimation: true);
		}

		// ChangeView is asynchronous on WinUI.
		for (var attempt = 0; attempt < 30 && Math.Abs(GetOffset(sut) - offset) > 1; attempt++)
		{
			await Task.Delay(100);
		}

		await TestServices.WindowHelper.WaitForIdle();
	}

	private static async Task WaitForStableOffset(Sut sut)
	{
		await TestServices.WindowHelper.WaitForIdle();

		var last = GetOffset(sut);
		for (var attempt = 0; attempt < 10; attempt++)
		{
			await Task.Delay(100);
			await TestServices.WindowHelper.WaitForIdle();

			var current = GetOffset(sut);
			if (Math.Abs(current - last) < 0.5)
			{
				return;
			}

			last = current;
		}
	}

	private static FrameworkElement? GetElement(Sut sut, int index)
		=> sut.Repeater is { } repeater
			? repeater.TryGetElement(index) as FrameworkElement
			: sut.ItemsControl!.ContainerFromIndex(index) as FrameworkElement;

	private static double GetStartInViewport(Sut sut, FrameworkElement element)
	{
		var position = element.TransformToVisual(sut.ScrollViewer).TransformPoint(new Point(0, 0));
		return sut.IsHorizontal ? position.X : position.Y;
	}

	// A list whose content can change without notifications, then announce it as a Reset.
	private sealed class ResettableList : ObservableCollection<string?>
	{
		public ResettableList(IEnumerable<string?> items) : base(items)
		{
		}

		public void RemoveSilently(int index, int count)
		{
			for (var i = 0; i < count; i++)
			{
				Items.RemoveAt(index);
			}
		}

		public void RaiseReset()
			=> OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));

		public void ReplaceAllAndReset(IEnumerable<string> items)
		{
			Items.Clear();
			foreach (var item in items)
			{
				Items.Add(item);
			}

			OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Count"));
			OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
			RaiseReset();
		}
	}
}
