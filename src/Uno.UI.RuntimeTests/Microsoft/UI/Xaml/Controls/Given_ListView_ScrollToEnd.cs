using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// A list whose items have different heights must let its last item be scrolled fully into view, although its extent starts as an
/// estimate from the first items.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_ListView_ScrollToEnd
{
	private const int ItemCount = 30;

	public enum Scenario
	{
		Plain,
		CollapsedAtFirstLayout,
		ItemsSourceReplacedLater,
		ViewportShrinksLater,
	}

	public enum ScrollMode
	{
		ChangeViewToEnd,
		StepByStep,
		// Small steps without the ScrollViewer's offset intent, as the wheel and touch scroll.
		StepByStepNoIntent,
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27421")]
	[DataRow(Scenario.Plain, ScrollMode.ChangeViewToEnd)]
	[DataRow(Scenario.Plain, ScrollMode.StepByStep)]
#if HAS_UNO
	[DataRow(Scenario.Plain, ScrollMode.StepByStepNoIntent)]
#endif
	[DataRow(Scenario.CollapsedAtFirstLayout, ScrollMode.ChangeViewToEnd)]
	[DataRow(Scenario.CollapsedAtFirstLayout, ScrollMode.StepByStep)]
#if HAS_UNO
	[DataRow(Scenario.CollapsedAtFirstLayout, ScrollMode.StepByStepNoIntent)]
#endif
	[DataRow(Scenario.ItemsSourceReplacedLater, ScrollMode.ChangeViewToEnd)]
	[DataRow(Scenario.ItemsSourceReplacedLater, ScrollMode.StepByStep)]
#if HAS_UNO
	[DataRow(Scenario.ItemsSourceReplacedLater, ScrollMode.StepByStepNoIntent)]
#endif
	[DataRow(Scenario.ViewportShrinksLater, ScrollMode.ChangeViewToEnd)]
	[DataRow(Scenario.ViewportShrinksLater, ScrollMode.StepByStep)]
#if HAS_UNO
	[DataRow(Scenario.ViewportShrinksLater, ScrollMode.StepByStepNoIntent)]
#endif
	public async Task When_Items_Taller_Than_Estimate_Then_Last_Item_Reachable(Scenario scenario, ScrollMode mode)
	{
		var (host, topBar, list) = CreateList(Orientation.Vertical);
		var items = Enumerable.Range(0, ItemCount).Select(Title).ToList();

		if (scenario == Scenario.CollapsedAtFirstLayout)
		{
			list.Visibility = Visibility.Collapsed;
		}

		list.ItemsSource = scenario == Scenario.ItemsSourceReplacedLater
			? new ReadOnlyCollection<string>(new List<string>())
			: new ReadOnlyCollection<string>(items);

		try
		{
			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(host);
			await IdleOrFail("load");

			switch (scenario)
			{
				case Scenario.CollapsedAtFirstLayout:
					list.Visibility = Visibility.Visible;
					break;
				case Scenario.ItemsSourceReplacedLater:
					list.ItemsSource = new ReadOnlyCollection<string>(items);
					break;
				case Scenario.ViewportShrinksLater:
					topBar.Visibility = Visibility.Visible;
					break;
			}

			await IdleOrFail("setup");

			var sv = FindScrollViewer(list);
			Assert.IsNotNull(sv);

			await ScrollToEnd(sv, mode, Orientation.Vertical);

			AssertLastItemFullyVisible(list, sv, Orientation.Vertical, ItemCount - 1, $"scenario={scenario} mode={mode}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27421")]
	[DataRow(ScrollMode.ChangeViewToEnd)]
	[DataRow(ScrollMode.StepByStep)]
#if HAS_UNO
	[DataRow(ScrollMode.StepByStepNoIntent)]
#endif
	public async Task When_Items_Shorter_Than_Estimate_Then_Last_Item_Reachable(ScrollMode mode)
	{
		// The tall items come first, so the estimate shrinks while scrolling and the offset has to follow it back.
		var (host, _, list) = CreateList(Orientation.Vertical);
		list.ItemsSource = Enumerable.Range(0, ItemCount).Select(i => Title(ItemCount - 1 - i)).ToList();

		try
		{
			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(host);
			await IdleOrFail("load");

			var sv = FindScrollViewer(list);
			Assert.IsNotNull(sv);

			await ScrollToEnd(sv, mode, Orientation.Vertical);

			AssertLastItemFullyVisible(list, sv, Orientation.Vertical, ItemCount - 1, $"mode={mode}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27421")]
	public async Task When_Items_Appended_While_At_End_Then_Last_Item_Visible()
	{
		// A chat or log: the list is kept at its end while items of different heights are appended.
		var (host, _, list) = CreateList(Orientation.Vertical);
		var items = new ObservableCollection<string>(Enumerable.Range(0, ItemCount).Select(Title));
		list.ItemsSource = items;

		try
		{
			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(host);
			await IdleOrFail("load");

			var sv = FindScrollViewer(list);
			Assert.IsNotNull(sv);

			await ScrollToEnd(sv, ScrollMode.ChangeViewToEnd, Orientation.Vertical);

			for (var i = 0; i < 5; i++)
			{
				items.Add(i % 2 == 0 ? Title(ItemCount - 1) : $"Appended {i}");
				await IdleOrFail($"append {i}");
				sv.ChangeView(null, sv.ScrollableHeight, null, disableAnimation: true);
				await IdleOrFail($"scroll after append {i}");
			}

			AssertLastItemFullyVisible(list, sv, Orientation.Vertical, items.Count - 1, "appended");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27421")]
	[DataRow(ScrollMode.StepByStep)]
#if HAS_UNO
	[DataRow(ScrollMode.StepByStepNoIntent)]
#endif
	public async Task When_Horizontal_Items_Wider_Than_Estimate_Then_Last_Item_Reachable(ScrollMode mode)
	{
		var (host, _, list) = CreateList(Orientation.Horizontal);
		list.ItemsSource = Enumerable.Range(0, ItemCount).Select(Title).ToList();

		try
		{
			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(host);
			await IdleOrFail("load");

			var sv = FindScrollViewer(list);
			Assert.IsNotNull(sv);

			await ScrollToEnd(sv, mode, Orientation.Horizontal);

			AssertLastItemFullyVisible(list, sv, Orientation.Horizontal, ItemCount - 1, $"mode={mode}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

#if HAS_UNO
	// At a fractional scale, item heights such as 44.8 can't be held exactly, so the estimate carries rounding noise:
	// a list of one item height must still not remeasure its panel on every scroll step.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27421")]
	[RequiresScaling(1.25f)]
	public Task When_Items_Same_Height_At_125_Percent_Then_No_Measure_While_Scrolling() => AssertNoMeasureWhileScrolling();

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27421")]
	[RequiresScaling(1.5f)]
	public Task When_Items_Same_Height_At_150_Percent_Then_No_Measure_While_Scrolling() => AssertNoMeasureWhileScrolling();

	private static async Task AssertNoMeasureWhileScrolling()
	{
		var list = (ListView)XamlReader.Load("""
			<ListView xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
			          xmlns:local="using:Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls">
				<ListView.ItemsPanel>
					<ItemsPanelTemplate>
						<local:MeasureCountingItemsStackPanel />
					</ItemsPanelTemplate>
				</ListView.ItemsPanel>
				<ListView.ItemContainerStyle>
					<Style TargetType="ListViewItem">
						<Setter Property="Padding" Value="0" />
						<Setter Property="MinHeight" Value="0" />
					</Style>
				</ListView.ItemContainerStyle>
				<ListView.ItemTemplate>
					<DataTemplate>
						<Border Height="45" BorderThickness="1" BorderBrush="Gray">
							<TextBlock Text="{Binding}" />
						</Border>
					</DataTemplate>
				</ListView.ItemTemplate>
			</ListView>
			""");
		list.ItemsSource = Enumerable.Range(0, 200).Select(i => $"Item {i}").ToList();
		var host = new Border { Width = 300, Height = 500, Child = list };

		try
		{
			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(host);
			await IdleOrFail("load");

			var sv = FindScrollViewer(list);
			var panel = (MeasureCountingItemsStackPanel)list.ItemsPanelRoot;
			var extents = new List<double>();
			var itemHeight = list.ContainerFromIndex(0) is FrameworkElement first ? first.ActualHeight.ToString("R") : "?";

			// A few steps first, so the realized window and the measured extent have settled.
			for (var i = 0; i < 5; i++)
			{
				sv.ChangeView(null, sv.VerticalOffset + 30, null, disableAnimation: true);
				await IdleOrFail($"warm-up step {i}");
			}

			panel.MeasureCount = 0;
			for (var i = 0; i < 40; i++)
			{
				sv.ChangeView(null, sv.VerticalOffset + 30, null, disableAnimation: true);
				await IdleOrFail($"step {i}");
				extents.Add(sv.ExtentHeight);
			}

			Assert.IsTrue(
				panel.MeasureCount <= 2,
				$"The panel was measured {panel.MeasureCount} times over 40 scroll steps of a list of one item height. " +
				$"Item height: {itemHeight}, extents: {string.Join(", ", extents.Distinct().Select(e => e.ToString("R")))}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
#endif

	// Waits for layout to settle; a layout that never does (a layout cycle) fails the test instead of hanging the run.
	private static async Task IdleOrFail(string step)
	{
		var idle = WindowHelper.WaitForIdle();
		if (await Task.WhenAny(idle, Task.Delay(TimeSpan.FromSeconds(10))) != idle)
		{
			Assert.Fail($"Layout didn't settle within 10 s ({step}).");
		}

		await idle;
	}

	// Short titles first, then titles that wrap onto more and more lines, so the items realized first make the extent estimate too short.
	private static string Title(int i) => i switch
	{
		7 => "",
		>= ItemCount - 6 => $"Item {i} has a long title that wraps onto several lines {new string('x', (i - ItemCount + 7) * 12)}",
		_ when i % 5 == 0 => $"Item {i} wraps once",
		_ => $"Item {i}",
	};

	private static (Border Host, FrameworkElement TopBar, ListView List) CreateList(Orientation orientation)
	{
		var isVertical = orientation == Orientation.Vertical;
		var panel = isVertical
			? "<ItemsStackPanel />"
			: "<ItemsStackPanel Orientation=\"Horizontal\" />";
		var scrollSettings = isVertical
			? ""
			: "ScrollViewer.HorizontalScrollMode=\"Enabled\" ScrollViewer.HorizontalScrollBarVisibility=\"Auto\" ScrollViewer.VerticalScrollMode=\"Disabled\" ScrollViewer.VerticalScrollBarVisibility=\"Disabled\"";

		// In a horizontal list the title doesn't wrap: a longer title makes a wider item, up to less than the viewport.
		var title = isVertical
			? "<TextBlock Text=\"{Binding}\" MaxWidth=\"100\" TextWrapping=\"Wrap\" HorizontalAlignment=\"Center\" FontSize=\"13\" />"
			: "<TextBlock Text=\"{Binding}\" MaxWidth=\"300\" TextTrimming=\"CharacterEllipsis\" FontSize=\"13\" />";

		var xaml = $$"""
			<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
				<Grid.RowDefinitions>
					<RowDefinition Height="Auto" />
					<RowDefinition Height="*" />
				</Grid.RowDefinitions>
				<Border Height="60" Background="Orange" Visibility="Collapsed" />
				<ListView Grid.Row="1" {{scrollSettings}}>
					<ListView.ItemsPanel>
						<ItemsPanelTemplate>
							{{panel}}
						</ItemsPanelTemplate>
					</ListView.ItemsPanel>
					<ListView.ItemContainerStyle>
						<Style TargetType="ListViewItem">
							<Setter Property="Padding" Value="0,10,0,10" />
						</Style>
					</ListView.ItemContainerStyle>
					<ListView.ItemTemplate>
						<DataTemplate>
							<StackPanel Padding="10">
								<Border Width="92" Height="62" BorderThickness="2" BorderBrush="Gray" />
								{{title}}
							</StackPanel>
						</DataTemplate>
					</ListView.ItemTemplate>
				</ListView>
			</Grid>
			""";

		var root = (Grid)XamlReader.Load(xaml);
		var host = isVertical
			? new Border { Width = 300, Height = 600, Child = root }
			: new Border { Width = 600, Height = 300, Child = root };

		return (host, (FrameworkElement)root.Children[0], (ListView)root.Children[1]);
	}

	private static async Task ScrollToEnd(ScrollViewer sv, ScrollMode mode, Orientation orientation)
	{
		var isVertical = orientation == Orientation.Vertical;
		double Offset() => isVertical ? sv.VerticalOffset : sv.HorizontalOffset;
		double Scrollable() => isVertical ? sv.ScrollableHeight : sv.ScrollableWidth;
		void ScrollTo(double offset)
		{
			if (isVertical)
			{
				sv.ChangeView(null, offset, null, disableAnimation: true);
			}
			else
			{
				sv.ChangeView(offset, null, null, disableAnimation: true);
			}
		}

		switch (mode)
		{
			case ScrollMode.ChangeViewToEnd:
				for (var i = 0; i < 3; i++)
				{
					ScrollTo(Scrollable());
					await IdleOrFail($"jump {i}");
				}
				break;

			case ScrollMode.StepByStep:
			case ScrollMode.StepByStepNoIntent:
				// Like scrolling by hand: small steps until the list doesn't go any further.
				for (var i = 0; i < 300; i++)
				{
					var before = Offset();
					ScrollTo(before + 48);
#if HAS_UNO
					if (mode == ScrollMode.StepByStepNoIntent)
					{
						sv.ClearOffsetIntents();
					}
#endif
					await IdleOrFail($"step {i}");
					if (Offset() <= before + 0.5)
					{
						break;
					}
				}
				break;
		}

		await IdleOrFail("end");
	}

	private static void AssertLastItemFullyVisible(ListView list, ScrollViewer sv, Orientation orientation, int lastIndex, string context)
	{
		var isVertical = orientation == Orientation.Vertical;
		var diagnostics = isVertical
			? $"{context} viewport={sv.ViewportHeight} extent={sv.ExtentHeight} scrollable={sv.ScrollableHeight} offset={sv.VerticalOffset}"
			: $"{context} viewport={sv.ViewportWidth} extent={sv.ExtentWidth} scrollable={sv.ScrollableWidth} offset={sv.HorizontalOffset}";

		var last = list.ContainerFromIndex(lastIndex) as FrameworkElement;
		Assert.IsNotNull(last, "The last item isn't realized: " + diagnostics);

		var viewport = sv.TransformToVisual(null).TransformBounds(new Rect(0, 0, sv.ViewportWidth, sv.ViewportHeight));
		var bounds = last.TransformToVisual(null).TransformBounds(new Rect(0, 0, last.ActualWidth, last.ActualHeight));
		diagnostics += $" viewportBounds={viewport} lastBounds={bounds}";

		if (isVertical)
		{
			Assert.IsTrue(bounds.Top >= viewport.Top - 0.5 && bounds.Bottom <= viewport.Bottom + 0.5, "The last item is cut off: " + diagnostics);
		}
		else
		{
			Assert.IsTrue(bounds.Left >= viewport.Left - 0.5 && bounds.Right <= viewport.Right + 0.5, "The last item is cut off: " + diagnostics);
		}

		// At the end of a list longer than its viewport, the last item reaches the far edge: no blank space past it.
		var isLonger = isVertical ? sv.ExtentHeight > sv.ViewportHeight : sv.ExtentWidth > sv.ViewportWidth;
		if (isLonger)
		{
			Assert.IsTrue(
				isVertical ? bounds.Bottom >= viewport.Bottom - 0.5 : bounds.Right >= viewport.Right - 0.5,
				"There is blank space past the last item: " + diagnostics);
		}
	}

	private static ScrollViewer FindScrollViewer(DependencyObject root)
	{
		var queue = new Queue<DependencyObject>();
		queue.Enqueue(root);
		while (queue.Count > 0)
		{
			var current = queue.Dequeue();
			if (current is ScrollViewer sv)
			{
				return sv;
			}

			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(current); i++)
			{
				queue.Enqueue(VisualTreeHelper.GetChild(current, i));
			}
		}

		return null;
	}
}

#if HAS_UNO
public partial class MeasureCountingItemsStackPanel : ItemsStackPanel
{
	public int MeasureCount { get; set; }

	protected override Size MeasureOverride(Size availableSize)
	{
		MeasureCount++;
		return base.MeasureOverride(availableSize);
	}
}
#endif
