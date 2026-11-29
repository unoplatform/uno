#if __SKIA__
#nullable enable
using System;
using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Private.Infrastructure;
using SkiaSharp;
using Uno.Disposables;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
public class Given_ContentGenerationVisual
{
	[TestMethod]
	public void When_Subtree_Holds_Generation_Visual_Never_Collapses()
	{
		using var _ = CollapseImmediately();
		var compositor = TestServices.WindowHelper.XamlRoot.Compositor;
		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(100, 100);
		var banded = compositor.CreateContainerVisual();
		banded.Size = new Vector2(100, 100);
		var generation = new ContentGeneration(banded);
		var bands = new[] { new CountingVisual(compositor, generation, 0), new CountingVisual(compositor, generation, 20) };
		foreach (var band in bands)
		{
			banded.Children.InsertAtTop(band);
		}
		var plain = compositor.CreateContainerVisual();
		plain.Size = new Vector2(100, 100);
		plain.Children.InsertAtTop(CreateSquare(compositor, 40));
		root.Children.InsertAtTop(banded);
		root.Children.InsertAtTop(plain);

		Render(root);
		Render(root);

		Assert.IsFalse(root.HasCollapsedChildrenForTesting, "An ancestor of the bands keeps walking its children.");
		Assert.IsFalse(banded.HasCollapsedChildrenForTesting, "The bands' parent records them one by one.");
		Assert.IsTrue(plain.HasCollapsedChildrenForTesting, "A subtree without bands collapses (the thresholds are zero).");

		foreach (var band in bands)
		{
			banded.Children.Remove(band);
		}
		banded.Children.InsertAtTop(CreateSquare(compositor, 0));
		Render(root);

		Assert.IsTrue(root.HasCollapsedChildrenForTesting, "Without bands left, the subtree collapses again.");
	}

	[TestMethod]
	public void When_Generation_Advances_Every_Follower_Records_Once()
	{
		var compositor = TestServices.WindowHelper.XamlRoot.Compositor;
		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(100, 100);
		var generation = new ContentGeneration(root);
		var bands = new[] { new CountingVisual(compositor, generation, 0), new CountingVisual(compositor, generation, 20), new CountingVisual(compositor, generation, 40) };
		foreach (var band in bands)
		{
			root.Children.InsertAtTop(band);
		}

		Render(root);
		AssertPaints(bands, 1, 1, 1);

		Render(root);
		AssertPaints(bands, 1, 1, 1);

		generation.Advance();
		Render(root);
		AssertPaints(bands, 2, 2, 2);

		Render(root);
		AssertPaints(bands, 2, 2, 2);

		// A visual invalidated on its own as well as by the generation records once.
		compositor.InvalidateRender(bands[1]);
		generation.Advance();
		Render(root);
		AssertPaints(bands, 3, 3, 3);

		compositor.InvalidateRender(bands[2]);
		Render(root);
		AssertPaints(bands, 3, 3, 4);
	}

	[TestMethod]
	public void When_Culled_Follower_Records_When_Visible()
	{
		var compositor = TestServices.WindowHelper.XamlRoot.Compositor;
		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(100, 100);
		root.Clip = compositor.CreateInsetClip();
		var generation = new ContentGeneration(root);
		var visible = new CountingVisual(compositor, generation, 0);
		var follower = new CountingVisual(compositor, generation, 40);
		root.Children.InsertAtTop(visible);
		root.Children.InsertAtTop(follower);

		Render(root);
		AssertPaints([visible, follower], 1, 1);

		// Moved out of the clip: culled, it keeps its recording through the generation's advances.
		follower.Offset = new Vector3(0, 500, 0);
		Render(root);
		AssertPaints([visible, follower], 1, 1);

		generation.Advance();
		generation.Advance();
		Render(root);
		AssertPaints([visible, follower], 2, 1);

		// Back in view: a move keeps a recording, so only the stale generation records it again, once.
		follower.Offset = new Vector3(0, 40, 0);
		Render(root);
		AssertPaints([visible, follower], 2, 2);

		Render(root);
		AssertPaints([visible, follower], 2, 2);
	}

