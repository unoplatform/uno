#if __SKIA__
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Graphics.Effects;
using Windows.UI;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
[PlatformSensitive]
public class Given_CompositionEffectBrush
{
	private const int Size = 64;
	private const byte Tolerance = 3;

	[TestCleanup]
	public void Cleanup() => WindowHelper.WindowContent = null;

	[TestMethod]
	public async Task When_SourceParameter_Is_Replaced()
	{
		var (host, brush, compositor) = await LoadAsync(CreateInvert());
		brush.SetSourceParameter("source", compositor.CreateColorBrush(Colors.Red));
		await AssertCenterAsync(host, Colors.Cyan);

		brush.SetSourceParameter("source", compositor.CreateColorBrush(Colors.Lime));

		await AssertCenterAsync(host, Colors.Magenta);
	}

	[TestMethod]
	public async Task When_SourceParameter_Changes()
	{
		var (host, brush, compositor) = await LoadAsync(CreateInvert());
		var source = compositor.CreateColorBrush(Colors.Red);
		brush.SetSourceParameter("source", source);
		await AssertCenterAsync(host, Colors.Cyan);

		source.Color = Colors.Lime;

		await AssertCenterAsync(host, Colors.Magenta);
	}

	[TestMethod]
	public async Task When_Replaced_SourceParameter_Changes_Brush_Is_Not_Affected()
	{
		var (host, brush, compositor) = await LoadAsync(CreateInvert());
		var replaced = compositor.CreateColorBrush(Colors.Red);
		brush.SetSourceParameter("source", replaced);
		brush.SetSourceParameter("source", compositor.CreateColorBrush(Colors.Lime));
		await AssertCenterAsync(host, Colors.Magenta);

		Assert.AreEqual(0, replaced.ContextEntriesCount);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_VisualSurface_Content_Changes(bool blur)
	{
		// Blurring a uniform color keeps it, but needs the source as a texture. The color effect alone doesn't.
		var effect = CreateInvert();
		if (blur)
		{
			effect.Source = new GaussianBlurEffect
			{
				Source = effect.Source,
				BlurAmount = 1,
				BorderMode = EffectBorderMode.Hard,
			};
		}

		var source = new Border { Width = Size, Height = Size, Background = new SolidColorBrush(Colors.Red) };
		var (host, brush, compositor) = await LoadAsync(effect, source);
		var surface = compositor.CreateVisualSurface();
		surface.SourceVisual = ElementCompositionPreview.GetElementVisual(source);
		surface.SourceSize = new Vector2(Size, Size);
		brush.SetSourceParameter("source", compositor.CreateSurfaceBrush(surface));
		await AssertCenterAsync(host, Colors.Cyan);

		source.Background = new SolidColorBrush(Colors.Lime);

		await AssertCenterAsync(host, Colors.Magenta);
	}

	[TestMethod]
	public void When_VisualSurface_In_Mask_Brush_Without_Mask_Then_Repaints_On_Every_Frame()
	{
		var compositor = WindowHelper.XamlRoot.Compositor;
		var maskBrush = compositor.CreateMaskBrush();
		maskBrush.Source = compositor.CreateSurfaceBrush(compositor.CreateVisualSurface());
		var brush = compositor.CreateEffectFactory(CreateInvert()).CreateBrush();
		brush.SetSourceParameter("source", maskBrush);

		Assert.IsTrue(brush.RequiresRepaintOnEveryFrame);
	}

	private static InvertEffect CreateInvert() => new() { Source = new CompositionEffectSourceParameter("source") };

	private static async Task<(Border Host, CompositionEffectBrush Brush, Compositor Compositor)> LoadAsync(IGraphicsEffect effect, Border source = null)
	{
		var compositor = WindowHelper.XamlRoot.Compositor;
		var brush = compositor.CreateEffectFactory(effect).CreateBrush();
		var sprite = compositor.CreateSpriteVisual();
		sprite.Brush = brush;
		sprite.Size = new Vector2(Size, Size);

		var host = new Border { Width = Size, Height = Size };
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		var root = new StackPanel();
		if (source is not null)
		{
			root.Children.Add(source);
		}
		root.Children.Add(host);
		await UITestHelper.Load(root);
		return (host, brush, compositor);
	}

	private static async Task AssertCenterAsync(Border host, Color expected)
	{
		await WindowHelper.WaitForIdle();
		ImageAssert.HasColorAt(await UITestHelper.ScreenShot(host), Size / 2, Size / 2, expected, Tolerance);
	}
}
#endif
