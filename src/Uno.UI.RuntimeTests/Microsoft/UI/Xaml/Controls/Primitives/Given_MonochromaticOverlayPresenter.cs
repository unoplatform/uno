using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls_Primitives;

[TestClass]
[RunsOnUIThread]
[PlatformSensitive]
// WinUI's RenderTargetBitmap doesn't capture the SetElementChildVisual content.
// The expected colors come from screenshots of a WinUI window showing the same elements.
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
public class Given_MonochromaticOverlayPresenter
{
	private const byte Tolerance = 3;

	private static readonly Color OverlayBackground = Colors.Yellow;

	[TestCleanup]
	public void Cleanup() => WindowHelper.WindowContent = null;

	[TestMethod]
	public async Task When_ReplacementColor_Is_Set()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);

		var screenshot = await setup.ScreenShotAsync();

		// The source's shape, in the replacement color, over the presenter's own background.
		ImageAssert.HasColorAt(screenshot, 25, 50, Colors.Blue, Tolerance);
		ImageAssert.HasColorAt(screenshot, 75, 50, OverlayBackground, Tolerance);
	}

	[TestMethod]
	public async Task When_ReplacementColor_Is_Transparent_Source_Keeps_Its_Color()
	{
		var setup = await Setup.CreateAsync(Colors.Transparent);

		var screenshot = await setup.ScreenShotAsync();

		ImageAssert.HasColorAt(screenshot, 25, 50, Colors.Red, Tolerance);
		ImageAssert.HasColorAt(screenshot, 75, 50, OverlayBackground, Tolerance);
	}

	[TestMethod]
	public async Task When_ReplacementColor_Changes()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);
		await setup.ScreenShotAsync();

		setup.Presenter.ReplacementColor = Colors.Green;

		ImageAssert.HasColorAt(await setup.ScreenShotAsync(), 25, 50, Colors.Green, Tolerance);
	}

	[TestMethod]
	public async Task When_SourceElement_Changes()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);
		var other = new Canvas { Width = 100, Height = 100 };
		other.Children.Add(new Rectangle { Width = 50, Height = 100, Fill = new SolidColorBrush(Colors.Red) });
		Canvas.SetLeft((UIElement)other.Children[0], 50);
		setup.Root.Children.Insert(0, other);
		await setup.ScreenShotAsync();

		setup.Presenter.SourceElement = other;

		var screenshot = await setup.ScreenShotAsync();
		ImageAssert.HasColorAt(screenshot, 25, 50, OverlayBackground, Tolerance);
		ImageAssert.HasColorAt(screenshot, 75, 50, Colors.Blue, Tolerance);
	}

	[TestMethod]
	public async Task When_Presenter_Is_Resized()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);
		setup.Presenter.HorizontalAlignment = HorizontalAlignment.Left;
		setup.Presenter.Width = 20;

		// Outside of the presenter, the source is untouched.
		var screenshot = await setup.ScreenShotAsync();
		ImageAssert.HasColorAt(screenshot, 10, 50, Colors.Blue, Tolerance);
		ImageAssert.HasColorAt(screenshot, 35, 50, Colors.Red, Tolerance);

		setup.Presenter.Width = 80;

		screenshot = await setup.ScreenShotAsync();
		ImageAssert.HasColorAt(screenshot, 35, 50, Colors.Blue, Tolerance);
		ImageAssert.HasColorAt(screenshot, 65, 50, OverlayBackground, Tolerance);
	}

	[TestMethod]
	public async Task When_Presenter_Is_Offset_From_Source()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);
		setup.Content.Width = 20;
		setup.Content.Height = 20;
		Canvas.SetLeft(setup.Content, 60);
		Canvas.SetTop(setup.Content, 40);
		setup.Presenter.Margin = new Thickness(30, 30, 0, 0);

		var screenshot = await setup.ScreenShotAsync();
		ImageAssert.HasColorAt(screenshot, 70, 50, Colors.Blue, Tolerance);
		ImageAssert.HasColorAt(screenshot, 50, 50, OverlayBackground, Tolerance);
		ImageAssert.HasColorAt(screenshot, 70, 34, OverlayBackground, Tolerance);
		ImageAssert.HasColorAt(screenshot, 90, 50, OverlayBackground, Tolerance);
	}

	[TestMethod]
	public async Task When_Source_Content_Changes_Presenter_Follows()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);
		ImageAssert.HasColorAt(await setup.ScreenShotAsync(), 25, 50, Colors.Blue, Tolerance);

		// Nothing here touches the presenter: the source has to be live, as WinUI's VisualSurface is.
		Canvas.SetLeft(setup.Content, 50);

		var screenshot = await setup.ScreenShotAsync();
		ImageAssert.HasColorAt(screenshot, 25, 50, OverlayBackground, Tolerance);
		ImageAssert.HasColorAt(screenshot, 75, 50, Colors.Blue, Tolerance);
	}

	[TestMethod]
	public async Task When_Source_Is_Translucent_Alpha_Is_Kept()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);
		setup.Content.Fill = new SolidColorBrush(Color.FromArgb(128, 255, 0, 0));

		// Half of the blue over the yellow background.
		ImageAssert.HasColorAt(await setup.ScreenShotAsync(), 25, 50, Color.FromArgb(255, 127, 127, 128), Tolerance);
	}

	[TestMethod]
	[DataRow(0.5)]
	[DataRow(0.0)]
	public async Task When_Source_Has_Opacity_It_Is_Ignored(double opacity)
	{
		var setup = await Setup.CreateAsync(Colors.Blue);

		setup.Source.Opacity = opacity;

		// As in WinUI, only the opacity inside the source counts.
		var screenshot = await setup.ScreenShotAsync();
		ImageAssert.HasColorAt(screenshot, 25, 50, Colors.Blue, Tolerance);
		ImageAssert.HasColorAt(screenshot, 75, 50, OverlayBackground, Tolerance);
	}

	[TestMethod]
	public async Task When_Source_Is_Collapsed()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);

		setup.Source.Visibility = Visibility.Collapsed;

		ImageAssert.HasColorAt(await setup.ScreenShotAsync(), 25, 50, OverlayBackground, Tolerance);
	}

	[TestMethod]
	public async Task When_Source_Is_Translated()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);
		setup.Source.Translation = new System.Numerics.Vector3(20, 0, 0);
		setup.Presenter.ReplacementColor = Colors.Green;

		var screenshot = await setup.ScreenShotAsync();
		ImageAssert.HasColorAt(screenshot, 10, 50, OverlayBackground, Tolerance);
		ImageAssert.HasColorAt(screenshot, 60, 50, Colors.Green, Tolerance);
		ImageAssert.HasColorAt(screenshot, 80, 50, OverlayBackground, Tolerance);
	}

	[TestMethod]
	public async Task When_Presenter_Is_Translucent()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);
		setup.Presenter.Background = null;
		setup.Source.Background = new SolidColorBrush(Colors.White);
		setup.Presenter.Opacity = 0.5;

		// The overlay turns everything blue, at half strength: over the red content, then over the white rest.
		var screenshot = await setup.ScreenShotAsync();
		ImageAssert.HasColorAt(screenshot, 25, 50, Color.FromArgb(255, 127, 0, 128), Tolerance);
		ImageAssert.HasColorAt(screenshot, 75, 50, Color.FromArgb(255, 127, 127, 255), Tolerance);
	}

	[TestMethod]
	public async Task When_Common_Ancestor_Is_Translucent()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);
		setup.Presenter.Background = null;
		setup.Root.Background = new SolidColorBrush(Colors.White);
		setup.Layer.Opacity = 0.5;

		// Red at half strength over white, then blue at half strength over that, as in WinUI. The source is faded
		// already, so the fade must not count twice.
		ImageAssert.HasColorAt(await setup.ScreenShotAsync(), 25, 50, Color.FromArgb(255, 127, 64, 192), Tolerance);
	}

	[TestMethod]
	public async Task When_Source_Contains_The_Presenter()
	{
		var setup = await Setup.CreateAsync(Colors.Blue);

		// The source would show itself, endlessly.
		setup.Presenter.SourceElement = setup.Layer;

		// The presenter's own background is part of the source now.
		var screenshot = await setup.ScreenShotAsync();
		ImageAssert.HasColorAt(screenshot, 25, 50, Colors.Blue, Tolerance);
		ImageAssert.HasColorAt(screenshot, 75, 50, Colors.Blue, Tolerance);
	}

	[TestMethod]
	[RequiresScaling(1.5f)]
	public async Task When_Source_Is_Text_It_Stays_Sharp()
	{
		// The same color on both sides, as glyph antialiasing depends on it.
		var source = new TextBlock
		{
			Text = "10:30",
			FontSize = 14,
			Margin = new Thickness(5, 3, 5, 3),
			Foreground = new SolidColorBrush(Colors.Blue),
		};
		var presenter = new MonochromaticOverlayPresenter
		{
			Background = new SolidColorBrush(Colors.White),
			ReplacementColor = Colors.Blue,
			SourceElement = source,
		};
		var root = new Grid
		{
			Background = new SolidColorBrush(Colors.White),
			HorizontalAlignment = HorizontalAlignment.Left,
			Children = { source, presenter },
		};

		await UITestHelper.Load(root);
		await UITestHelper.WaitForRender();
		await WindowHelper.WaitForIdle();
		var overlaid = await UITestHelper.ScreenShot(root);

		presenter.Visibility = Visibility.Collapsed;
		await WindowHelper.WaitForIdle();

		// The overlay must not resample the glyphs. Their edges may still be rounded differently.
		await ImageAssert.AreEqualAsync(overlaid, await UITestHelper.ScreenShot(root), tolerance: 10);
	}

	private sealed class Setup
	{
		/// <summary>Everything the screenshot covers.</summary>
		public Grid Root { get; private set; }

		/// <summary>Parent of both the source and the presenter.</summary>
		public Grid Layer { get; private set; }

		public Canvas Source { get; private set; }

		/// <summary>Red, covers the left half of the 100x100 source.</summary>
		public Rectangle Content { get; private set; }

		public MonochromaticOverlayPresenter Presenter { get; private set; }

		public static async Task<Setup> CreateAsync(Color replacementColor)
		{
			var content = new Rectangle { Width = 50, Height = 100, Fill = new SolidColorBrush(Colors.Red) };
			var source = new Canvas { Width = 100, Height = 100, Children = { content } };
			var presenter = new MonochromaticOverlayPresenter
			{
				Background = new SolidColorBrush(OverlayBackground),
				ReplacementColor = replacementColor,
				SourceElement = source,
			};
			var layer = new Grid { Children = { source, presenter } };
			var setup = new Setup
			{
				Root = new Grid { Width = 100, Height = 100, Children = { layer } },
				Layer = layer,
				Source = source,
				Content = content,
				Presenter = presenter,
			};

			await UITestHelper.Load(setup.Root);
			return setup;
		}

		public async Task<RawBitmap> ScreenShotAsync()
		{
			await WindowHelper.WaitForIdle();
			// The presenter rebuilds its brush on the next rendering tick.
			await UITestHelper.WaitForRender();
			await WindowHelper.WaitForIdle();
			return await UITestHelper.ScreenShot(Root);
		}
	}
}