	[TestMethod]
	public void When_Generation_Advances_From_An_Order_Then_Only_The_Followers_From_It_Record()
	{
		var compositor = TestServices.WindowHelper.XamlRoot.Compositor;
		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(100, 100);
		var generation = new ContentGeneration(root);
		var bands = new[] { new CountingVisual(compositor, generation, 0, 0), new CountingVisual(compositor, generation, 20, 1), new CountingVisual(compositor, generation, 40, 2), new CountingVisual(compositor, generation, 60, 3) };
		foreach (var band in bands)
		{
			root.Children.InsertAtTop(band);
		}

		Render(root);
		AssertPaints(bands, 1, 1, 1, 1);

		generation.Advance(2);
		Render(root);
		AssertPaints(bands, 1, 1, 2, 2);

		// Several advances between two paints: each visual records once if any of them reached its order.
		generation.Advance(3);
		generation.Advance(1);
		Render(root);
		AssertPaints(bands, 1, 2, 3, 3);

		// The generation remembers 63 advances: none is lost, and none makes stale more than its orders.
		for (var i = 0; i < 63; i++)
		{
			generation.Advance(3);
		}
		Render(root);
		AssertPaints(bands, 1, 2, 3, 4);

		generation.Advance(0);
		for (var i = 0; i < 62; i++)
		{
			generation.Advance(3);
		}
		Render(root);
		AssertPaints(bands, 2, 3, 4, 5);

		// Past them, every visual that missed them records again: more than needed, never less.
		for (var i = 0; i < 64; i++)
		{
			generation.Advance(3);
		}
		Render(root);
		AssertPaints(bands, 3, 4, 5, 6);

		// A visual's order is its own: one removed and one added in its place leave the others' orders as they were.
		root.Children.Remove(bands[1]);
		var replacement = new CountingVisual(compositor, generation, 20, 1);
		root.Children.InsertAbove(replacement, bands[0]);
		Render(root);
		generation.Advance(2);
		Render(root);
		AssertPaints([bands[0], replacement, bands[2], bands[3]], 3, 1, 6, 7);
	}

	private static void AssertPaints(CountingVisual[] visuals, params int[] expected)
	{
		for (var i = 0; i < visuals.Length; i++)
		{
			Assert.AreEqual(expected[i], visuals[i].PaintCount, $"Recordings of visual {i}.");
		}
	}

	private static SpriteVisual CreateSquare(Compositor compositor, float y)
	{
		var square = compositor.CreateSpriteVisual();
		square.Size = new Vector2(10, 10);
		square.Offset = new Vector3(0, y, 0);
		square.Brush = compositor.CreateColorBrush(Colors.Red);
		return square;
	}

	private static void Render(Visual root)
	{
		using var surface = SKSurface.Create(new SKImageInfo(100, 100, SKColorType.Bgra8888, SKAlphaType.Premul));
		root.RenderRootVisual(new SkiaDrawingSession(surface.Canvas, new SkiaDrawingFactory()), null);
	}

	// Visuals read the thresholds when they are created.
	private static IDisposable CollapseImmediately()
	{
		var (enable, frames, count) = (Visual.EnablePictureCollapsingOptimization, Visual.PictureCollapsingOptimizationFrameThreshold, Visual.PictureCollapsingOptimizationVisualCountThreshold);
		(Visual.EnablePictureCollapsingOptimization, Visual.PictureCollapsingOptimizationFrameThreshold, Visual.PictureCollapsingOptimizationVisualCountThreshold) = (true, 0, 0);
		return Disposable.Create(() => (Visual.EnablePictureCollapsingOptimization, Visual.PictureCollapsingOptimizationFrameThreshold, Visual.PictureCollapsingOptimizationVisualCountThreshold) = (enable, frames, count));
	}

	private sealed class CountingVisual : ContentGenerationVisual
	{
		private readonly int _order;

		public CountingVisual(Compositor compositor, ContentGeneration generation, float y, int order = 0) : base(compositor, generation)
		{
			_order = order;
			Size = new Vector2(100, 10);
			Offset = new Vector3(0, y, 0);
		}

		internal override int GenerationOrder => _order;

		public int PaintCount { get; private set; }

		internal override void Paint(in PaintingSession session)
		{
			PaintCount++;
			session.Session.DrawRect(new Windows.Foundation.Rect(0, 0, 100, 10), Colors.Blue);
		}

		internal override bool CanPaint() => true;

		internal override bool PaintsWithinOwnSize => true;
	}
}
#endif
