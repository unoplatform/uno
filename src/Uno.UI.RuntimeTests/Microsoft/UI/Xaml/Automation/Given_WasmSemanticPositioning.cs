#if HAS_UNO
using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;

/// <summary>
/// Semantic nodes stay over the elements they represent when an element without a semantic node moves.
/// </summary>
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
public class Given_WasmSemanticPositioning
{
	[TestCleanup]
	public void Cleanup()
	{
		DisableAccessibility();
		TestServices.WindowHelper.WindowContent = null;
	}

	[TestMethod]
	public async Task When_Pruned_Ancestor_Moves_Then_Semantic_Node_Follows()
	{
		var button = new Button { Content = "Probe" };
		var text = new TextBlock { Text = "Probe text" };
		var panel = new StackPanel { Children = { button, text } };
		await UITestHelper.Load(new Grid { Width = 600, Height = 400, Children = { panel } });

		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => SemanticElementExists(button), message: "The semantic node should be created once accessibility is enabled.");
		await AssertSemanticRectMatchesAsync(button);

		// Only the pruned panel moves: its children keep their offsets relative to it.
		panel.Margin = new Thickness(120, 80, 0, 0);
		await UITestHelper.WaitForIdle();

		await AssertSemanticRectMatchesAsync(button);
		await AssertSemanticRectMatchesAsync(text);
	}

	[TestMethod]
	public async Task When_Nested_Pruned_Ancestors_Move_Then_Semantic_Node_Follows()
	{
		var button = new Button { Content = "Probe" };
		var panel = new StackPanel { Children = { button } };
		var border = new Border { Padding = new Thickness(10), Child = panel };
		await UITestHelper.Load(new Grid { Width = 600, Height = 400, Children = { border } });

		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => SemanticElementExists(button), message: "The semantic node should be created once accessibility is enabled.");
		await AssertSemanticRectMatchesAsync(button);

		// Both pruned ancestors move in the same layout pass.
		border.Margin = new Thickness(50, 40, 0, 0);
		border.Padding = new Thickness(30);
		await UITestHelper.WaitForIdle();

		await AssertSemanticRectMatchesAsync(button);
	}

	[TestMethod]
	public async Task When_Content_Is_Replaced_By_New_Instance_Then_Semantic_Nodes_Are_Positioned()
	{
		// What C# Hot Reload does to an updated page: the instance is replaced by a new one of the same type.
		var host = new ContentControl { Width = 600, Height = 400, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
		host.Content = new ProbePage();
		await UITestHelper.Load(host);

		EnableAccessibilityThroughDom();
		var first = (ProbePage)host.Content;
		await UITestHelper.WaitFor(() => SemanticElementExists(first.Button), message: "The semantic node should be created once accessibility is enabled.");
		await AssertSemanticRectMatchesAsync(first.Button);

		var second = new ProbePage();
		host.Content = second;
		await UITestHelper.WaitFor(() => SemanticElementExists(second.Button), message: "The new instance should be exposed.");
		await UITestHelper.WaitForIdle();

		await AssertSemanticRectMatchesAsync(second.Button);
		await AssertSemanticRectMatchesAsync(second.Text);
	}

	[TestMethod]
	public async Task When_Scroll_Port_Without_Semantic_Node_Scrolls_Then_Semantic_Nodes_Follow()
	{
		await EnsureAccessibilityEnabledAsync();

		var content = new StackPanel();
		for (var i = 0; i < 20; i++)
		{
			content.Children.Add(new Border { Padding = new Thickness(4), Child = new Button { Content = $"Item {i}", Height = 40 } });
		}
		var other = (Button)((Border)content.Children[8]).Child;
		var target = (Button)((Border)content.Children[10]).Child;

		// Without a semantic scroll port, a scroll re-positions the semantic nodes through the scroll re-emit walk
		// alone: the pruned Borders it visits aren't queued for a second pass.
		var scrollPresenter = new ScrollPresenter { Width = 200, Height = 200, Content = content };
		AutomationProperties.SetAccessibilityView(scrollPresenter, AccessibilityView.Raw);
		await UITestHelper.Load(new Grid { Children = { scrollPresenter } });
		await UITestHelper.WaitFor(() => SemanticElementExists(target), message: "The semantic node should be created.");
		await UITestHelper.WaitForIdle();
		Assert.IsFalse(SemanticElementExists(scrollPresenter), "The Raw scroll port should not have a semantic node.");

		scrollPresenter.ScrollTo(0, 300, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled));
		await UITestHelper.WaitFor(() => Math.Abs(scrollPresenter.VerticalOffset - 300) < 1, message: "The ScrollPresenter should scroll.");
		await UITestHelper.WaitForIdle();

		await AssertSemanticRectMatchesAsync(other);
		await AssertSemanticRectMatchesAsync(target);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27342")]
	public async Task When_Repeater_Item_Is_Shown_Then_It_And_Following_Items_Are_Exposed_Where_Painted(bool enableAccessibilityBeforeLoad)
	{
		if (enableAccessibilityBeforeLoad)
		{
			await EnsureAccessibilityEnabledAsync();
		}

		var shownFirst = new NavigationViewItem { Content = "Shown first", Visibility = Visibility.Collapsed };
		var shownSecond = new NavigationViewItem { Content = "Shown second", Visibility = Visibility.Collapsed };
		var following = new NavigationViewItem { Content = "Following" };
		var navigationView = new NavigationView
		{
			PaneDisplayMode = NavigationViewPaneDisplayMode.LeftCompact,
			IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
			IsSettingsVisible = false,
			IsPaneToggleButtonVisible = false,
			Width = 600,
			Height = 400,
			MenuItems = { new NavigationViewItem { Content = "First" }, shownFirst, shownSecond, following },
		};
		await UITestHelper.Load(new Grid { Width = 600, Height = 400, Children = { navigationView } });
		if (!enableAccessibilityBeforeLoad)
		{
			EnableAccessibilityThroughDom();
		}

		await UITestHelper.WaitFor(() => SemanticElementExists(following), message: "The visible menu items should be exposed.");
		await AssertSemanticRectMatchesAsync(following);
		var followingTopBefore = GetSemanticElementRect(following)!.Value.Y;

		shownFirst.Visibility = Visibility.Visible;
		shownSecond.Visibility = Visibility.Visible;
		await UITestHelper.WaitForIdle();

		await AssertSemanticRectMatchesAsync(shownFirst);
		await AssertSemanticRectMatchesAsync(shownSecond);
		await AssertSemanticRectMatchesAsync(following);
		Assert.IsTrue(GetSemanticElementRect(following)!.Value.Y > followingTopBefore + 1, "The following item should move down below the shown items.");
		Assert.IsTrue(PrecedesInDom(shownFirst, shownSecond) && PrecedesInDom(shownSecond, following), "The shown items should be read in list order.");

		shownFirst.Visibility = Visibility.Collapsed;
		await UITestHelper.WaitForIdle();

		await UITestHelper.WaitFor(() => SemanticElementExists(shownFirst) && SemanticElementHasAttribute(shownFirst, "hidden"), message: "The collapsed item's node should be kept and hidden.");
		await AssertSemanticRectMatchesAsync(shownSecond);
		await AssertSemanticRectMatchesAsync(following);

		shownFirst.Visibility = Visibility.Visible;
		await UITestHelper.WaitForIdle();

		await AssertSemanticRectMatchesAsync(shownFirst);
		Assert.IsFalse(SemanticElementHasAttribute(shownFirst, "hidden"), "The item shown again should not stay hidden.");
		await AssertSemanticRectMatchesAsync(following);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27342")]
	public async Task When_ListView_Item_Is_Shown_Then_It_Is_Exposed_Where_Painted_In_List_Order()
	{
		await EnsureAccessibilityEnabledAsync();

		var shown = new ListViewItem { Content = "Shown", Visibility = Visibility.Collapsed };
		var following = new ListViewItem { Content = "Following" };
		var listView = new ListView { Width = 300, Height = 300, Items = { new ListViewItem { Content = "First" }, shown, following } };
		await UITestHelper.Load(new Grid { Width = 600, Height = 400, Children = { listView } });
		await UITestHelper.WaitFor(() => SemanticElementExists(following), message: "The visible list items should be exposed.");

		shown.Visibility = Visibility.Visible;
		await UITestHelper.WaitForIdle();

		await AssertSemanticRectMatchesAsync(shown);
		await AssertSemanticRectMatchesAsync(following);
		Assert.IsTrue(PrecedesInDom(shown, following), "The shown item should be read in list order.");
	}

	private static bool PrecedesInDom(UIElement first, UIElement second)
	{
		var script = $$"""
			(function () {
				const a = document.getElementById('{{GetSemanticElementId(first)}}');
				const b = document.getElementById('{{GetSemanticElementId(second)}}');
				return a && b && (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING) ? '1' : '0';
			})()
			""";
		return InvokeBrowserJs(script) == "1";
	}

	private static async Task AssertSemanticRectMatchesAsync(FrameworkElement element)
	{
		var expected = element.TransformToVisual(null).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
		var stopwatch = System.Diagnostics.Stopwatch.StartNew();
		Rect? actual;
		while (!Matches(actual = GetSemanticElementRect(element)) && stopwatch.ElapsedMilliseconds < 3000)
		{
			await Task.Delay(50);
		}

		Assert.IsTrue(Matches(actual), $"The semantic node of {element.GetType().Name} should be at {expected}, was {actual?.ToString() ?? "missing"}.");

		// Width is left out: a stretched TextBlock's semantic node spans its layout slot, wider than its text's ActualWidth.
		bool Matches(Rect? rect)
			=> rect is { } a
				&& Math.Abs(a.X - expected.X) < 1.5
				&& Math.Abs(a.Y - expected.Y) < 1.5
				&& Math.Abs(a.Height - expected.Height) < 1.5;
	}

	private sealed partial class ProbePage : UserControl
	{
		public ProbePage()
		{
			Button = new Button { Content = "Probe" };
			Text = new TextBlock { Text = "Probe text" };
			Content = new StackPanel { Margin = new Thickness(200, 150, 0, 0), Spacing = 20, Children = { Button, Text } };
		}

		public Button Button { get; }

		public TextBlock Text { get; }
	}
}
#endif
