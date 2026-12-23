using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition;

#if __SKIA__
using Uno.UI.Composition;
using Uno.UI.Helpers;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
public class Given_BorderVisual
{
	// A rounded border culled out of the viewport only builds its paths when it first paints. In a long list
	// scrolled a little each frame a row enters every few frames, so if that build invalidated the ancestors,
	// the panel would never stay stable long enough to be collapsed into a cached picture.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Rows_Enter_Viewport_While_Scrolling_Then_Content_Is_Collapsed()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);
		root.Clip = compositor.CreateRectangleClip(top: 0, left: 0, bottom: 200, right: 200);

		var scroller = compositor.CreateContainerVisual();
		root.Children.InsertAtTop(scroller);

		var panel = compositor.CreateContainerVisual();
		scroller.Children.InsertAtTop(panel);

		for (var i = 0; i < Visual.PictureCollapsingOptimizationVisualCountThreshold * 3; i++)
		{
			var row = compositor.CreateBorderVisual();
			row.Size = new Vector2(200, 10);
			row.Offset = new Vector3(0, i * 10, 0);
			row.CornerRadius = new CornerRadius(2);
			row.BackgroundBrush = compositor.CreateColorBrush(Colors.Magenta);
			panel.Children.InsertAtTop(row);
		}

		var factory = Private.Infrastructure.TestServices.WindowHelper.XamlRoot!.VisualTree.RootElement!.Visual.CompositionTarget!.Renderer!;
		using var damage = new DamageRegion();
		for (var frame = 0; frame < Visual.PictureCollapsingOptimizationFrameThreshold * 3; frame++)
		{
			// Only the scroller moves: a new row comes into view every few frames.
			scroller.Offset = new Vector3(0, -3 * frame, 0);
			damage.Reset();
			var recording = factory.CreateRecording();
			FrameRenderHelper.RecordFrame(recording, 200, 200, root, invertPath: false, damage: damage);
			recording.Finish()?.Dispose();
		}

		// The collapse lands on the highest stable ancestor of the rows: the scrolled content.
		var childrenContent = typeof(Visual).GetField("_childrenContent", BindingFlags.NonPublic | BindingFlags.Instance)!;
		Assert.IsNotNull(
			childrenContent.GetValue(scroller) ?? childrenContent.GetValue(panel),
			"The rows were never collapsed into a cached picture while they were only scrolled.");
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24915")]
	public async Task When_Geometry_Rebuilt_Then_Corner_Clips_Are_Kept_Or_Disposed()
	{
#if __SKIA__
		var compositor = Compositor.GetSharedCompositor();

		var border = compositor.CreateBorderVisual();
		border.Size = new Vector2(100, 100);
		border.CornerRadius = new CornerRadius(8);
		border.BackgroundBrush = compositor.CreateColorBrush(Colors.Magenta);

		var root = compositor.CreateContainerVisual();
		root.Size = new Vector2(200, 200);
		root.Children.InsertAtTop(border);

		var factory = Private.Infrastructure.TestServices.WindowHelper.XamlRoot!.VisualTree.RootElement!.Visual.CompositionTarget!.Renderer!;
		void RenderFrame()
		{
			using var damage = new DamageRegion();
			var recording = factory.CreateRecording();
			FrameRenderHelper.RecordFrame(recording, 200, 200, root, invertPath: false, damage: damage);
			recording.Finish()?.Dispose();
		}

		var backgroundClipField = typeof(BorderVisual).GetField("_backgroundClip", BindingFlags.NonPublic | BindingFlags.Instance)!;
		var childClipField = typeof(BorderVisual).GetField("_childClipCausedByCornerRadius", BindingFlags.NonPublic | BindingFlags.Instance)!;
		var clipPathField = typeof(RectangleClip).GetField("_clipPath", BindingFlags.NonPublic | BindingFlags.Instance)!;

		// Builds the clip's cached path (hit-testing and damage read it the same way), so disposing the clip is observable.
		RectangleClip WithCachedPath(RectangleClip clip)
		{
			clip.GetClipPath(border)!.Release();
			Assert.IsNotNull(clipPathField.GetValue(clip));
			return clip;
		}

		RenderFrame();
		var oldBackgroundClip = WithCachedPath((RectangleClip)backgroundClipField.GetValue(border)!);
		var oldChildClip = WithCachedPath((RectangleClip)childClipField.GetValue(border)!);

		border.Size = new Vector2(120, 100);
		RenderFrame();

		// A rebuild updates the clips in place instead of creating new ones that nothing disposes (#24915).
		var backgroundClip = WithCachedPath((RectangleClip)backgroundClipField.GetValue(border)!);
		var childClip = WithCachedPath((RectangleClip)childClipField.GetValue(border)!);
		Assert.AreSame(oldBackgroundClip, backgroundClip, "The background clip was replaced on resize.");
		Assert.AreSame(oldChildClip, childClip, "The children clip was replaced on resize.");

		// Without a corner radius, the clips go away and are disposed.
		border.CornerRadius = default;
		RenderFrame();
		Assert.IsNull(backgroundClipField.GetValue(border));
		Assert.IsNull(childClipField.GetValue(border));
		Assert.IsNull(clipPathField.GetValue(backgroundClip), "The background clip was not disposed when the corner radius was removed.");
		Assert.IsNull(clipPathField.GetValue(childClip), "The children clip was not disposed when the corner radius was removed.");

		border.CornerRadius = new CornerRadius(8);
		RenderFrame();
		var newBackgroundClip = WithCachedPath((RectangleClip)backgroundClipField.GetValue(border)!);
		var newChildClip = WithCachedPath((RectangleClip)childClipField.GetValue(border)!);

		border.Dispose();
		Assert.IsNull(clipPathField.GetValue(newBackgroundClip), "The background clip was not disposed with the visual.");
		Assert.IsNull(clipPathField.GetValue(newChildClip), "The children clip was not disposed with the visual.");
		Assert.IsNull(backgroundClipField.GetValue(border));
		Assert.IsNull(childClipField.GetValue(border));
#else
		await Task.CompletedTask;
#endif
	}
}
