#nullable enable

using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Combinatorial.MSTest;
using Microsoft.UI;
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
public class Given_ScrollViewer_ContentShrink
{
	public enum Input
	{
		Wheel,
		Touch,
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // No injected input on native WinUI in this suite.
	[CombinatorialData]
	public async Task When_Content_Shrinks_After_User_Scroll_Then_Offset_Is_Coerced(Input input, bool belowViewport)
	{
		var panel = new StackPanel();
		for (var i = 0; i < 40; i++)
		{
			panel.Children.Add(new Border { Height = 50, Background = new SolidColorBrush(i % 2 == 0 ? Colors.Red : Colors.Blue) });
		}

		var sut = new ScrollViewer { Width = 200, Height = 300, Content = panel };
		await UITestHelper.Load(sut);

		await ScrollByUser(sut, input, minOffset: 1000);
		var before = sut.VerticalOffset;

		// Collapse everything but the first rows: 8 rows (400, scrollable 100) or 4 rows (200, below the viewport).
		var kept = belowViewport ? 4 : 8;
		foreach (var child in panel.Children.Skip(kept))
		{
			child.Visibility = Visibility.Collapsed;
		}

		await TestServices.WindowHelper.WaitForIdle();

		var diagnostics = $"input={input}, before={before:F1}, after={sut.VerticalOffset:F1}, scrollable={sut.ScrollableHeight:F1}, extent={sut.ExtentHeight:F1}";
		sut.ScrollableHeight.Should().BeApproximately(belowViewport ? 0 : 100, 1, diagnostics);
		sut.VerticalOffset.Should().BeApproximately(sut.ScrollableHeight, 1, diagnostics);

		var lastKept = (FrameworkElement)panel.Children[kept - 1];
		var lastKeptTop = lastKept.TransformToVisual(sut).TransformPoint(new Point(0, 0)).Y;
		lastKeptTop.Should().BeInRange(0, sut.ViewportHeight - 1, "the remaining content must be in view. " + diagnostics);
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // No injected input on native WinUI in this suite.
	[CombinatorialData]
	public async Task When_ListView_Loses_Items_After_User_Scroll_Then_Items_Are_In_View(Input input)
	{
		var items = new ObservableCollection<string>(Enumerable.Range(0, 100).Select(i => $"Item {i}"));
		var list = new ListView
		{
			Width = 200,
			Height = 300,
			ItemsSource = items,
			ItemTemplate = (DataTemplate)XamlReader.Load("""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Height="40"><TextBlock Text="{Binding}" /></Border>
				</DataTemplate>
				"""),
		};

		await UITestHelper.Load(list);
		var sut = list.FindVisualChildByType<ScrollViewer>();

		await ScrollByUser(sut, input, minOffset: 1000);
		var before = sut.VerticalOffset;

		while (items.Count > 3)
		{
			items.RemoveAt(items.Count - 1);
		}

		await TestServices.WindowHelper.WaitForIdle();

		var diagnostics = $"input={input}, before={before:F1}, after={sut.VerticalOffset:F1}, scrollable={sut.ScrollableHeight:F1}, extent={sut.ExtentHeight:F1}";
		sut.VerticalOffset.Should().BeApproximately(sut.ScrollableHeight, 1, diagnostics);

		var first = list.ContainerFromIndex(0) as FrameworkElement;
		first.Should().NotBeNull("the first item must be realized. " + diagnostics);
		var firstTop = first!.TransformToVisual(sut).TransformPoint(new Point(0, 0)).Y;
		firstTop.Should().BeInRange(-1, sut.ViewportHeight - 1, "the remaining items must be in view. " + diagnostics);
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // No injected input on native WinUI in this suite.
	public async Task When_Content_Shrinks_Then_Grows_After_Wheel_Then_Offset_Stays_Coerced()
	{
		// Once coerced, the offset is where the user is: growing the content back must not scroll by itself.
		var content = new Border { Height = 2000, Background = new SolidColorBrush(Colors.Red) };
		var sut = new ScrollViewer { Width = 200, Height = 300, Content = content };
		await UITestHelper.Load(sut);

		await ScrollByUser(sut, Input.Wheel, minOffset: 1000);

		content.Height = 500;
		await TestServices.WindowHelper.WaitForIdle();
		sut.VerticalOffset.Should().BeApproximately(200, 1);

		content.Height = 2000;
		await TestServices.WindowHelper.WaitForIdle();
		sut.VerticalOffset.Should().BeApproximately(200, 1);
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // No injected input on native WinUI in this suite.
	public async Task When_Content_Shrinks_During_Touch_Drag_Then_Drag_Still_Scrolls()
	{
		// The coerced offset must not become a remembered target that holds the view while the finger drags.
		var content = new Border { Height = 2000, Width = 100, Background = new SolidColorBrush(Colors.Red) };
		var sut = new ScrollViewer { Width = 100, Height = 300, IsScrollInertiaEnabled = false, Content = content };
		await UITestHelper.Load(sut);
		var bounds = sut.GetAbsoluteBounds();

		sut.ChangeView(null, 1500, null, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = injector.GetFinger();
		finger.Press(new Point(bounds.X + 50, bounds.Y + 100));
		await TestServices.WindowHelper.WaitForIdle();

		content.Height = 1000;
		await TestServices.WindowHelper.WaitForIdle();
		var afterShrink = sut.VerticalOffset;

		finger.MoveBy(0, 150, steps: 15);
		finger.Release();
		await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
		var afterDrag = sut.VerticalOffset;

		content.Height = 2000;
		await TestServices.WindowHelper.WaitForIdle();

		var diagnostics = $"afterShrink={afterShrink:F1}, afterDrag={afterDrag:F1}, afterGrow={sut.VerticalOffset:F1}";
		afterShrink.Should().BeApproximately(700, 1, diagnostics);
		// The 150 px drag must scroll back by clearly more than noise, not stay held at the coerced 700.
		(afterShrink - afterDrag).Should().BeGreaterThan(100, "the drag must move the content. " + diagnostics);
		sut.VerticalOffset.Should().BeApproximately(afterDrag, 1, diagnostics);
	}

#if HAS_UNO
	[TestMethod]
	public async Task When_Content_Height_Changes_Then_ExtentSizeChanged_Reports_Only_That()
	{
		var content = new Border { Width = 100, Height = 2000 };
		var sut = new ScrollViewer { Width = 100, Height = 300, Content = content };
		await UITestHelper.Load(sut);

		var changes = new System.Collections.Generic.List<string>();
		sut.ExtentSizeChanged += (s, e) => changes.Add($"{e.PreviousSize.Width}x{e.PreviousSize.Height}->{e.NewSize.Width}x{e.NewSize.Height}");

		content.Height = 500;
		await TestServices.WindowHelper.WaitForIdle();
		changes.Should().Equal(new[] { "100x2000->100x500" }, "a height-only change of the extent is reported with the new height");

		changes.Clear();
		sut.Height = 200;
		await TestServices.WindowHelper.WaitForIdle();
		changes.Should().BeEmpty("only the viewport changed, not the extent");
	}
#endif

	private static async Task ScrollByUser(ScrollViewer sut, Input input, double minOffset)
	{
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var bounds = sut.GetAbsoluteBounds();
		var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

		if (input == Input.Wheel)
		{
			using var mouse = injector.GetMouse();
			mouse.MoveTo(center);
			for (var i = 0; i < 100 && sut.VerticalOffset < minOffset; i++)
			{
				mouse.WheelDown();
				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			}
		}
		else
		{
			using var finger = injector.GetFinger();
			for (var i = 0; i < 20 && sut.VerticalOffset < minOffset; i++)
			{
				// Slow drags, so no inertia keeps the scroll going after the release.
				finger.Drag(new Point(center.X, bounds.Bottom - 10), new Point(center.X, bounds.Top + 10), steps: 20, stepOffsetInMilliseconds: 20);
				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			}
		}

		await TestServices.WindowHelper.WaitForIdle();
		sut.VerticalOffset.Should().BeGreaterThanOrEqualTo(minOffset, $"the {input} scroll must reach {minOffset}");
	}
}
