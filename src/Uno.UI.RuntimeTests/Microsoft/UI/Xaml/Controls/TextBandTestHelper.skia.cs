#nullable enable

using System;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Renders a visual offscreen and compares the pixels, for the band tests: a banded text against one recording of it.
internal static class TextBandTestHelper
{
	internal delegate void PaintHandler(in Visual.PaintingSession session);

	// A visual that paints what its handler draws, for one recording of a whole text.
	internal sealed class PaintVisual : ContainerVisual
	{
		private readonly PaintHandler _paint;

		public PaintVisual(Compositor compositor, PaintHandler paint) : base(compositor) => _paint = paint;

		internal override void Paint(in PaintingSession session) => _paint(session);

		internal override bool CanPaint() => true;

		internal override bool PaintsWithinOwnSize => true;
	}

	// The pixels of the visual in the window, rendered offscreen with the renderer of the tree that holds inTree.
	// With mirrored, under a flip of the window's width: the flip an ancestor gives the visual.
	internal static async Task<byte[]> Render(Visual inTree, Visual visual, Windows.Foundation.Rect window, bool mirrored = false)
	{
		if (visual is PaintVisual)
		{
			visual.Compositor.InvalidateRender(visual);
		}
		var renderer = inTree.CompositionTarget!.Renderer!;
		var (width, height) = ((int)Math.Ceiling(window.Width), (int)Math.Ceiling(window.Height));
		using var texture = renderer.RenderOffscreen(width, height, session =>
		{
			session.Clear(Colors.Transparent);
			if (mirrored)
			{
				session.Translate(width, 0);
				session.Scale(-1, 1);
			}
			session.Translate(-(float)window.X, -(float)window.Y);
			visual.RenderRootVisual(session, offsetOverride: Vector2.Zero);
		});
		var image = await renderer.SnapshotAsync(texture);
		var pixels = new byte[width * height * 4];
		image.CopyPixels(pixels);
		(image as IDisposable)?.Dispose();
		return pixels;
	}

	// The pixels that differ: exactly under Skia; by more than one level per channel under WebGPU, whose batching of
	// same-colour glyphs can put two overlapping glyphs one level apart between two recordings that batch differently.
	internal static int CountDifferences(byte[] actual, byte[] expected)
	{
		Assert.AreEqual(expected.Length, actual.Length);
		var tolerance = RuntimeTestsBackendHelper.CurrentBackend == RuntimeTestBackends.WebGpu ? 1 : 0;
		var differences = 0;
		for (var i = 0; i < actual.Length; i += 4)
		{
			if (Math.Abs(actual[i] - expected[i]) > tolerance
				|| Math.Abs(actual[i + 1] - expected[i + 1]) > tolerance
				|| Math.Abs(actual[i + 2] - expected[i + 2]) > tolerance
				|| Math.Abs(actual[i + 3] - expected[i + 3]) > tolerance)
			{
				differences++;
			}
		}
		return differences;
	}
}
