#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using MUXControlsTestApp.Utilities;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
public class Given_ItemsStackPanel
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27757")]
	[RunsOnUIThread]
	public void When_CacheLength_Default_Metadata()
	{
		var metadata = ItemsStackPanel.CacheLengthProperty.GetMetadata(typeof(ItemsStackPanel));

		Assert.AreEqual(4.0, (double)metadata.DefaultValue);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27757")]
	[RunsOnUIThread]
	public void When_CacheLength_Set_And_Cleared()
	{
		var panel = new ItemsStackPanel();
#if HAS_UNO
		Assert.AreEqual(4.0, panel.CacheLengthBase);
#endif

		panel.CacheLength = 0;
		Assert.AreEqual(0.0, panel.CacheLength);
#if HAS_UNO
		Assert.AreEqual(0.0, panel.CacheLengthBase);
#endif

		panel.ClearValue(ItemsStackPanel.CacheLengthProperty);
		Assert.AreEqual(4.0, panel.CacheLength);
#if HAS_UNO
		Assert.AreEqual(4.0, panel.CacheLengthBase);
#endif
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Default_CacheLength_Then_Realized_Range_Matches_WinUI()
	{
		// 6 items per viewport, and a cache of 4 viewports: split over both sides, or all after the first item.
		var list = (ListView)XamlReader.Load(
			"""
			<ListView xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Height="300" Width="200">
				<ListView.ItemContainerStyle>
					<Style TargetType="ListViewItem">
						<Setter Property="Height" Value="50" />
						<Setter Property="Margin" Value="0" />
						<Setter Property="Padding" Value="0" />
					</Style>
				</ListView.ItemContainerStyle>
			</ListView>
			""");
		list.ItemsSource = Enumerable.Range(0, 200).ToArray();
		await UITestHelper.Load(list);
		var panel = (ItemsStackPanel)list.ItemsPanelRoot;
		await WaitForRange((0, 5, 0, 30));

		list.FindVisualChildByType<ScrollViewer>()!.ChangeView(null, 50 * 100, null, disableAnimation: true);
		await WaitForRange((100, 105, 87, 118));

		async Task WaitForRange((int, int, int, int) expected)
		{
			(int, int, int, int) Range() => (panel.FirstVisibleIndex, panel.LastVisibleIndex, panel.FirstCacheIndex, panel.LastCacheIndex);
			// The cache fills over several ticks.
			await WindowHelper.WaitFor(() => Range() == expected, timeoutMS: 5000, message: $"Expected {expected}, found {Range()}");
			await Task.Delay(300);
			Assert.AreEqual(expected, Range(), "The cache doesn't grow further");
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Win32)]
	public async Task When_No_ScrollViewer_And_Window_Grows_Then_More_Items_Realized()
	{
		var appWindow = WindowHelper.CurrentTestWindow!.AppWindow;
		var originalSize = appWindow.Size;
		var items = (ItemsControl)XamlReader.Load(
			"""
			<ItemsControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
				<ItemsControl.ItemsPanel>
					<ItemsPanelTemplate>
						<ItemsStackPanel CacheLength="0" />
					</ItemsPanelTemplate>
				</ItemsControl.ItemsPanel>
				<ItemsControl.ItemTemplate>
					<DataTemplate>
						<Border Height="10" />
					</DataTemplate>
				</ItemsControl.ItemTemplate>
			</ItemsControl>
			""");
		items.ItemsSource = Enumerable.Range(0, 1000).ToArray();
		var originalHeight = WindowHelper.XamlRoot.Size.Height;

		async Task AssertFillsWindow()
		{
			int Realized() => Enumerable.Range(0, 1000).Count(i => items.ContainerFromIndex(i) is not null);
			var expected = (int)Math.Ceiling(WindowHelper.XamlRoot.Size.Height / 10);
			await WindowHelper.WaitFor(() => Math.Abs(Realized() - expected) <= 1, message: $"Expected {expected} items at height {WindowHelper.XamlRoot.Size.Height} (originally {originalHeight}), found {Realized()}");
		}

		try
		{
			appWindow.Resize(new() { Width = originalSize.Width, Height = originalSize.Height / 2 });
			await WindowHelper.WaitFor(() => WindowHelper.XamlRoot.Size.Height < originalHeight * 0.75);
			// On WinUI the list fills the viewport of the RootScrollViewer, which gets the new size on the next layout pass.
			await WindowHelper.WaitForIdle();
			// Without a scroller, as a list placed in a StackPanel.
			await UITestHelper.Load(new StackPanel { Children = { items } }, x => x.IsLoaded);
			await AssertFillsWindow();

			appWindow.Resize(originalSize);
			await WindowHelper.WaitFor(() => WindowHelper.XamlRoot.Size.Height == originalHeight);
			await AssertFillsWindow();
		}
		finally
		{
			appWindow.Resize(originalSize);
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27757")]
	[RunsOnUIThread]
	public async Task When_CacheLength_Changed_After_Load()
	{
		var list = (ListView)XamlReader.Load(
			"""
			<ListView xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Height="200" Width="200">
				<ListView.ItemsPanel>
					<ItemsPanelTemplate>
						<ItemsStackPanel CacheLength="0" />
					</ItemsPanelTemplate>
				</ListView.ItemsPanel>
				<ListView.ItemTemplate>
					<DataTemplate>
						<TextBlock Text="{Binding}" Height="50" />
					</DataTemplate>
				</ListView.ItemTemplate>
			</ListView>
			""");
		list.ItemsSource = Enumerable.Range(0, 100).ToArray();

		await UITestHelper.Load(list);

		int CountMaterialized() => Enumerable.Range(0, 100).Count(i => list.ContainerFromIndex(i) is not null);

		var panel = (ItemsStackPanel)list.ItemsPanelRoot;
		var withoutCache = CountMaterialized();

		panel.CacheLength = 4.0;
		// The cache buffer is filled during idle time, after the visible containers.
		await WindowHelper.WaitFor(() => CountMaterialized() > withoutCache, timeoutMS: 5000, message: $"Expected more containers with CacheLength=4 than with 0 ({withoutCache}).");
	}
}
