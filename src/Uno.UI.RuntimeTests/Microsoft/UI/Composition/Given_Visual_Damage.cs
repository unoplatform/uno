using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Uno.UI;
using Microsoft.UI;
using Windows.UI;

#if __SKIA__
using System;
using System.Collections.Generic;
using Microsoft.UI.Composition.Interactions;
using Uno.UI.Composition;
using Uno.UI.Helpers;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
public class Given_Visual_Damage
{
	// Damage-region rendering only repaints the regions reported as damaged, so every change that alters
	// what a visual contributes to the frame has to report one. Growing an ancestor's clip reveals part of
	// a child whose own content and transform are untouched; if that isn't reported, the revealed pixels
	// keep the previous frame's content until something else happens to damage them (e.g. a hover state).
	// Controls that re-clip on every arrange (a virtualizing rows panel sizing its clip to the content
	// height) hit this whenever the clip grows.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Ancestor_Clip_Grows_Then_Revealed_Region_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var child = compositor.CreateSpriteVisual();
		child.Brush = compositor.CreateColorBrush(Colors.Magenta);
		child.Size = new Vector2(100, 100);
		root.Children.InsertAtTop(child);

		// Clip away the bottom half of the child.
		root.Clip = compositor.CreateRectangleClip(top: 0, left: 0, bottom: 50, right: 100);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);

		damage.Reset();

		// The only change: the clip grows to reveal the bottom half.
		root.Clip = compositor.CreateRectangleClip(top: 0, left: 0, bottom: 100, right: 100);
		RenderFrame(root, damage);

		Assert.IsFalse(
			damage.IsEmpty,
			"Growing the clip reported no damage, so the revealed strip would keep the previous frame's pixels.");

		using var reported = SnapshotDamage(damage);

		Assert.IsTrue(
			reported.Bounds.Bottom >= 98,
			$"Damage does not cover the revealed strip down to y=100 (damage bounds: {reported.Bounds}).");

		// Reporting the whole surface would satisfy the assertions above while erasing the point of
		// partial repaint, so bound the reported region to the child plus antialiasing slack.
		Assert.IsTrue(
			reported.Bounds.Right <= 140,
			$"Damage is far wider than the revealed strip, partial repaint is being defeated (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// The copy is drawn first and re-records the source's changed content, but reports no damage for the source itself.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Surface_Source_Repaints_Then_Its_Own_Region_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var source = compositor.CreateSpriteVisual();
		source.Brush = compositor.CreateColorBrush(Colors.Magenta);
		source.Size = new Vector2(50, 50);
		source.Offset = new Vector3(120, 0, 0);

		var surface = compositor.CreateVisualSurface();
		surface.SourceVisual = source;
		surface.SourceSize = new Vector2(50, 50);
		var copy = compositor.CreateSpriteVisual();
		copy.Brush = compositor.CreateSurfaceBrush(surface);
		copy.Size = new Vector2(50, 50);

		root.Children.InsertAtTop(copy);
		root.Children.InsertAtTop(source);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);
		RenderFrame(root, damage);
		damage.Reset();

		source.Brush = compositor.CreateColorBrush(Colors.Green);
		// The copy has to be drawn again for its walk to come before the source's.
		copy.Brush = compositor.CreateSurfaceBrush(surface);
		RenderFrame(root, damage);

		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(
			reported.Bounds.Right >= 168,
			$"The source's own area isn't damaged, so it would keep its previous color on screen (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// The same with the changed visual below a shadow that is drawn from a recording: the frame has to walk that subtree
	// again even though the copy's walk has already recorded it, or nothing reports the change.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Surface_Source_With_Shadow_Fallback_Repaints_Then_Its_Own_Region_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var source = compositor.CreateContainerVisual();
		source.Size = new Vector2(60, 60);
		source.Offset = new Vector3(120, 0, 0);
		source.ShadowState = new Uno.UI.Composition.Composition.ShadowState(0, 4, 4, 4, Colors.Black);

		// A projection has no analytic silhouette, which forces the shadow onto the recording.
		var projected = compositor.CreateSpriteVisual();
		projected.Brush = compositor.CreateColorBrush(Colors.Magenta);
		projected.Size = new Vector2(10, 10);
		projected.TransformMatrix = new Matrix4x4(
			1, 0, 0, -0.001f,
			0, 1, 0, 0,
			0, 0, 1, 0,
			0, 0, 0, 1);
		source.Children.InsertAtTop(projected);

		var changing = compositor.CreateSpriteVisual();
		changing.Brush = compositor.CreateColorBrush(Colors.Magenta);
		changing.Size = new Vector2(20, 20);
		changing.Offset = new Vector3(20, 20, 0);
		source.Children.InsertAtTop(changing);

		var surface = compositor.CreateVisualSurface();
		surface.SourceVisual = source;
		surface.SourceSize = new Vector2(60, 60);
		var copy = compositor.CreateSpriteVisual();
		copy.Brush = compositor.CreateSurfaceBrush(surface);
		copy.Size = new Vector2(60, 60);

		root.Children.InsertAtTop(copy);
		root.Children.InsertAtTop(source);

		using var damage = new DamageRegion();
		for (var frame = 0; frame < 3; frame++)
		{
			damage.Reset();
			RenderFrame(root, damage);
		}

		Assert.IsNotNull(source.ShadowFallbackContentForTesting, "The source should have been drawn through the shadow fallback recording.");

		changing.Brush = compositor.CreateColorBrush(Colors.Green);
		damage.Reset();
		RenderFrame(root, damage);

		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(
			reported.FillContains(new Vector2(150, 30)),
			$"The changed visual's own area isn't damaged, so it would keep its previous color on screen (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// Same bounds, different clip shape: only the corner radii change, so a comparison of the clip's
	// bounding box sees nothing while the corners must in fact be repainted. The subtree is also forced to
	// be collapsed into a cached children picture first, since descendants are not walked at all then and
	// nothing would get the chance to report the damage.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Clip_Shape_Changes_Within_Same_Bounds_Then_It_Is_Damaged()
	{
#if __SKIA__
		var frameThreshold = FeatureConfiguration.Rendering.VisualSubtreeSkippingOptimizationCleanFramesThreshold;
		var countThreshold = FeatureConfiguration.Rendering.VisualSubtreeSkippingOptimizationVisualCountThreshold;
		var enabled = FeatureConfiguration.Rendering.EnableVisualSubtreeSkippingOptimization;

		try
		{
			// Force the collapsing optimization to apply to this small tree immediately.
			FeatureConfiguration.Rendering.EnableVisualSubtreeSkippingOptimization = true;
			FeatureConfiguration.Rendering.VisualSubtreeSkippingOptimizationCleanFramesThreshold = 1;
			FeatureConfiguration.Rendering.VisualSubtreeSkippingOptimizationVisualCountThreshold = 1;

			var compositor = Compositor.GetSharedCompositor();

			var root = compositor.CreateContainerVisual();
			root.Size = new Vector2(200, 200);

			var child = compositor.CreateSpriteVisual();
			child.Brush = compositor.CreateColorBrush(Colors.Magenta);
			child.Size = new Vector2(100, 100);
			root.Children.InsertAtTop(child);

			root.Clip = compositor.CreateRectangleClip(left: 0, top: 0, right: 100, bottom: 100);

			using var damage = new DamageRegion();

			// Render enough unchanged frames for the subtree to be cached.
			for (var i = 0; i < 5; i++)
			{
				RenderFrame(root, damage);
				damage.Reset();
			}

			// Identical bounds, rounded corners: the corner pixels are no longer inside the clip.
			var radius = new Vector2(50, 50);
			root.Clip = compositor.CreateRectangleClip(0, 0, 100, 100, radius, radius, radius, radius);
			RenderFrame(root, damage);

			Assert.IsFalse(
				damage.IsEmpty,
				"A clip whose shape changed within unchanged bounds reported no damage, so the clipped-away corners would keep the previous frame's pixels.");
		}
		finally
		{
			FeatureConfiguration.Rendering.EnableVisualSubtreeSkippingOptimization = enabled;
			FeatureConfiguration.Rendering.VisualSubtreeSkippingOptimizationCleanFramesThreshold = frameThreshold;
			FeatureConfiguration.Rendering.VisualSubtreeSkippingOptimizationVisualCountThreshold = countThreshold;
		}
#else
		await Task.CompletedTask;
#endif
	}

	// A scroll damages every moved visual at both its old and its new position, frame after frame. Once it
	// stops, nothing moves any more and the region has to fall silent: a visual that kept reporting itself
	// would repaint the whole scroll port forever, and one that under-reported while moving would leave the
	// vacated pixels stale.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Visual_Stops_Moving_Then_Damage_Falls_Silent()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		// The moved visual is an ancestor, as it is when a scroll translates a content presenter: the child's
		// own paint is never invalidated, which is what puts it on the moved-but-unchanged damage path.
		var mover = compositor.CreateContainerVisual();
		mover.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(mover);

		var child = compositor.CreateSpriteVisual();
		child.Brush = compositor.CreateColorBrush(Colors.Magenta);
		child.Size = new Vector2(100, 50);
		mover.Children.InsertAtTop(child);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);
		damage.Reset();

		// Scrolling: the subtree moves every frame.
		for (var y = 20f; y <= 60f; y += 20f)
		{
			var previousTop = y - 20f;
			mover.Offset = new Vector3(0, y, 0);
			RenderFrame(root, damage);

			using var moving = SnapshotDamage(damage);
			Assert.IsFalse(moving.IsEmpty, $"A visual that moved to y={y} reported no damage.");

			// Both positions must be covered, or one of them keeps the previous frame's pixels.
			Assert.IsTrue(
				moving.Bounds.Top <= previousTop && moving.Bounds.Bottom >= y + 50,
				$"Damage does not span the vacated and the new position ([{previousTop}, {y + 50}] expected, got {moving.Bounds}).");

			// The two positions overlap here, and overlapping contributions are appended to one path under the
			// nonzero fill rule — a wrong contour direction would cancel them into a hole Bounds cannot see.
			Assert.IsTrue(moving.FillContains(new Vector2(50, y)), $"The overlap of the two positions is a hole (damage bounds: {moving.Bounds}).");
		}

		// Scrolling stopped. Nothing moves, so no frame from here on may report anything — and the region is
		// deliberately not reset between these frames, so a single stuck contribution would fail every one.
		for (var frame = 0; frame < 3; frame++)
		{
			RenderFrame(root, damage);
			Assert.IsTrue(
				damage.IsEmpty,
				$"Frame {frame} after the movement stopped still reported damage, so a still frame would keep repainting.");
		}
#else
		await Task.CompletedTask;
#endif
	}

	// A RedirectVisual paints its Source's whole subtree at its own location, but the Source visual itself is
	// typically a non-painting container (an element visual leaves the painting to its children). If the
	// redirect reports that it paints nothing, its region is never damaged: the mirrored content shows up
	// only on a full repaint (a window resize) and never follows the source afterwards.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24193")]
	public async Task When_RedirectVisual_Repaints_Then_Its_Own_Region_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var source = compositor.CreateContainerVisual();
		source.Size = new Vector2(50, 50);
		root.Children.InsertAtTop(source);

		var sourceContent = compositor.CreateSpriteVisual();
		sourceContent.Brush = compositor.CreateColorBrush(Colors.Magenta);
		sourceContent.Size = new Vector2(50, 50);
		source.Children.InsertAtTop(sourceContent);

		var redirect = compositor.CreateRedirectVisual(source);
		redirect.Size = new Vector2(50, 50);
		redirect.Offset = new Vector3(100, 0, 0);
		root.Children.InsertAtTop(redirect);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);

		// Nothing in the scene changed, but a RedirectVisual repaints on every frame, so the region it
		// mirrors into must be reported every frame too.
		damage.Reset();
		RenderFrame(root, damage);

		using var reported = SnapshotDamage(damage);

		Assert.IsFalse(
			reported.IsEmpty,
			"A RedirectVisual reported no damage, so the region it mirrors into would keep the previous frame's pixels.");

		Assert.IsTrue(
			reported.Bounds.Left <= 102 && reported.Bounds.Right >= 148,
			$"Damage does not cover the redirect's own region at x=100..150 (damage bounds: {reported.Bounds}).");

		// Falling back to the whole surface would satisfy the assertion above while defeating partial
		// repaint, so bound the reported region to the mirrored content plus antialiasing slack.
		Assert.IsTrue(
			reported.Bounds.Left >= 90 && reported.Bounds.Right <= 160,
			$"Damage is far wider than the mirrored content, partial repaint is being defeated (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// BorderVisual is the visual that the moved-visual fast path actually applies to: it has an exact content
	// path (so it would otherwise take the expensive branch) and guarantees it paints within its Size (so the
	// cheap branch is allowed to answer for it). Moving it must still damage both positions in full.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Visual_With_Content_Path_Moves_Then_Both_Positions_Are_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var mover = compositor.CreateContainerVisual();
		mover.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(mover);

		var border = compositor.CreateBorderVisual();
		border.Size = new Vector2(100, 50);
		border.BackgroundBrush = compositor.CreateColorBrush(Colors.Magenta);
		mover.Children.InsertAtTop(border);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);
		damage.Reset();

		// Only the ancestor moves, so the border's own paint is untouched — the moved-but-unchanged path.
		mover.Offset = new Vector3(0, 100, 0);
		RenderFrame(root, damage);

		using var moved = SnapshotDamage(damage);

		Assert.IsTrue(
			moved.Bounds.Top <= 0 && moved.Bounds.Bottom >= 150,
			$"Damage does not span the vacated (0-50) and the new (100-150) position (got {moved.Bounds}).");

		// Interiors, not just the bounding box: contributions are appended to one path under the nonzero fill
		// rule, so a wrong contour direction would union into a hole that Bounds cannot see.
		Assert.IsTrue(moved.FillContains(new Vector2(50, 25)), $"The vacated region has a hole (damage bounds: {moved.Bounds}).");
		Assert.IsTrue(moved.FillContains(new Vector2(50, 125)), $"The new region has a hole (damage bounds: {moved.Bounds}).");

		// Still a partial repaint, not the whole surface.
		Assert.IsTrue(
			moved.Bounds.Right <= 140,
			$"Damage is far wider than the moved visual, partial repaint is being defeated (got {moved.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// Rect contributions are merged into a running rect to keep the clip cheap, which is free while scrolling
	// because every moved visual lands in the same port. A frame that also damages something elsewhere — a
	// progress ring, a caret — must not have the two merged, or everything between them repaints as well.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Damage_Is_Far_Apart_Then_It_Is_Not_Merged()
	{
#if __SKIA__
		using var damage = new DamageRegion();

		// A scroll port's worth of overlapping contributions, as a moved subtree produces.
		for (var y = 0f; y < 200; y += 10)
		{
			damage.UnionRect(new Rect(0, y, 100, 20));
		}

		// Something small animating in the opposite corner.
		damage.UnionRect(new Rect(900, 900, 20, 20));

		using var reported = SnapshotDamage(damage, frameSize: 1000);

		Assert.IsTrue(reported.FillContains(new Vector2(50, 100)), $"The scroll port is not damaged (damage bounds: {reported.Bounds}).");
		Assert.IsTrue(reported.FillContains(new Vector2(910, 910)), $"The far region is not damaged (damage bounds: {reported.Bounds}).");
		Assert.IsFalse(
			reported.FillContains(new Vector2(500, 500)),
			$"The empty space between the two regions was damaged, so they were merged into one box (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// A ShapeVisual is bounded by its shapes, not by its Size, so it answers the moved-visual question through
	// its own TryGetLocalContentBounds override. Its content is deliberately smaller than the visual here: the
	// reported region has to cover what is painted without being widened to the whole visual or to the clip.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Shape_Visual_Moves_Then_Damage_Covers_Its_Shapes()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var mover = compositor.CreateContainerVisual();
		mover.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(mover);

		var shapeVisual = compositor.CreateShapeVisual();
		shapeVisual.Size = new Vector2(160, 60);

		var geometry = compositor.CreateRoundedRectangleGeometry();
		geometry.Offset = new Vector2(20, 10);
		geometry.Size = new Vector2(60, 30);

		var shape = compositor.CreateSpriteShape(geometry);
		shape.FillBrush = compositor.CreateColorBrush(Colors.Magenta);
		shapeVisual.Shapes.Add(shape);
		mover.Children.InsertAtTop(shapeVisual);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);
		damage.Reset();

		mover.Offset = new Vector3(0, 100, 0);
		RenderFrame(root, damage);

		using var reported = SnapshotDamage(damage);

		// The shape sits at (20,10)-(80,40) locally, so its centre is (50,25) before the move and (50,125) after.
		Assert.IsTrue(reported.FillContains(new Vector2(50, 25)), $"The vacated shape is not covered (damage bounds: {reported.Bounds}).");
		Assert.IsTrue(reported.FillContains(new Vector2(50, 125)), $"The moved shape is not covered (damage bounds: {reported.Bounds}).");

		// Falling back to the visual's Size, or worse to the clip, would reach well past the shape's 80px right edge.
		Assert.IsTrue(
			reported.Bounds.Right <= 120,
			$"Damage covers far more than the shape, so it was not bounded by the shape (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// A real scroll contributes two rects per moved visual, so a list frame runs well past the point where the
	// region stops keeping every contribution as its own contour and starts collapsing them to a bounding rect.
	// Collapsing is only ever allowed to report more, never less: every vacated and every new position has to
	// survive it.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Many_Visuals_Move_Then_Collapsed_Damage_Is_A_Superset()
	{
#if __SKIA__
		const int ItemCount = 8;
		const float ItemHeight = 20;
		const float Delta = 5;

		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var mover = compositor.CreateContainerVisual();
		mover.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(mover);

		for (var i = 0; i < ItemCount; i++)
		{
			var item = compositor.CreateSpriteVisual();
			item.Brush = compositor.CreateColorBrush(Colors.Magenta);
			item.Size = new Vector2(100, ItemHeight);
			item.Offset = new Vector3(0, i * ItemHeight, 0);
			mover.Children.InsertAtTop(item);
		}

		using var damage = new DamageRegion();
		RenderFrame(root, damage);
		damage.Reset();

		mover.Offset = new Vector3(0, Delta, 0);
		RenderFrame(root, damage);

		using var reported = SnapshotDamage(damage);

		for (var i = 0; i < ItemCount; i++)
		{
			var centre = i * ItemHeight + ItemHeight / 2;
			Assert.IsTrue(
				reported.FillContains(new Vector2(50, centre)),
				$"Item {i} vacated y={centre}, which is not covered (damage bounds: {reported.Bounds}).");
			Assert.IsTrue(
				reported.FillContains(new Vector2(50, centre + Delta)),
				$"Item {i} moved to y={centre + Delta}, which is not covered (damage bounds: {reported.Bounds}).");
		}

		// The items are 100 wide, so collapsing must not have grown the region across the whole frame.
		Assert.IsTrue(
			reported.Bounds.Right <= 140,
			$"Collapsing widened the damage far beyond the moved items (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// Hiding a visual takes its whole subtree off the frame, but the render walk never enters a hidden subtree, so
	// the area its descendants painted is repainted only if hiding reports it. A container paints nothing itself,
	// so its own last-rendered bounds can't stand in for its children's.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Container_Is_Hidden_Then_Its_Descendants_Are_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var target = new DamageRecorder();
		root.CompositionTarget = target;

		var container = compositor.CreateContainerVisual();
		container.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(container);

		var child = compositor.CreateSpriteVisual();
		child.Brush = compositor.CreateColorBrush(Colors.Magenta);
		child.Size = new Vector2(50, 50);
		child.Offset = new Vector3(100, 100, 0);
		container.Children.InsertAtTop(child);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);
		damage.Reset();

		container.IsVisible = false;
		RenderFrame(root, damage);

		// Hiding may report straight to the target or through the next frame's walk; either repaints the area.
		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(
			target.Damage.Exists(r => r.Contains(new Point(125, 125))) || reported.FillContains(new Vector2(125, 125)),
			"Hiding a container reported no damage for its child, so the child's pixels would stay on screen.");
#else
		await Task.CompletedTask;
#endif
	}

	// Scrolling moves a stable subtree without changing it, so it is replayed from its cached children picture and its
	// descendants are not walked: their last-rendered bounds stay where they were before the scroll. Removing that
	// subtree (navigating away from the scrolled page) must still damage where it was painted last.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25478")]
	public async Task When_Scrolled_Collapsed_Subtree_Is_Removed_Then_Its_Current_Area_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var target = new DamageRecorder();
		root.CompositionTarget = target;

		var page = compositor.CreateContainerVisual();
		page.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(page);

		var scroller = compositor.CreateContainerVisual();
		scroller.Size = new Vector2(200, 200);
		page.Children.InsertAtTop(scroller);

		var content = compositor.CreateContainerVisual();
		content.Size = new Vector2(200, 200);
		scroller.Children.InsertAtTop(content);

		// Enough visuals for the content to qualify for collapsing.
		for (var i = 0; i < Visual.PictureCollapsingOptimizationVisualCountThreshold; i++)
		{
			var filler = compositor.CreateSpriteVisual();
			filler.Brush = compositor.CreateColorBrush(Colors.Magenta);
			filler.Size = new Vector2(1, 1);
			content.Children.InsertAtTop(filler);
		}

		var marker = compositor.CreateSpriteVisual();
		marker.Brush = compositor.CreateColorBrush(Colors.Magenta);
		marker.Size = new Vector2(20, 20);
		marker.Offset = new Vector3(10, 10, 0);
		content.Children.InsertAtTop(marker);

		using var damage = new DamageRegion();
		for (var frame = 0; frame <= Visual.PictureCollapsingOptimizationFrameThreshold + 5; frame++)
		{
			damage.Reset();
			RenderFrame(root, damage);
		}

		// Moving the scroller invalidates its ancestors, so the scroller, whose children are stable, is the one collapsed next.
		scroller.Offset = new Vector3(0, 1, 0);
		damage.Reset();
		RenderFrame(root, damage);

		// Scrolled: the scroller's children are replayed at their new placement without walking the marker.
		scroller.Offset = new Vector3(0, 100, 0);
		damage.Reset();
		RenderFrame(root, damage);

		// Walked instead, the marker would record its new bounds and the removal would pass without the fix.
		Assert.IsNotNull(scroller.ChildrenContentForTesting, "The scrolled content should have been collapsed and replayed, not walked.");

		damage.Reset();
		target.Damage.Clear();
		root.Children.Remove(page);
		RenderFrame(root, damage);

		// The marker was last painted at (10, 110)-(30, 130).
		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(
			target.Damage.Exists(r => r.Contains(new Point(20, 120))) || reported.FillContains(new Vector2(20, 120)),
			$"Removing the scrolled page did not damage where its content was last painted (target damage: {string.Join(", ", target.Damage)}).");
#else
		await Task.CompletedTask;
#endif
	}

	// A reordered child keeps its place and content, so only the move itself can report that the overlap changes.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26952")]
	public async Task When_Child_Is_Moved_Then_Its_Area_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var target = new DamageRecorder();
		root.CompositionTarget = target;

		var bottom = compositor.CreateSpriteVisual();
		bottom.Brush = compositor.CreateColorBrush(Colors.Red);
		bottom.Size = new Vector2(60, 40);
		root.Children.InsertAtTop(bottom);

		var top = compositor.CreateSpriteVisual();
		top.Brush = compositor.CreateColorBrush(Colors.Blue);
		top.Size = new Vector2(60, 40);
		top.Offset = new Vector3(40, 0, 0);
		root.Children.InsertAtTop(top);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);
		damage.Reset();
		RenderFrame(root, damage);

		damage.Reset();
		target.Damage.Clear();
		root.Children.Move(bottom, null);
		RenderFrame(root, damage);

		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(
			target.Damage.Exists(r => r.Contains(new Point(50, 20))) || reported.FillContains(new Vector2(50, 20)),
			$"Moving a child to the top did not damage the overlap (target damage: {string.Join(", ", target.Damage)}, frame damage: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// The drop-shadow fallback (taken when the shadow can't be computed analytically, here because a descendant is
	// projected) replays its own recording of the subtree under a scroll, so the subtree isn't walked either.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25478")]
	public async Task When_Scrolled_Shadow_Fallback_Subtree_Is_Removed_Then_Its_Current_Area_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var target = new DamageRecorder();
		root.CompositionTarget = target;

		var page = compositor.CreateContainerVisual();
		page.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(page);

		var scroller = compositor.CreateContainerVisual();
		scroller.Size = new Vector2(200, 200);
		page.Children.InsertAtTop(scroller);

		var content = compositor.CreateContainerVisual();
		content.Size = new Vector2(200, 200);
		content.ShadowState = new Uno.UI.Composition.Composition.ShadowState(0, 4, 4, 4, Colors.Black);
		scroller.Children.InsertAtTop(content);

		var projected = compositor.CreateSpriteVisual();
		projected.Brush = compositor.CreateColorBrush(Colors.Magenta);
		projected.Size = new Vector2(20, 20);
		projected.Offset = new Vector3(40, 10, 0);
		projected.TransformMatrix = new Matrix4x4(
			1, 0, 0, -0.001f,
			0, 1, 0, 0,
			0, 0, 1, 0,
			0, 0, 0, 1);
		content.Children.InsertAtTop(projected);

		var marker = compositor.CreateSpriteVisual();
		marker.Brush = compositor.CreateColorBrush(Colors.Magenta);
		marker.Size = new Vector2(20, 20);
		marker.Offset = new Vector3(10, 10, 0);
		content.Children.InsertAtTop(marker);

		using var damage = new DamageRegion();
		for (var frame = 0; frame < 3; frame++)
		{
			damage.Reset();
			RenderFrame(root, damage);
		}

		scroller.Offset = new Vector3(0, 100, 0);
		damage.Reset();
		RenderFrame(root, damage);

		Assert.IsNotNull(content.ShadowFallbackContentForTesting, "The content should have been drawn through the shadow fallback recording.");

		damage.Reset();
		target.Damage.Clear();
		root.Children.Remove(page);
		RenderFrame(root, damage);

		// The marker was last painted at (10, 110)-(30, 130).
		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(
			target.Damage.Exists(r => r.Contains(new Point(20, 120))) || reported.FillContains(new Vector2(20, 120)),
			$"Removing the scrolled page did not damage where its shadowed content was last painted (target damage: {string.Join(", ", target.Damage)}).");
#else
		await Task.CompletedTask;
#endif
	}

	// A gradient border brush forces the drop-shadow fallback, whose shadow reaches past the rounded outline.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28287")]
	public async Task When_Rounded_Shadow_Fallback_Is_Scrolled_Then_Its_Shadow_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var scroller = compositor.CreateContainerVisual();
		scroller.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(scroller);

		var brush = compositor.CreateLinearGradientBrush();
		brush.ColorStops.Add(compositor.CreateColorGradientStop(0, Colors.Magenta));
		brush.ColorStops.Add(compositor.CreateColorGradientStop(1, Colors.Magenta));

		var border = compositor.CreateBorderVisual();
		border.Size = new Vector2(100, 40);
		border.Offset = new Vector3(50, 20, 0);
		border.CornerRadius = new CornerRadius(8);
		border.BorderThickness = new Thickness(1);
		border.BorderBrush = brush;
		border.ShadowState = new Uno.UI.Composition.Composition.ShadowState(0, 8, 4, 4, Colors.Black);
		scroller.Children.InsertAtTop(border);

		using var damage = new DamageRegion();
		for (var frame = 0; frame < 3; frame++)
		{
			damage.Reset();
			RenderFrame(root, damage);
		}

		scroller.Offset = new Vector3(0, 100, 0);
		damage.Reset();
		RenderFrame(root, damage);

		Assert.IsNotNull(border.ShadowFallbackContentForTesting, "The border should have been drawn through the shadow fallback recording.");

		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(reported.FillContains(new Vector2(100, 66)), $"The vacated shadow was not damaged (damage bounds: {reported.Bounds}).");
		Assert.IsTrue(reported.FillContains(new Vector2(100, 166)), $"The new shadow was not damaged (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28287")]
	public async Task When_Shadow_Fallback_Content_Grows_Then_Is_Scrolled_Then_Its_Grown_Area_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var scroller = compositor.CreateContainerVisual();
		scroller.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(scroller);

		var content = compositor.CreateContainerVisual();
		content.Size = new Vector2(200, 200);
		content.ShadowState = new Uno.UI.Composition.Composition.ShadowState(0, 8, 4, 4, Colors.Black);
		scroller.Children.InsertAtTop(content);

		var brush = compositor.CreateLinearGradientBrush();
		brush.ColorStops.Add(compositor.CreateColorGradientStop(0, Colors.Magenta));
		brush.ColorStops.Add(compositor.CreateColorGradientStop(1, Colors.Magenta));

		var child = compositor.CreateBorderVisual();
		child.Size = new Vector2(100, 20);
		child.Offset = new Vector3(50, 10, 0);
		child.BackgroundBrush = brush;
		content.Children.InsertAtTop(child);

		using var damage = new DamageRegion();
		for (var frame = 0; frame < 3; frame++)
		{
			damage.Reset();
			RenderFrame(root, damage);
		}

		child.Size = new Vector2(100, 80);
		damage.Reset();
		RenderFrame(root, damage);

		Assert.IsNotNull(content.ShadowFallbackContentForTesting, "The content should have been drawn through the shadow fallback recording.");

		scroller.Offset = new Vector3(0, 120, 0);
		damage.Reset();
		RenderFrame(root, damage);

		// Inside the grown child, below what it covered before growing.
		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(reported.FillContains(new Vector2(100, 70)), $"The vacated grown area was not damaged (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// A new shadow over an unchanged recording must not be damaged with the previous shadow's extent.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28287")]
	public async Task When_Shadow_Fallback_Shadow_Changes_Then_Is_Scrolled_Then_Its_New_Extent_Is_Damaged()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var scroller = compositor.CreateContainerVisual();
		scroller.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(scroller);

		var brush = compositor.CreateLinearGradientBrush();
		brush.ColorStops.Add(compositor.CreateColorGradientStop(0, Colors.Magenta));
		brush.ColorStops.Add(compositor.CreateColorGradientStop(1, Colors.Magenta));

		var border = compositor.CreateBorderVisual();
		border.Size = new Vector2(100, 20);
		border.Offset = new Vector3(50, 10, 0);
		border.BackgroundBrush = brush;
		border.ShadowState = new Uno.UI.Composition.Composition.ShadowState(0, 8, 4, 4, Colors.Black);
		scroller.Children.InsertAtTop(border);

		using var damage = new DamageRegion();
		for (var frame = 0; frame < 3; frame++)
		{
			damage.Reset();
			RenderFrame(root, damage);
		}

		border.ShadowState = new Uno.UI.Composition.Composition.ShadowState(0, 60, 4, 4, Colors.Black);
		scroller.Offset = new Vector3(0, 100, 0);
		damage.Reset();
		RenderFrame(root, damage);

		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(reported.FillContains(new Vector2(100, 190)), $"The new shadow extent was not damaged (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// A visual that repaints every frame changes without raising any of the flags that invalidate a cached children
	// picture. Once its subtree is stable long enough to be collapsed into one, it would no longer be walked: frozen
	// on screen and never damaged again. Painting it has to keep its ancestors from collapsing.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Live_Visual_Is_In_A_Stable_Subtree_Then_It_Keeps_Reporting_Damage()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var source = compositor.CreateSpriteVisual();
		source.Brush = compositor.CreateColorBrush(Colors.Magenta);
		source.Size = new Vector2(10, 10);
		root.Children.InsertAtTop(source);

		// Enough static visuals that the subtree qualifies for collapsing once it has been stable long enough.
		for (var i = 0; i < Visual.PictureCollapsingOptimizationVisualCountThreshold; i++)
		{
			var filler = compositor.CreateSpriteVisual();
			filler.Brush = compositor.CreateColorBrush(Colors.Magenta);
			filler.Size = new Vector2(1, 1);
			root.Children.InsertAtTop(filler);
		}

		// A RedirectVisual repaints on every frame.
		var redirect = compositor.CreateRedirectVisual(source);
		redirect.Size = new Vector2(10, 10);
		redirect.Offset = new Vector3(150, 150, 0);
		root.Children.InsertAtTop(redirect);

		using var damage = new DamageRegion();
		for (var frame = 0; frame <= Visual.PictureCollapsingOptimizationFrameThreshold + 5; frame++)
		{
			damage.Reset();
			RenderFrame(root, damage);
		}

		using var reported = SnapshotDamage(damage);
		Assert.IsTrue(
			reported.FillContains(new Vector2(155, 155)),
			$"The live visual stopped reporting damage once its subtree was stable (damage bounds: {reported.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// A visual moved by its own translation (Offset; ArrangeOffset, set by arrange; AnchorPoint, set by scrolling) keeps
	// its recording, so its damage can't come from a re-record: the move itself must damage both placements.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[DataRow("Offset")]
	[DataRow("ArrangeOffset")]
	[DataRow("AnchorPoint")]
	public async Task When_Visual_Is_Translated_Then_It_Keeps_Its_Recording_And_Damages_Both_Positions(string property)
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var border = compositor.CreateBorderVisual();
		border.Size = new Vector2(100, 50);
		border.BackgroundBrush = compositor.CreateColorBrush(Colors.Magenta);
		root.Children.InsertAtTop(border);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);
		damage.Reset();

		var recorded = border.RecordedContentForTesting;
		Assert.IsNotNull(recorded, "The first frame should record the border's content.");

		switch (property)
		{
			case "Offset":
				border.Offset = new Vector3(0, 100, 0);
				break;
			case "ArrangeOffset":
				border.ArrangeOffset = new Vector3(0, 100, 0);
				break;
			default:
				border.AnchorPoint = new Vector2(0, 100);
				break;
		}

		RenderFrame(root, damage);

		Assert.AreSame(recorded, border.RecordedContentForTesting, $"Changing {property} re-recorded the border's content.");

		using var moved = SnapshotDamage(damage);
		Assert.IsTrue(moved.FillContains(new Vector2(50, 25)), $"The vacated region is not damaged (damage bounds: {moved.Bounds}).");
		Assert.IsTrue(moved.FillContains(new Vector2(50, 125)), $"The new region is not damaged (damage bounds: {moved.Bounds}).");
		Assert.IsTrue(
			moved.Bounds.Right <= 140,
			$"Damage is far wider than the moved visual, partial repaint is being defeated (got {moved.Bounds}).");
#else
		await Task.CompletedTask;
#endif
	}

	// Scale is not a translation: brushes and flattened geometry are rasterized at the scale they are drawn under, so
	// a recording kept across a zoom would come out blurry or coarse.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Visual_Is_Scaled_Then_It_Is_Re_Recorded()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);

		var border = compositor.CreateBorderVisual();
		border.Size = new Vector2(100, 50);
		border.BackgroundBrush = compositor.CreateColorBrush(Colors.Magenta);
		root.Children.InsertAtTop(border);

		using var damage = new DamageRegion();
		RenderFrame(root, damage);

		var recorded = border.RecordedContentForTesting;
		Assert.IsNotNull(recorded, "The first frame should record the border's content.");

		border.Scale = new Vector3(1.5f, 1.5f, 1);
		RenderFrame(root, damage);

		Assert.AreNotSame(recorded, border.RecordedContentForTesting, "Scaling the visual kept the recording made at the old scale.");
