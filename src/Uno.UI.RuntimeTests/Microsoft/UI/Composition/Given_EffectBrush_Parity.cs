#if __SKIA__
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Graphics.Effects;
using Microsoft.UI;
using Windows.UI;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

// Skia≡WebGPU effect-graph parity. Runs under whichever backend the head selected (Skia default, or UNO_WEBGPU=1),
// asserting the spec-correct output — both backends must match. Colours are deterministic from the effect math.
[TestClass]
[RunsOnUIThread]
public class Given_EffectBrush_Parity
{
	private static async Task<RawBitmap> RenderEffectOverColor(IGraphicsEffect effect, Color source, int size = 64)
	{
		var compositor = TestServices.WindowHelper.XamlRoot.Compositor;
		var brush = compositor.CreateEffectFactory(effect).CreateBrush();
		brush.SetSourceParameter("source", compositor.CreateColorBrush(source));

		var sprite = compositor.CreateSpriteVisual();
		sprite.Brush = brush;
		sprite.Size = new Vector2(size, size);

		var host = new Border { Width = size, Height = size };
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		TestServices.WindowHelper.WindowContent = host;
		await TestServices.WindowHelper.WaitForLoaded(host);
		await TestServices.WindowHelper.WaitForIdle();
		return await UITestHelper.ScreenShot(host);
	}

	private static async Task AssertColor(IGraphicsEffect effect, Color a, Color? b, float opacity, Color expected)
	{
		var compositor = TestServices.WindowHelper.XamlRoot.Compositor;
		var brush = compositor.CreateEffectFactory(effect).CreateBrush();
		brush.SetSourceParameter("a", compositor.CreateColorBrush(a));
		if (b is { } second)
		{
			brush.SetSourceParameter("b", compositor.CreateColorBrush(second));
		}

		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new(64, 64);
		sprite.Brush = brush;
		sprite.Opacity = opacity;

		var host = new Border { Width = 64, Height = 64, Background = new SolidColorBrush(Colors.White) };
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.Load(host);
		var bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorAt(bitmap, bitmap.Width / 2, bitmap.Height / 2, expected, tolerance: 3);
	}

	private static CompositionEffectSourceParameter A => new("a");

