using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_BreadcrumbBar
{
	[TestCleanup]
	public void Cleanup()
	{
		TestServices.WindowHelper.WindowContent = null;
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25019")]
	public async Task When_Ellipsis_Flyout_Opened_Then_Background_Is_Acrylic()
	{
		var SUT = new BreadcrumbBar { ItemsSource = new List<string> { "Node 1", "Node 2", "Node 3" } };
		var host = new StackPanel { Width = 60 };
		host.Children.Add(SUT);

		TestServices.WindowHelper.WindowContent = host;
		await TestServices.WindowHelper.WaitForLoaded(SUT);
		await TestServices.WindowHelper.WaitForIdle();

		try
		{
			var repeater = SUT.FindFirstDescendant<ItemsRepeater>("PART_ItemsRepeater");
			var ellipsisItem = (BreadcrumbBarItem)repeater!.TryGetElement(0);
			var ellipsisButton = ellipsisItem.FindFirstDescendant<Button>("PART_ItemButton");
			((IInvokeProvider)new ButtonAutomationPeer(ellipsisButton).GetPattern(PatternInterface.Invoke)).Invoke();

			FlyoutPresenter presenter = null;
			await TestServices.WindowHelper.WaitFor(
				() => (presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot)
					.Select(p => p.Child as FlyoutPresenter ?? p.Child.FindFirstDescendant<FlyoutPresenter>())
					.FirstOrDefault(p => p is not null)) is not null,
				timeoutMS: 5000,
				message: "The ellipsis flyout did not open.");
			// BreadcrumbBarEllipsisFlyoutPresenterBackground aliases AcrylicBackgroundFillColorDefaultBrush,
			// which only XamlControlsResources defines.
			Assert.IsInstanceOfType(presenter.Background, typeof(AcrylicBrush));
		}
		finally
		{
#if HAS_UNO
			VisualTreeHelper.CloseAllPopups(TestServices.WindowHelper.XamlRoot);
#endif
		}
	}

	[TestMethod]
	public async Task When_Items_Arranged_SizeOfSet_Is_Readable()
	{
		var bar = new BreadcrumbBar { ItemsSource = new[] { "Home", "Library", "Buttons" } };

		await UITestHelper.Load(bar);

		var items = Descendants(bar).OfType<BreadcrumbBarItem>().Where(i => AutomationProperties.GetPositionInSet(i) > 0).ToArray();
		Assert.AreEqual(3, items.Length);
		Assert.IsTrue(items.All(i => AutomationProperties.GetSizeOfSet(i) == 3));
	}

	[TestMethod]
	public async Task When_ItemTemplate_Is_Custom_ElementFactory_Then_It_Creates_The_Items()
	{
		var factory = new BreadcrumbItemFactory();
		var bar = new BreadcrumbBar { ItemsSource = new[] { "Home", "Library" }, ItemTemplate = factory };

		await UITestHelper.Load(bar);

		CollectionAssert.IsSubsetOf(new[] { "Home", "Library" }, factory.RequestedData.ToArray(), $"GetElement Data: [{string.Join(", ", factory.RequestedData)}]");
		var items = Descendants(bar).OfType<BreadcrumbBarItem>().Where(i => i.Content is "Home" or "Library").ToArray();
		Assert.AreEqual(2, items.Length);
		Assert.IsTrue(items.All(i => i.Tag is "factory"), "The items should be the ones the factory created.");
	}

	private sealed partial class BreadcrumbItemFactory : IElementFactory
	{
		public List<object> RequestedData { get; } = new();

		public UIElement GetElement(global::Microsoft.UI.Xaml.ElementFactoryGetArgs args)
		{
			RequestedData.Add(args.Data);
			return new BreadcrumbBarItem { Tag = "factory" };
		}

		public void RecycleElement(global::Microsoft.UI.Xaml.ElementFactoryRecycleArgs args)
		{
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26181")]
	public async Task When_Last_Item_Button_Disabled_Then_CurrentDisabled_State()
	{
		var SUT = new BreadcrumbBar { ItemsSource = new List<string> { "A", "B" } };

		await UITestHelper.Load(SUT);

		var button = GetLastItem(SUT).FindFirstDescendant<Button>("PART_ItemButton")!;
		// The default template collapses the last item's button, so its template is never applied on its own.
		button.ApplyTemplate();

		var commonStates = VisualStateManager
			.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(button, 0))
			.Single(g => g.Name == "CommonStates");

		button.IsEnabled = false;
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("CurrentDisabled", commonStates.CurrentState?.Name);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26181")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Item_Reloaded_Then_Single_PreviewKeyDown_Handler()
	{
#if HAS_UNO
		// A duplicate handler is invisible (the first one marks Enter/Space handled), so count handlers directly.
		var SUT = new BreadcrumbBar { ItemsSource = new List<string> { "A", "B" } };

		await UITestHelper.Load(SUT);

		var item = GetLastItem(SUT);
		Assert.AreEqual(1, item.CountHandler(UIElement.PreviewKeyDownEvent));

		TestServices.WindowHelper.WindowContent = null;
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0, item.CountHandler(UIElement.PreviewKeyDownEvent));

		await UITestHelper.Load(SUT);

		Assert.AreEqual(1, GetLastItem(SUT).CountHandler(UIElement.PreviewKeyDownEvent));
#else
		await Task.CompletedTask;
#endif
	}

	private static BreadcrumbBarItem GetLastItem(BreadcrumbBar bar)
	{
		var repeater = bar.FindFirstDescendant<ItemsRepeater>("PART_ItemsRepeater")!;
		return (BreadcrumbBarItem)repeater.TryGetElement(repeater.ItemsSourceView.Count - 1);
	}

	private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
		{
			var child = VisualTreeHelper.GetChild(parent, i);
			yield return child;
			foreach (var descendant in Descendants(child))
			{
				yield return descendant;
			}
		}
	}
}
