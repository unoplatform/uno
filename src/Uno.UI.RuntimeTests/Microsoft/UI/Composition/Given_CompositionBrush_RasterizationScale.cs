#if __SKIA__
using System;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

// A frame is recorded in logical units and the display scale applied when it is presented, so a brush that rasterizes
// its content offscreen while the frame records has to be told that scale: sized from the recording's transform
// alone, the texture is baked at 1x and magnified on a high-DPI display.
[TestClass]
[RunsOnUIThread]
public class Given_CompositionBrush_RasterizationScale
{
	private const float PresentScale = 2.625f;

	[TestMethod]
	public void When_NineGrid_Recorded_Without_Present_Scale()
	{
		var (nineGrid, probe) = CreateNineGrid();

		Paint(nineGrid, presentScale: null);

		Assert.AreEqual(1f, probe.SeenScale, 1e-3f);
	}

	[TestMethod]
	public void When_NineGrid_Recorded_For_Scaled_Present()
	{
		var (nineGrid, probe) = CreateNineGrid();

		Paint(nineGrid, PresentScale);

		// Rounded up to a power of two (the brushes cache on it), never coarser than the device.
		Assert.AreEqual(4f, probe.SeenScale, 1e-3f);
	}

	[TestMethod]
	public void When_Nested_NineGrid_Recorded_For_Scaled_Present()
	{
		var compositor = Compositor.GetSharedCompositor();
		var (inner, probe) = CreateNineGrid();
		var outer = compositor.CreateNineGridBrush();
		outer.Source = inner;

		Paint(outer, PresentScale);

		// The outer offscreen session already carries the scale: counting the present scale again would rasterize
		// the inner source at 4 x 2.625.
		Assert.AreEqual(4f, probe.SeenScale, 1e-3f);
	}