	[TestMethod]
	// Guards the Skia filter build; WebGPU evaluates effects in its own shaders.
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)]
	public async Task When_Effect_Parameter_Is_NaN_Then_Colors_Are_Kept()
	{
		// Opacity becomes a color matrix, which Skia can't build with a NaN entry. A frame that throws reports to
		// Application.UnhandledException, not to the test: catch it there and fail on it.
		System.Exception renderError = null;
		void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			renderError ??= e.Exception;
			e.Handled = true;
		}

		Microsoft.UI.Xaml.Application.Current.UnhandledException += OnUnhandledException;
		try
		{
			var effect = new OpacityEffect { Source = new CompositionEffectSourceParameter("source"), Opacity = float.NaN };
			var bmp = await RenderEffectOverColor(effect, Colors.Red);
			await bmp.Populate();

			Assert.IsNull(renderError, $"Rendering threw: {renderError}");
			ImageAssert.HasColorAt(bmp, bmp.Width / 2, bmp.Height / 2, Colors.Red, tolerance: 5);
		}
		finally
		{
			try
			{
				TestServices.WindowHelper.WindowContent = null;
				await TestServices.WindowHelper.WaitForIdle();
			}
			finally
			{
				Microsoft.UI.Xaml.Application.Current.UnhandledException -= OnUnhandledException;
			}
		}
	}

	[TestMethod]
	public async Task When_Multiply_Cyan_Yellow_Is_Green()
	{
		// Multiply blend is per-channel product: cyan(0,1,1) × yellow(1,1,0) = (0,1,0) green. Multi-source path.
		var compositor = TestServices.WindowHelper.XamlRoot.Compositor;
		var effect = new BlendEffect
		{
			Background = new CompositionEffectSourceParameter("bg"),
			Foreground = new CompositionEffectSourceParameter("fg"),
			Mode = BlendEffectMode.Multiply,
		};
		var brush = compositor.CreateEffectFactory(effect).CreateBrush();
		brush.SetSourceParameter("bg", compositor.CreateColorBrush(Colors.Cyan));
		brush.SetSourceParameter("fg", compositor.CreateColorBrush(Colors.Yellow));

		var sprite = compositor.CreateSpriteVisual();
		sprite.Brush = brush;
		sprite.Size = new Vector2(64, 64);
		var host = new Border { Width = 64, Height = 64 };
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		TestServices.WindowHelper.WindowContent = host;
		await TestServices.WindowHelper.WaitForLoaded(host);
		await TestServices.WindowHelper.WaitForIdle();
		var bmp = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorAt(bmp, bmp.Width / 2, bmp.Height / 2, Color.FromArgb(255, 0, 255, 0), tolerance: 16);
	}

	[TestMethod]
	public async Task When_Nested_EffectBrushes_Invert_Of_Invert_Is_Identity()
	{
		// An effect brush whose source parameter is bound to ANOTHER effect brush: Invert(Invert(red)) = red.
		// Exercises EffectGraphParser rasterizing a nested effect-brush source (RenderOffscreen within the paint) —
		// which re-enters RenderOffscreen and can corrupt a backend's per-pass scratch unless
		// PrepareForOffscreenRasterization de-nests it. Reentrant backends (Skia/WebGPU) render red either way.
		var compositor = TestServices.WindowHelper.XamlRoot.Compositor;

		var inner = compositor.CreateEffectFactory(new InvertEffect { Source = new CompositionEffectSourceParameter("src") }).CreateBrush();
		inner.SetSourceParameter("src", compositor.CreateColorBrush(Colors.Red));

		var outer = compositor.CreateEffectFactory(new InvertEffect { Source = new CompositionEffectSourceParameter("inner") }).CreateBrush();
		outer.SetSourceParameter("inner", inner);

		var sprite = compositor.CreateSpriteVisual();
		sprite.Brush = outer;
		sprite.Size = new Vector2(64, 64);
		var host = new Border { Width = 64, Height = 64 };
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		TestServices.WindowHelper.WindowContent = host;
		await TestServices.WindowHelper.WaitForLoaded(host);
		await TestServices.WindowHelper.WaitForIdle();
		var bmp = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorAt(bmp, bmp.Width / 2, bmp.Height / 2, Color.FromArgb(255, 255, 0, 0), tolerance: 12);
	}

	[TestMethod]
	public async Task When_Invert_Of_Red_Is_Cyan()
	{
		var effect = new InvertEffect { Source = new CompositionEffectSourceParameter("source") };
		var bmp = await RenderEffectOverColor(effect, Colors.Red);
		ImageAssert.HasColorAt(bmp, bmp.Width / 2, bmp.Height / 2, Color.FromArgb(255, 0, 255, 255), tolerance: 8);
	}

	[TestMethod]
	public async Task When_GaussianBlur_Preserves_Uniform_Interior()
	{
		// Blur of a uniform fill leaves the interior (far from the clamped edges) the same colour. This exercises the
		// evaluator's BlurEffectNode path (a no-op before this) and must match on both backends.
		var effect = new GaussianBlurEffect { Source = new CompositionEffectSourceParameter("source"), BlurAmount = 8f };
		var bmp = await RenderEffectOverColor(effect, Colors.Green);
		ImageAssert.HasColorAt(bmp, bmp.Width / 2, bmp.Height / 2, Colors.Green, tolerance: 16);
	}

	// NOTE: Contrast, GammaTransfer and CrossFade CANNOT be always-on parity tests here. Skia realizes them via SkSL
	// SKRuntimeEffect image filters, which render BLANK (00000000) under this lavapipe / SW-Vulkan test environment
	// (the runtime-effect path yields no output → the fuser returns a null filter → nothing is painted). An always-on
	// assertion would therefore fail the default Skia backend on CI. WebGPU renders all three (verified out-of-band this
	// session: CrossFade(red,blue,0.5)=FF800080 and GammaTransfer(exp=2, gray 128)=FF404040 both match spec exactly;
	// Contrast follows the identical quadratic S-curve — for a dark input it uses the "high" polynomial, so
	// Contrast(0.251, c=1) clamps to ~0, which is why WebGPU correctly returns black there). True Skia≡WebGPU parity for
	// these needs a Skia GPU/CPU path that supports SkSL runtime effects; tracked in specs/webgpu-effects/PLAN.md.

	[TestMethod]
	public async Task When_Grayscale_Of_Red()
	{
		var effect = new GrayscaleEffect { Source = new CompositionEffectSourceParameter("source") };
		var bmp = await RenderEffectOverColor(effect, Colors.Red);
		// D2D grayscale luminance of pure red ≈ 0.2126*255 ≈ 54 (sRGB-linear weights); allow tolerance for the exact matrix.
		ImageAssert.HasColorAt(bmp, bmp.Width / 2, bmp.Height / 2, Color.FromArgb(255, 54, 54, 54), tolerance: 24);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27994")]
	public Task When_ColorMatrix_Red_To_Green()
		=> AssertColor(new ColorMatrixEffect { Source = A, ColorMatrix = new() { M12 = 1, M44 = 1 } }, Colors.Red, null, 1, Color.FromArgb(255, 0, 255, 0));
}
#endif
