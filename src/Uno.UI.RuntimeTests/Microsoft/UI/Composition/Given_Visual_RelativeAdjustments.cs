using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
[PlatformSensitive]
public class Given_Visual_RelativeAdjustments
{
	private static async Task<(Border Host, Grid Root, Compositor Compositor)> LoadHost()
	{
		var host = new Border { Width = 100, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.LightGray) };
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { host } };
		await UITestHelper.Load(root);
		return (host, root, ElementCompositionPreview.GetElementVisual(host).Compositor);
	}

	private static SpriteVisual RedSprite(Compositor compositor)
	{
		var sprite = compositor.CreateSpriteVisual();
		sprite.Brush = compositor.CreateColorBrush(Microsoft.UI.Colors.Red);
		return sprite;
	}

	private static async Task AssertRedRange(Grid root, float from, float to, float width)
	{
		var screenshot = await UITestHelper.ScreenShot(root);
		for (var x = 4f; x < width; x += 8)
		{
			var red = x > from + 2 && x < to - 2;
			var gray = x < from - 2 || x > to + 2;
			if (red || gray)
			{
				ImageAssert.HasColorAt(screenshot, x, 30, red ? Microsoft.UI.Colors.Red : Microsoft.UI.Colors.LightGray, tolerance: 10);
			}
		}
	}

	[TestMethod]
	public async Task When_RelativeSizeAdjustment_Is_One_Then_Fills_Parent()
	{
		var (host, root, compositor) = await LoadHost();
		var sprite = RedSprite(compositor);
		sprite.RelativeSizeAdjustment = Vector2.One;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 0, 100, 100);

		// Size stays what was set; the adjustment only applies when rendering.
		Assert.AreEqual(Vector2.One, sprite.RelativeSizeAdjustment);
		Assert.AreEqual(Vector2.Zero, sprite.Size);
	}

	[TestMethod]
	public async Task When_Relative_And_Absolute_Values_Combine()
	{
		var (host, root, compositor) = await LoadHost();
		var sprite = RedSprite(compositor);
		sprite.RelativeSizeAdjustment = new Vector2(0.5f, 1);
		sprite.Size = new Vector2(10, 0);
		sprite.RelativeOffsetAdjustment = new Vector3(0.25f, 0, 0);
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 25, 85, 100);
		Assert.AreEqual(new Vector3(0.25f, 0, 0), sprite.RelativeOffsetAdjustment);
		Assert.AreEqual(Vector3.Zero, sprite.Offset);
	}

	[TestMethod]
	public async Task When_Parent_Resizes_Then_Nested_Relative_Visuals_Follow()
	{
		var (host, root, compositor) = await LoadHost();
		var container = compositor.CreateContainerVisual();
		container.RelativeSizeAdjustment = new Vector2(0.5f, 1);
		var sprite = RedSprite(compositor);
		sprite.RelativeSizeAdjustment = Vector2.One;
		container.Children.InsertAtTop(sprite);
		ElementCompositionPreview.SetElementChildVisual(host, container);
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 0, 50, 100);

		host.Width = 200;
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 0, 100, 200);
	}

	[TestMethod]
	public async Task When_Parent_Resizes_Then_Relative_Offset_Follows()
	{
		var (host, root, compositor) = await LoadHost();
		var sprite = RedSprite(compositor);
		sprite.Size = new Vector2(20, 60);
		sprite.RelativeOffsetAdjustment = new Vector3(0.5f, 0, 0);
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 50, 70, 100);

		host.Width = 200;
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 100, 120, 200);
	}

	[TestMethod]
	public async Task When_InsetClip_Then_Insets_Apply_To_Relative_Size()
	{
		var (host, root, compositor) = await LoadHost();
		var sprite = RedSprite(compositor);
		sprite.RelativeSizeAdjustment = Vector2.One;
		sprite.Clip = compositor.CreateInsetClip(10, 0, 30, 0);
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 10, 70, 100);

		host.Width = 200;
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 10, 170, 200);
	}

#if HAS_UNO
	// The visual holding the child is as large as the element, but hit testing only asks the elements' own visuals.
	[TestMethod]
	public async Task When_Child_Visual_Set_Then_Hit_Testing_Is_Unchanged()
	{
		var inner = new Border { Width = 40, Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		// No background, so the host itself can't be hit.
		var host = new Grid { Width = 100, Height = 60, Children = { inner } };
		await UITestHelper.Load(host);
		var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
		var sprite = RedSprite(compositor);
		sprite.RelativeSizeAdjustment = Vector2.One;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		var bounds = host.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, 100, 60));
		UIElement HitAt(double x, double y)
			=> VisualTreeHelper.HitTest(new(bounds.X + x, bounds.Y + y), host.XamlRoot.VisualTree.RootElement).element;

		Assert.AreEqual(inner, HitAt(50, 30));
		Assert.AreNotEqual(host, HitAt(5, 5));
	}
#endif

	[TestMethod]
	public async Task When_Parent_Is_ContainerVisual_Then_Relative_To_Its_Size()
	{
		var (host, root, compositor) = await LoadHost();
		var container = compositor.CreateContainerVisual();
		container.Size = new Vector2(40, 60);
		container.Offset = new Vector3(20, 0, 0);
		var sprite = RedSprite(compositor);
		sprite.RelativeSizeAdjustment = Vector2.One;
		container.Children.InsertAtTop(sprite);
		ElementCompositionPreview.SetElementChildVisual(host, container);
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 20, 60, 100);
	}

	[TestMethod]
	public async Task When_Relative_Size_Removed_Then_Absolute_Size_Applies()
	{
		var (host, root, compositor) = await LoadHost();
		var sprite = RedSprite(compositor);
		sprite.RelativeSizeAdjustment = Vector2.One;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		sprite.RelativeSizeAdjustment = Vector2.Zero;
		sprite.Size = new Vector2(30, 60);
		await UITestHelper.WaitForIdle();

		await AssertRedRange(root, 0, 30, 100);
	}
}
