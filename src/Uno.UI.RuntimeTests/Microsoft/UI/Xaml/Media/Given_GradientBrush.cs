using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation.Metadata;
using Microsoft.UI;
using Windows.UI;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media;

#if HAS_UNO && !HAS_UNO_WINUI
using Microsoft.UI.Xaml.Media;
#endif

[TestClass]
public class Given_GradientBrush
{
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Stops_Coincide_Then_Past_The_Last_Wins()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // RenderTargetBitmap is not supported on this platform.
		}

		// Two stops at the SAME offset are a hard switch, and everything past it takes the last colour. The
		// focused TextBox border is built this way: a 2px gradient anchored at the bottom paints the accent
		// underline while the rest of the ring stays grey. Sampling before the first stop and past the last are
		// both true at a coincident offset, so a backend that tests them in the wrong order floods the whole
		// shape with the first colour.
		var rect = new Rectangle
		{
			Width = 100,
			Height = 100,
			Fill = new LinearGradientBrush
			{
				MappingMode = BrushMappingMode.Absolute,
				StartPoint = new Windows.Foundation.Point(0, 0),
				EndPoint = new Windows.Foundation.Point(0, 2),
				GradientStops =
				{
					new GradientStop { Color = Colors.Red, Offset = 1 },
					new GradientStop { Color = Colors.Blue, Offset = 1 },
				},
			},
		};

		WindowHelper.WindowContent = rect;
		await WindowHelper.WaitForLoaded(rect);
		await WindowHelper.WaitForIdle();

		var renderer = new RenderTargetBitmap();
		await renderer.RenderAsync(rect);
		var bitmap = await RawBitmap.From(renderer, rect);

		// Well past the 2px axis: the last stop's colour.
		ImageAssert.HasColorAt(bitmap, 50, 60, Colors.Blue, tolerance: 5);
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_GradientStop_Color_Changes()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // "System.NotImplementedException: RenderTargetBitmap is not supported on this platform.";
		}

		var rect = new Rectangle();
		rect.Width = 100;
		rect.Height = 100;
		var gradientStop1 = new GradientStop() { Color = Colors.Red, Offset = 0 };
		var gradientStop2 = new GradientStop() { Color = Colors.Yellow, Offset = 1 };
		rect.Fill = new LinearGradientBrush()
		{
			GradientStops = { gradientStop1, gradientStop2 }
		};

		WindowHelper.WindowContent = rect;
		await WindowHelper.WaitForLoaded(rect);

		gradientStop1.Color = Colors.Blue;

		var renderer = new RenderTargetBitmap();
		await WindowHelper.WaitForIdle();
		await renderer.RenderAsync(rect);

		var bitmap = await RawBitmap.From(renderer, rect);
		ImageAssert.HasColorAt(bitmap, 0, 0, Colors.Blue, tolerance: 5);
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresScaling(1f)]
	public async Task When_RadialGradientBrush_Ellipse_With_Non_Equal_Center_And_Origin()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // "System.NotImplementedException: RenderTargetBitmap is not supported on this platform.";
		}

		var rect = new Rectangle();
		rect.Width = 200;
		rect.Height = 200;
		var gradientStop1 = new GradientStop() { Color = Colors.Red, Offset = 0 };
		var gradientStop2 = new GradientStop() { Color = Colors.Blue, Offset = 0.5 };
		var gradientStop3 = new GradientStop() { Color = Colors.Yellow, Offset = 1 };
		rect.Fill = new RadialGradientBrush()
		{
			Center = new(0.4, 0.6),
			GradientOrigin = new(0.2, 0.3),
			RadiusX = 0.7,
			RadiusY = 0.3,
			GradientStops = { gradientStop1, gradientStop2, gradientStop3 }
		};

		await UITestHelper.Load(rect);
		await WindowHelper.WaitForIdle();
		var actualBitmap = await UITestHelper.ScreenShot(rect);

		var expected = new Image
		{
			Height = 200,
			Width = 200,
			Stretch = Stretch.None,
			Source = new BitmapImage(new Uri("ms-appx:///Assets/When_RadialGradientBrush_Ellipse_With_Non_Equal_Center_And_Origin_Expected.png"))
		};

		// NOTE: At the time of writing, the test works correctly in Uno without waiting for ImageOpened.
		// However, it fails in WinUI if it didn't wait for ImageOpened.
		var imageOpened = false;
		expected.ImageOpened += (_, _) => imageOpened = true;

		await UITestHelper.Load(expected);
		await WindowHelper.WaitFor(() => imageOpened);
		var expectedBitmap = await UITestHelper.ScreenShot(expected);
		await ImageAssert.AreSimilarAsync(actualBitmap, expectedBitmap);
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresScaling(1f)]
	public async Task When_RadialGradientBrush_Ellipse_With_Equal_Center_And_Origin()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // "System.NotImplementedException: RenderTargetBitmap is not supported on this platform.";
		}

		var rect = new Rectangle();
		rect.Width = 200;
		rect.Height = 200;
		var gradientStop1 = new GradientStop() { Color = Colors.Red, Offset = 0 };
		var gradientStop2 = new GradientStop() { Color = Colors.Blue, Offset = 0.5 };
		var gradientStop3 = new GradientStop() { Color = Colors.Yellow, Offset = 1 };
		rect.Fill = new RadialGradientBrush()
		{
			Center = new(0.4, 0.6),
			GradientOrigin = new(0.4, 0.6),
			RadiusX = 0.7,
			RadiusY = 0.3,
			GradientStops = { gradientStop1, gradientStop2, gradientStop3 }
		};

		await UITestHelper.Load(rect);
		await WindowHelper.WaitForIdle();
		var actualBitmap = await UITestHelper.ScreenShot(rect);

		var expected = new Image
		{
			Height = 200,
			Width = 200,
			Stretch = Stretch.None,
			Source = new BitmapImage(new Uri("ms-appx:///Assets/When_RadialGradientBrush_Ellipse_With_Equal_Center_And_Origin_Expected.png"))
		};

		// NOTE: At the time of writing, the test works correctly in Uno without waiting for ImageOpened.
		// However, it fails in WinUI if it didn't wait for ImageOpened.
		var imageOpened = false;
		expected.ImageOpened += (_, _) => imageOpened = true;

		await UITestHelper.Load(expected);
		await WindowHelper.WaitFor(() => imageOpened);
		var expectedBitmap = await UITestHelper.ScreenShot(expected);
		await ImageAssert.AreSimilarAsync(actualBitmap, expectedBitmap);
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresScaling(1f)]
	public async Task When_RadialGradientBrush_Circle_With_Non_Equal_Center_And_Origin()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // "System.NotImplementedException: RenderTargetBitmap is not supported on this platform.";
		}

		var rect = new Rectangle();
		rect.Width = 200;
		rect.Height = 200;
		var gradientStop1 = new GradientStop() { Color = Colors.Red, Offset = 0 };
		var gradientStop2 = new GradientStop() { Color = Colors.Blue, Offset = 0.5 };
		var gradientStop3 = new GradientStop() { Color = Colors.Yellow, Offset = 1 };
		rect.Fill = new RadialGradientBrush()
		{
			Center = new(0.4, 0.6),
			GradientOrigin = new(0.2, 0.3),
			RadiusX = 0.3,
			RadiusY = 0.3,
			GradientStops = { gradientStop1, gradientStop2, gradientStop3 }
		};

		await UITestHelper.Load(rect);
		await WindowHelper.WaitForIdle();
		var actualBitmap = await UITestHelper.ScreenShot(rect);

		var expected = new Image
		{
			Height = 200,
			Width = 200,
			Stretch = Stretch.None,
			Source = new BitmapImage(new Uri("ms-appx:///Assets/When_RadialGradientBrush_Circle_With_Non_Equal_Center_And_Origin_Expected.png"))
		};

		// NOTE: At the time of writing, the test works correctly in Uno without waiting for ImageOpened.
		// However, it fails in WinUI if it didn't wait for ImageOpened.
		var imageOpened = false;
		expected.ImageOpened += (_, _) => imageOpened = true;

		await UITestHelper.Load(expected);
		await WindowHelper.WaitFor(() => imageOpened);
		var expectedBitmap = await UITestHelper.ScreenShot(expected);
		await ImageAssert.AreSimilarAsync(actualBitmap, expectedBitmap);
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresScaling(1f)]
	public async Task When_RadialGradientBrush_Circle_With_Equal_Center_And_Origin()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // "System.NotImplementedException: RenderTargetBitmap is not supported on this platform.";
		}

		var rect = new Rectangle();
		rect.Width = 200;
		rect.Height = 200;
		var gradientStop1 = new GradientStop() { Color = Colors.Red, Offset = 0 };
		var gradientStop2 = new GradientStop() { Color = Colors.Blue, Offset = 0.5 };
		var gradientStop3 = new GradientStop() { Color = Colors.Yellow, Offset = 1 };
		rect.Fill = new RadialGradientBrush()
		{
			Center = new(0.4, 0.6),
			GradientOrigin = new(0.4, 0.6),
			RadiusX = 0.3,
			RadiusY = 0.3,
			GradientStops = { gradientStop1, gradientStop2, gradientStop3 }
		};

		await UITestHelper.Load(rect);
		await WindowHelper.WaitForIdle();
		var actualBitmap = await UITestHelper.ScreenShot(rect);
		var expected = new Image
		{
			Height = 200,
			Width = 200,
			Stretch = Stretch.None,
			Source = new BitmapImage(new Uri("ms-appx:///Assets/When_RadialGradientBrush_Circle_With_Equal_Center_And_Origin_Expected.png"))
		};

		// NOTE: At the time of writing, the test works correctly in Uno without waiting for ImageOpened.
		// However, it fails in WinUI if it didn't wait for ImageOpened.
		var imageOpened = false;
		expected.ImageOpened += (_, _) => imageOpened = true;

		await UITestHelper.Load(expected);
		await WindowHelper.WaitFor(() => imageOpened);
		var expectedBitmap = await UITestHelper.ScreenShot(expected);
		await ImageAssert.AreSimilarAsync(actualBitmap, expectedBitmap);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_LinearGradientBrush_Has_No_Stops_Then_Nothing_Is_Drawn()
	{
		var bitmap = await RenderAsBackground(new LinearGradientBrush());

		ImageAssert.HasColorAt(bitmap, 50, 50, Colors.Green, tolerance: 5);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_RadialGradientBrush_Has_No_Stops_Then_Nothing_Is_Drawn(bool offsetOrigin)
	{
		var brush = new RadialGradientBrush { GradientOrigin = offsetOrigin ? new(0.25, 0.5) : new(0.5, 0.5) };

		var bitmap = await RenderAsBackground(brush);

		ImageAssert.HasColorAt(bitmap, 50, 50, Colors.Green, tolerance: 5);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_GradientBrush_Has_One_Stop_Then_It_Fills_With_Its_Color(bool radial)
	{
		var brush = CreateGradient(radial, new GradientStop { Color = Colors.Red, Offset = 0.25 });
		if (brush is RadialGradientBrush radialBrush)
		{
			radialBrush.GradientOrigin = new(0.25, 0.5);
		}

		var bitmap = await RenderAsBackground(brush);

		ImageAssert.HasColorAt(bitmap, 10, 10, Colors.Red, tolerance: 5);
		ImageAssert.HasColorAt(bitmap, 90, 90, Colors.Red, tolerance: 5);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_GradientStop_Added_To_Empty_Brush_After_Load()
	{
		var brush = new LinearGradientBrush();

		var bitmap = await RenderAsBackground(
			brush,
			afterFirstFrame: firstFrame =>
			{
				ImageAssert.HasColorAt(firstFrame, 50, 50, Colors.Green, tolerance: 5);
				brush.GradientStops.Add(new GradientStop { Color = Colors.Red, Offset = 0 });
			});

		ImageAssert.HasColorAt(bitmap, 50, 50, Colors.Red, tolerance: 5);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	// WinUI draws nothing here as well; WebGPU still paints (https://github.com/unoplatform/uno/issues/28194).
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)]
	[DataRow(1)]
	[DataRow(2)]
	public async Task When_LinearGradientBrush_RelativeTransform_Is_Singular_Then_Nothing_Is_Drawn(int stopCount)
	{
		GradientStop[] stops =
		[
			new GradientStop { Color = Colors.Red, Offset = 0 },
			new GradientStop { Color = Colors.Blue, Offset = 1 },
		];
		var brush = (LinearGradientBrush)CreateGradient(radial: false, stops[..stopCount]);
		brush.RelativeTransform = new ScaleTransform { ScaleX = 0 };

		var bitmap = await RenderAsBackground(brush);

		ImageAssert.HasColorAt(bitmap, 50, 50, Colors.Green, tolerance: 5);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	// WinUI refuses RelativeTransform on RadialGradientBrush.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_RadialGradientBrush_RelativeTransform_Is_Singular_Then_Nothing_Is_Drawn(bool offsetOrigin)
	{
		var brush = (RadialGradientBrush)CreateGradient(
			radial: true,
			new GradientStop { Color = Colors.Red, Offset = 0 },
			new GradientStop { Color = Colors.Blue, Offset = 1 });
		brush.GradientOrigin = offsetOrigin ? new(0.25, 0.5) : new(0.5, 0.5);
		brush.RelativeTransform = new ScaleTransform { ScaleX = 0 };

		var bitmap = await RenderAsBackground(brush);

		ImageAssert.HasColorAt(bitmap, 50, 50, Colors.Green, tolerance: 5);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	// On WinUI the elevation extension draws a composition drop shadow only for a positive elevation.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(-8d)]
	[DataRow(double.NaN)]
	public async Task When_Elevation_Is_Degenerate_On_Gradient_Content_Then_It_Still_Renders(double elevation)
	{
		// A gradient background can't be shadowed analytically, so the shadow goes through the drop-shadow filter.
		var brush = CreateGradient(
			radial: false,
			new GradientStop { Color = Colors.Red, Offset = 0 },
			new GradientStop { Color = Colors.Red, Offset = 1 });

		var bitmap = await RenderAsBackground(brush, configure: target => Uno.UI.Xaml.UIElementExtensions.SetElevation(target, elevation));

		ImageAssert.HasColorAt(bitmap, 50, 50, Colors.Red, tolerance: 5);
	}

#if HAS_UNO
	[TestMethod]
	[RunsOnUIThread]
	[DataRow(0d)]
	[DataRow(-8d)]
	[DataRow(double.NaN)]
	public void When_Elevation_Is_Not_Positive_Then_There_Is_No_Shadow(double elevation)
	{
		var target = new Border { Background = new SolidColorBrush(Colors.Red) };
		Uno.UI.Xaml.UIElementExtensions.SetElevation(target, 8);
		Assert.IsNotNull(target.Visual.ShadowState);

		Uno.UI.Xaml.UIElementExtensions.SetElevation(target, elevation);

		Assert.IsNull(target.Visual.ShadowState);
	}
#endif

	// RadialGradientBrush is not a GradientBrush in WinUI: it holds its own stops.
	private static Brush CreateGradient(bool radial, params GradientStop[] stops)
	{
		if (radial)
		{
			var radialBrush = new RadialGradientBrush();
			foreach (var stop in stops)
			{
				radialBrush.GradientStops.Add(stop);
			}

			return radialBrush;
		}

		var linearBrush = new LinearGradientBrush();
		foreach (var stop in stops)
		{
			linearBrush.GradientStops.Add(stop);
		}

		return linearBrush;
	}

	// A frame that throws reports to Application.UnhandledException, not to the test: catch it there (which also
	// keeps the test app alive) and fail on it.
	private static async Task<RawBitmap> RenderAsBackground(Brush brush, Action<RawBitmap> afterFirstFrame = null, Action<Border> configure = null)
	{
		var target = new Border { Width = 100, Height = 100, Background = brush };
		var host = new Border { Background = new SolidColorBrush(Colors.Green), Child = target };
		configure?.Invoke(target);
		Exception renderError = null;
		void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			renderError ??= e.Exception;
			e.Handled = true;
		}

		Application.Current.UnhandledException += OnUnhandledException;
		try
		{
			await UITestHelper.Load(host);
			await UITestHelper.WaitForRender();

			if (afterFirstFrame is not null)
			{
				var firstFrame = await UITestHelper.ScreenShot(host);
				await firstFrame.Populate();
				Assert.IsNull(renderError, $"Rendering threw: {renderError}");
				afterFirstFrame(firstFrame);
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender();
			}

			var bitmap = await UITestHelper.ScreenShot(host);
			await bitmap.Populate();
			Assert.IsNull(renderError, $"Rendering threw: {renderError}");
			return bitmap;
		}
		finally
		{
			try
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
			finally
			{
				Application.Current.UnhandledException -= OnUnhandledException;
			}
		}
	}
}
