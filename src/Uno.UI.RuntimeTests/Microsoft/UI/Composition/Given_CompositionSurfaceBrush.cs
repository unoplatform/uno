using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
public class Given_CompositionSurfaceBrush
{
	// WinUI doesn't expose Compositor.GetSharedCompositor; load a throwaway Border and pull the
	// compositor off its visual so these tests also compile and run against native WinUI.
	private static async Task<Compositor> GetCompositorAsync()
	{
		var anchor = new Border { Width = 1, Height = 1 };
		await UITestHelper.Load(anchor);
		return ElementCompositionPreview.GetElementVisual(anchor).Compositor;
	}

	[TestMethod]
	public async Task When_Default_Scale_Is_One()
	{
		using var cleanup = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();
		var brush = compositor.CreateSurfaceBrush();

		Assert.AreEqual(new Vector2(1, 1), brush.Scale);
	}
}
