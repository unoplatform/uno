using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Private.Infrastructure;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Hosting;

[TestClass]
[RunsOnUIThread]
public class Given_ElementCompositionPreview
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27064")]
	public async Task When_GetElementChildVisual_Without_ChildVisual()
	{
		var host = new Border { Width = 50, Height = 50 };
		TestServices.WindowHelper.WindowContent = host;
		await TestServices.WindowHelper.WaitForLoaded(host);

		Assert.IsNull(ElementCompositionPreview.GetElementChildVisual(host));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27064")]
	public async Task When_GetElementChildVisual_After_SetElementChildVisual()
	{
		var host = new Border { Width = 50, Height = 50 };
		TestServices.WindowHelper.WindowContent = host;
		await TestServices.WindowHelper.WaitForLoaded(host);

		var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
		var first = compositor.CreateSpriteVisual();
		var second = compositor.CreateSpriteVisual();

		ElementCompositionPreview.SetElementChildVisual(host, first);
		Assert.AreSame(first, ElementCompositionPreview.GetElementChildVisual(host));

		// Setting another visual replaces the previous one.
		ElementCompositionPreview.SetElementChildVisual(host, second);
		Assert.AreSame(second, ElementCompositionPreview.GetElementChildVisual(host));

		// Setting null removes it.
		ElementCompositionPreview.SetElementChildVisual(host, null);
		Assert.IsNull(ElementCompositionPreview.GetElementChildVisual(host));
	}
}
