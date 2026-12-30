#nullable enable

using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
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
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[RunsOnUIThread]
	public void When_DefaultCacheLength_Null()
	{
#if HAS_UNO
		var original = FeatureConfiguration.ListViewBase.DefaultCacheLength;
		try
		{
			FeatureConfiguration.ListViewBase.DefaultCacheLength = null;

			var panel = new ItemsStackPanel();

			Assert.AreEqual(4.0, panel.CacheLength);
			Assert.AreEqual(4.0, ((IVirtualizingPanel)panel).GetLayouter().CacheLength);
		}
		finally
		{
			FeatureConfiguration.ListViewBase.DefaultCacheLength = original;
		}
#endif
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27757")]
	[RunsOnUIThread]
	public void When_CacheLength_Set_And_Cleared()
	{
		var panel = new ItemsStackPanel();
#if HAS_UNO
		var layout = ((IVirtualizingPanel)panel).GetLayouter();
#endif

		panel.CacheLength = 0;
		Assert.AreEqual(0.0, panel.CacheLength);
#if HAS_UNO
		Assert.AreEqual(0.0, layout.CacheLength);
#endif

		panel.ClearValue(ItemsStackPanel.CacheLengthProperty);
		Assert.AreEqual(4.0, panel.CacheLength);
#if HAS_UNO
		Assert.AreEqual(4.0, layout.CacheLength);
#endif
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
#if HAS_UNO
		await WindowHelper.WaitForIdle();
		var withCache = CountMaterialized();

		Assert.IsTrue(withoutCache < withCache, $"Expected more containers with CacheLength=4 ({withCache}) than with 0 ({withoutCache}).");
#else
		// WinUI fills the cache buffer during idle time, after the visible containers.
		await WindowHelper.WaitFor(() => CountMaterialized() > withoutCache, timeoutMS: 5000, message: $"Expected more containers with CacheLength=4 than with 0 ({withoutCache}).");
#endif
	}
}