	[TestMethod]
	public void When_Effect_Recorded_For_Scaled_Present()
	{
		var compositor = Compositor.GetSharedCompositor();
		var probe = new ScaleProbeBrush(compositor);
		var effect = new ColorMatrixEffect { Source = new CompositionEffectSourceParameter("source"), ColorMatrix = Matrix5x4.Identity };
		var brush = compositor.CreateEffectFactory(effect).CreateBrush()!;
		brush.SetSourceParameter("source", probe);

		Paint(brush, PresentScale);

		Assert.AreEqual(4f, probe.SeenScale, 1e-3f);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public void When_Present_Scale_Changes_Then_Content_Is_Rasterized_Again(bool collapsed)
	{
		var compositor = Compositor.GetSharedCompositor();
		var root = compositor.CreateContainerVisual();
		var (visual, probe) = CreateNineGridVisual();
		root.Children.InsertAtTop(visual);

		// Enough children and unchanged frames for the root to replay them from one recording.
		for (var i = 0; collapsed && i < 200; i++)
		{
			root.Children.InsertAtTop(compositor.CreateContainerVisual());
		}

		for (var i = 0; i < (collapsed ? 100 : 2); i++)
		{
			RenderFrame(root, 1f);
		}

		Assert.AreEqual(collapsed, root.ChildrenContentForTesting is not null);
		Assert.AreEqual(1f, probe.SeenScale, 1e-3f);

		RenderFrame(root, PresentScale);
		Assert.AreEqual(4f, probe.SeenScale, 1e-3f);

		var paintCount = probe.PaintCount;
		RenderFrame(root, PresentScale);
		Assert.AreEqual(paintCount, probe.PaintCount, "Nothing changed, so the recording should be replayed.");
	}

	// A bitmap records the same visuals as the window, which then replays what the bitmap recorded.
	[TestMethod]
	public async Task When_RenderTargetBitmap_Records_First_Then_Frame_Is_Rasterized_For_Present_Scale()
	{
		var (visual, probe) = CreateNineGridVisual();
		var element = new Border { Width = 40, Height = 40, Background = new SolidColorBrush(Colors.White) };
		await UITestHelper.Load(element);
		ElementCompositionPreview.SetElementChildVisual(element, visual);

		// Its synchronous part draws the element, before the window gets to it.
		var render = new RenderTargetBitmap().RenderAsync(element);
		Assert.IsTrue(probe.PaintCount > 0, "The bitmap should have drawn the element first.");

		RenderFrame(visual, PresentScale);

		Assert.AreEqual(4f, probe.SeenScale, 1e-3f);
		await render;
	}

	// The window and the bitmap share recordings, so at the same scale neither makes the other record again.
	[TestMethod]
	public async Task When_Element_In_Window_Then_Rasterized_Once_For_Window_Scale()
	{
		var (visual, probe) = CreateNineGridVisual();
		var element = new Border { Width = 40, Height = 40, Background = new SolidColorBrush(Colors.White) };
		await UITestHelper.Load(element);
		ElementCompositionPreview.SetElementChildVisual(element, visual);
		await UITestHelper.WaitForRender();

		var displayScale = global::Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel;
		var expected = Math.Min(8, Math.Pow(2, Math.Ceiling(Math.Log2(displayScale))));
		Assert.AreEqual(expected, probe.SeenScale, 1e-3);

		var paintCount = probe.PaintCount;
		await new RenderTargetBitmap().RenderAsync(element);
		await UITestHelper.WaitForRender();

		Assert.AreEqual(expected, probe.SeenScale, 1e-3);
		Assert.AreEqual(paintCount, probe.PaintCount);
	}

	// The source of a visual surface is drawn inside the effect's offscreen pass, but its own recording starts at 1x
	// again, and the tree replays it.
	[TestMethod]
	public void When_Effect_Source_Is_Visual_Surface_Then_Its_Recording_Is_Rasterized_For_Present_Scale()
	{
		var compositor = Compositor.GetSharedCompositor();
		var (source, probe) = CreateNineGridVisual();
		var surface = compositor.CreateVisualSurface();
		surface.SourceVisual = source;
		surface.SourceSize = new Vector2(40, 40);
		var effect = new ColorMatrixEffect { Source = new CompositionEffectSourceParameter("source"), ColorMatrix = Matrix5x4.Identity };
		var brush = compositor.CreateEffectFactory(effect).CreateBrush()!;
		brush.SetSourceParameter("source", compositor.CreateSurfaceBrush(surface));

		Paint(brush, PresentScale);
		Assert.AreEqual(4f, probe.SeenScale, 1e-3f);

		RenderFrame(source, PresentScale);
		Assert.AreEqual(1, probe.PaintCount, "The recording is already made for this scale, so it should be replayed.");
	}

	private static (CompositionNineGridBrush NineGrid, ScaleProbeBrush Probe) CreateNineGrid()
	{
		var compositor = Compositor.GetSharedCompositor();
		var probe = new ScaleProbeBrush(compositor);
		var nineGrid = compositor.CreateNineGridBrush();
		nineGrid.Source = probe;
		nineGrid.SetInsets(4);
		return (nineGrid, probe);
	}

	private static void Paint(CompositionBrush brush, float? presentScale)
	{
		// Painted the way a frame records it: with the main window's backend, at identity, under the present scale.
		var recording = GetFactory().CreateRecording();
		if (presentScale is { } scale)
		{
			using var _ = CompositionBrush.SetPresentScale(scale);
			brush.TryPaint(recording, 1f, new Rect(0, 0, 40, 40));
		}
		else
		{
			brush.TryPaint(recording, 1f, new Rect(0, 0, 40, 40));
		}

		recording.Finish()?.Dispose();
	}

	private static void RenderFrame(Visual root, float presentScale)
	{
		var recording = GetFactory().CreateRecording();
		using (CompositionBrush.SetPresentScale(presentScale))
		{
			root.RenderRootVisual(recording, offsetOverride: null);
		}

		recording.Finish()?.Dispose();
	}

	private static IDrawingFactory GetFactory()
		=> Private.Infrastructure.TestServices.WindowHelper.XamlRoot!.VisualTree.RootElement!.Visual.CompositionTarget!.Renderer!;

	private static (SpriteVisual Visual, ScaleProbeBrush Probe) CreateNineGridVisual()
	{
		var (nineGrid, probe) = CreateNineGrid();
		var visual = nineGrid.Compositor.CreateSpriteVisual();
		visual.Brush = nineGrid;
		visual.Size = new Vector2(40, 40);
		return (visual, probe);
	}

	// Records the device pixels per unit of the session it is painted into.
	private sealed class ScaleProbeBrush : CompositionBrush
	{
		public ScaleProbeBrush(Compositor compositor) : base(compositor)
		{
		}

		public float SeenScale { get; private set; }

		public int PaintCount { get; private set; }

		internal override bool CanPaint() => true;

		internal override bool TryPaint(IDrawingSession session, float opacity, Rect bounds)
		{
			var m = session.TotalMatrix;
			PaintCount++;
			SeenScale = MathF.Sqrt((m.M11 * m.M11) + (m.M12 * m.M12));
			session.DrawRect(bounds, Colors.Red);
			return true;
		}
	}
}
#endif