#else
		await Task.CompletedTask;
#endif
	}

#if __SKIA__
	private static void RenderFrame(ContainerVisual root, DamageRegion damage)
	{
		// The detached tree under test renders with the main window's backend: nothing process-wide holds one.
		var factory = Private.Infrastructure.TestServices.WindowHelper.XamlRoot!.VisualTree.RootElement!.Visual.CompositionTarget!.Renderer!;
		var recording = factory.CreateRecording();
		FrameRenderHelper.RecordFrame(recording, 200, 200, root, invertPath: false, damage: damage);
		recording.Finish()?.Dispose();
	}

	// The region accumulates rects and hands them back as rects (the present clips with ClipRect per rect).
	// These assertions are written against a geometry, so the rects are materialised into one here — in the
	// test only; the render path never builds it.
	private static IGeometry SnapshotDamage(DamageRegion damage, float frameSize = 200)
	{
		damage.ClampTo(new Rect(0, 0, frameSize, frameSize));
		var rects = damage.Detach(1f);
		if (rects is null || rects.Length == 0)
		{
			return GeometryFactory.Current.CreateRectangleGeometry(default);
		}

		var builder = GeometryFactory.Current.CreatePrimitiveGeometryBuilder();
		builder.FillRule = GeometryFillRule.NonZero;
		foreach (var r in rects)
		{
			builder.AddRectangle(r);
		}

		return builder.Build();
	}

	private sealed class DamageRecorder : ICompositionTarget
	{
		public List<Rect> Damage { get; } = new();

		public double RasterizationScale => 1;

		// No recording happens through this double; the process default is the right fallback.
		public IDrawingFactory Renderer => null;

		public event EventHandler RasterizationScaleChanged
		{
			add { }
			remove { }
		}

		public void RequestNewFrame() { }

		public event EventHandler<long> FrameStarting
		{
			add { }
			remove { }
		}

		public long FrameIntervalInTicks => TimeSpan.TicksPerSecond / 60;

		public void AddDamage(Rect bounds) => Damage.Add(bounds);

		public void AddDamage(IGeometry region) => Damage.Add(region.Bounds);

		public void TryRedirectForManipulation(Microsoft.UI.Input.PointerPoint pointerPoint, InteractionTracker tracker) { }
	}
#endif
}
