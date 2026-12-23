using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions.Execution;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Windows.Graphics.Display;
using Windows.Storage;
using Microsoft.UI;
using Windows.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using static Private.Infrastructure.TestServices;

#if __SKIA__
using SkiaSharp;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	public class Given_Image
	{
		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		[RequiresScaling(1f)]
		// WinUI: the image's color bands land 1px off these bounds (green 20,41,19,18 at 250% display scale).
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Parent_Has_BorderThickness()
		{
			var image = new Image()
			{
				Width = 100,
				Height = 100,
				Source = new BitmapImage(new Uri("ms-appx:///Assets/my500x200.jpg")),
			};

			var grid = new Grid()
			{
				Width = 100,
				Height = 100,
				Background = new SolidColorBrush(Microsoft.UI.Colors.Orange),
				BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray),
				BorderThickness = new(20),
				Children =
				{
					image,
				},
			};

			var imageOpened = false;
			image.ImageOpened += (_, _) => imageOpened = true;

			await UITestHelper.Load(grid);

			await WindowHelper.WaitFor(() => imageOpened == true);

			var screenshot = await UITestHelper.ScreenShot(grid);

			var orangeBounds = ImageAssert.GetColorBounds(screenshot, Colors.Orange, tolerance: 10); // 60x60
			var redBounds = ImageAssert.GetColorBounds(screenshot, Colors.Red, tolerance: 10); // 60x20
			var greenBounds = ImageAssert.GetColorBounds(screenshot, Color.FromArgb(255, 75, 255, 0), tolerance: 10); // 20x20
			var yellowBounds = ImageAssert.GetColorBounds(screenshot, Color.FromArgb(255, 255, 249, 75), tolerance: 10); // 20x20
			var pinkBounds = ImageAssert.GetColorBounds(screenshot, Color.FromArgb(255, 255, 35, 233), tolerance: 10); // 12x20

			// The image is drawn at a fraction of its size: a filtered downscale blends the pixel on each edge between two
			// bands, so a band may lose up to a pixel on every side it shares with another colour.
			AssertBandBounds(new Rect(20, 20, 59, 59), orangeBounds);
			AssertBandBounds(new Rect(20, 30, 59, 19), redBounds);
			AssertBandBounds(new Rect(20, 40, 19, 19), greenBounds);
			AssertBandBounds(new Rect(44, 40, 19, 19), yellowBounds);
			AssertBandBounds(new Rect(68, 40, 11, 19), pinkBounds);

			static void AssertBandBounds(Rect expected, Rect actual)
			{
				var off = Math.Max(
					Math.Max(Math.Abs(actual.Left - expected.Left), Math.Abs(actual.Top - expected.Top)),
					Math.Max(Math.Abs(actual.Right - expected.Right), Math.Abs(actual.Bottom - expected.Bottom)));
				Assert.IsTrue(off <= 1, $"Expected {expected} (each edge within 1px), got {actual}.");
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Fixed_Height_And_Stretch_Uniform()
		{
			var imageLoaded = new TaskCompletionSource<bool>();

			var image = new Image { Height = 30, Stretch = Stretch.Uniform, Source = new BitmapImage(new Uri("ms-appx:///Assets/StoreLogo.png")) };
			image.Loaded += (s, e) => imageLoaded.TrySetResult(true);
			image.ImageFailed += (s, e) => imageLoaded.TrySetException(new Exception(e.ErrorMessage));

			var innerGrid = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
			var outerGrid = new Grid { Height = 750, Width = 430 };
			innerGrid.Children.Add(image);
			outerGrid.Children.Add(innerGrid);

			TestServices.WindowHelper.WindowContent = outerGrid;
			await TestServices.WindowHelper.WaitForIdle();

			await imageLoaded.Task;

			image.InvalidateMeasure();

			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitForIdle();

			outerGrid.Measure(new Size(1000, 1000));
			var desiredContainer = innerGrid.DesiredSize;

			// Workaround for image.Loaded being raised too early on WebAssembly
			var sw = Stopwatch.StartNew();
			do
			{
				await TestServices.WindowHelper.WaitForIdle();

				if (Math.Round(desiredContainer.Width) != 0 && Math.Round(desiredContainer.Height) != 0)
				{
					break;
				}

				desiredContainer = innerGrid.DesiredSize;
			}
			while (sw.Elapsed < TimeSpan.FromSeconds(5));

			await TestServices.WindowHelper.WaitForIdle();

			using var _ = new AssertionScope();

			Math.Round(desiredContainer.Width).Should().Be(30, "desiredContainer.Width");
			Math.Round(desiredContainer.Height).Should().Be(30, "desiredContainer.Width");

			TestServices.WindowHelper.WindowContent = null;
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void TargetNullValue_Is_Correctly_Applied()
		{
			var SUT = new ImageSource_TargetNullValue();

			var nameIsAppliedSource = SUT.NameIsApplied.Source as BitmapImage;
			Assert.AreEqual("ms-appx:///mypanel", nameIsAppliedSource.UriSource.ToString());

			var targetNullValueSource = SUT.TargetNullValueIsApplied.Source as BitmapImage;
			Assert.AreEqual("ms-appx:///Assets/StoreLogo.png", targetNullValueSource.UriSource.ToString());
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_Transitive_Asset_Loaded()
		{
			string url = "ms-appx:///Uno.UI.RuntimeTests/Assets/Transitive-ingredient01.png";
			var img = new Image();
			var SUT = new BitmapImage(new Uri(url));
			img.Source = SUT;

			TestServices.WindowHelper.WindowContent = img;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitFor(() => img.ActualHeight > 0, 3000);

			Assert.IsGreaterThan(0, img.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_Transitive_Asset_With_Link_Loaded()
		{
#if __SKIA__
			if (OperatingSystem.IsBrowser())
			{
				// Fails with a timeout. 
				// https://github.com/unoplatform/uno-private/issues/706
				Assert.Inconclusive("https://github.com/unoplatform/uno-private/issues/706");
			}
#endif

			string url = "ms-appx:///Uno.UI.RuntimeTests/Assets/TransitiveTest/colors300.png";
			var img = new Image();
			var SUT = new BitmapImage(new Uri(url));
			img.Source = SUT;

			TestServices.WindowHelper.WindowContent = img;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitFor(() => img.ActualHeight > 0, 3000);

			Assert.IsGreaterThan(0, img.ActualHeight);
		}

#if HAS_UNO
		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.IOS | RuntimeTestPlatforms.Android)]
		public async Task When_Path_Contains_Space()
		{
			var img = new Image { Source = "ms-appx:///Assets/image with space in path.png" };

			var imageOpened = false;
			var imageFailed = false;

			img.ImageOpened += (sender, args) => imageOpened = true;
			img.ImageFailed += (sender, args) => imageFailed = true;

			await UITestHelper.Load(img);
			await UITestHelper.WaitFor(() => imageOpened, 3000);
			await UITestHelper.WaitForIdle();

			Assert.IsTrue(imageOpened);
			Assert.IsFalse(imageFailed);
			Assert.IsTrue(img.ActualHeight > 0);
			if (ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				var screenshot = await UITestHelper.ScreenShot(img);
				ImageAssert.HasColorAt(screenshot, screenshot.Width / 2, screenshot.Height / 2, Microsoft.UI.Colors.Blue);
			}
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[PlatformSensitive]
		public async Task When_Explicit_BitmapImage_Relative_NonRooted()
		{
			ImageControls.When_Image SUT = new();

			TestServices.WindowHelper.WindowContent = SUT;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitFor(() => SUT.explicitRelativeNonRooted.ActualHeight > 0, 3000);

			Assert.IsGreaterThan(0, SUT.explicitRelativeNonRooted.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[PlatformSensitive]
		public async Task When_Relative_NonRooted()
		{
			ImageControls.When_Image SUT = new();

			TestServices.WindowHelper.WindowContent = SUT;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitFor(() => SUT.relativeNonRooted.ActualHeight > 0, 3000);

			Assert.IsGreaterThan(0, SUT.relativeNonRooted.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_Relative_Rooted()
		{
			ImageControls.When_Image SUT = new();

			TestServices.WindowHelper.WindowContent = SUT;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitFor(() => SUT.relativeRooted.ActualHeight > 0, 3000);

			Assert.IsGreaterThan(0, SUT.relativeRooted.ActualHeight);
		}


		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_AbsoluteLocal()
		{
			ImageControls.When_Image SUT = new();

			TestServices.WindowHelper.WindowContent = SUT;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitFor(() => SUT.absoluteLocal.ActualHeight > 0, 3000);

			Assert.IsGreaterThan(0, SUT.absoluteLocal.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_AbsoluteMain()
		{
			ImageControls.When_Image SUT = new();

			TestServices.WindowHelper.WindowContent = SUT;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitFor(() => SUT.absoluteMain.ActualHeight > 0, 3000);

			Assert.IsGreaterThan(0, SUT.absoluteMain.ActualHeight);
		}


		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_Image_Is_Loaded_From_URL()
		{
			string decoded_url = "https://uno-assets.platform.uno/tests/images/image with spaces.jpg";
			var img = new Image();
			var SUT = new BitmapImage(new Uri(decoded_url));
			img.Source = SUT;
			var opened = TestServices.WindowHelper.WaitForOpened(SUT);

			TestServices.WindowHelper.WindowContent = img;

			// A cold HTTPS fetch on CI simulators can exceed a few seconds; ImageFailed surfaces real network errors.
			try
			{
				await opened.WaitAsync(TimeSpan.FromSeconds(30));
			}
			catch (TimeoutException)
			{
				// The default HttpClient timeout is 100s, so a stalled connection raises neither event within 30s.
				// Only fail if the host answers a plain request quickly, which points at the image pipeline.
				if (!await IsHostResponsive(decoded_url))
				{
					Assert.Inconclusive($"The network is too slow or unreachable to load {decoded_url}.");
				}

				Assert.Fail($"Neither ImageOpened nor ImageFailed was raised within 30s for {decoded_url}.");
			}

			await TestServices.WindowHelper.WaitFor(() => img.ActualHeight > 0, 3000);

			Assert.IsGreaterThan(0, img.ActualHeight);
		}

		private static async Task<bool> IsHostResponsive(string url)
		{
			try
			{
				using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
				using var response = await client.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
				return response.IsSuccessStatusCode;
			}
			catch (Exception)
			{
				return false;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		public async Task When_Image_Source_Nullify()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var parent = new Border()
			{
				Width = 100,
				Height = 100,
				Background = new SolidColorBrush(Colors.White)
			};

			var SUT = new Image()
			{
				Width = 100,
				Height = 100,
				Stretch = Stretch.Fill
			};

			var imageOpened = false;
			SUT.ImageOpened += (_, _) => imageOpened = true;

			SUT.Source = new BitmapImage(new Uri("ms-appx:///Assets/square100.png"));

			parent.Child = SUT;
			WindowHelper.WindowContent = parent;
			await WindowHelper.WaitForLoaded(parent);

			await TestServices.WindowHelper.WaitFor(() => imageOpened, 3000);

			var result = await TakeScreenshot(parent);

			var sample = parent.GetRelativeCoords(SUT);
			var centerX = sample.X + sample.Width / 2;
			var centerY = sample.Y + sample.Height / 2;

			ImageAssert.HasPixels(
				result,
				ExpectedPixels.At(centerX, centerY).Named("center with image").Pixel(Colors.Blue));

			SUT.Source = null;
			await WindowHelper.WaitForIdle();
			result = await TakeScreenshot(parent);

			ImageAssert.HasPixels(
				result,
				ExpectedPixels.At(centerX, centerY).Named("center without image").Pixel(Colors.White));
		}

#if !WINAPPSDK
		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
#if __SKIA__
		[Ignore("Currently fails on macOS, part of #9282! epic and Monochromatic Image not supported for SKIA")]
#endif
		public async Task When_Image_Is_Monochromatic()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var red = Colors.Red;

			var parent = new Border()
			{
				Width = 100,
				Height = 150,
				Background = new SolidColorBrush(Colors.Blue)
			};

			var SUT = new Image()
			{
				Width = 100,
				Height = 150,
				Source = new BitmapImage(new Uri("ms-appx:///Assets/test_image_100_150.png")),
				Stretch = Stretch.UniformToFill,
				MonochromeColor = Colors.Red
			};

			parent.Child = SUT;

			TestServices.WindowHelper.WindowContent = parent;
			await WindowHelper.WaitForLoaded(parent);

			var snapshot = await TakeScreenshot(parent);

			var sample = parent.GetRelativeCoords(SUT);
			var centerX = sample.X + sample.Width / 2;
			var centerY = sample.Y + sample.Height / 2;

			ImageAssert.HasPixels(
				snapshot,
				ExpectedPixels
					.At(centerX, centerY)
					.Named("center")
					.WithPixelTolerance(1, 1)
					.Pixel(red),
				ExpectedPixels
					.At(sample.X, sample.Y)
					.Named("top-left")
					.WithPixelTolerance(1, 1)
					.Pixel(red),
				ExpectedPixels
					.At(sample.X + sample.Width - 1f, sample.Y)
					.Named("top-right")
					.WithPixelTolerance(1, 1)
					.Pixel(red),
				ExpectedPixels
					.At(sample.X, sample.Y + sample.Height - 1f)
					.Named("bottom-left")
					.WithPixelTolerance(1, 1)
					.Pixel(red),
				ExpectedPixels
					.At(sample.X + sample.Width - 1f, sample.Y + sample.Height - 1f)
					.Named("bottom-right")
					.WithPixelTolerance(1, 1)
					.Pixel(red));
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[PlatformSensitive]
		public async Task When_BitmapImage_Should_Have_Correct_Event_Sequence()
		{
			var logs = new List<string>();
			var image = new Image();

			var bitmapImage = new BitmapImage(new Uri("ms-appx:///Assets/test_image_100_150.png"));
			bitmapImage.ImageFailed += BitmapImage_ImageFailed;
			bitmapImage.DownloadProgress += BitmapImage_DownloadProgress;
			bitmapImage.ImageOpened += BitmapImage_ImageOpened;
			image.ImageFailed += Image_ImageFailed;
			image.ImageOpened += Image_ImageOpened;
			var imageOpened = false;

			void BitmapImage_ImageFailed(object sender, ExceptionRoutedEventArgs e) => logs.Add("BitmapImage_ImageFailed");
			void BitmapImage_DownloadProgress(object sender, DownloadProgressEventArgs e) => logs.Add("BitmapImage_DownloadProgress");
			void BitmapImage_ImageOpened(object sender, RoutedEventArgs e) => logs.Add($"BitmapImage_ImageOpened. {bitmapImage.PixelWidth}x{bitmapImage.PixelHeight}");
			void Image_ImageFailed(object sender, ExceptionRoutedEventArgs e) => logs.Add("Image_ImageFailed");
			void Image_ImageOpened(object sender, RoutedEventArgs e)
			{
				logs.Add("Image_ImageOpened");
				imageOpened = true;
			}

			image.Source = bitmapImage;

			TestServices.WindowHelper.WindowContent = image;
			await WindowHelper.WaitForLoaded(image);
			await TestServices.WindowHelper.WaitFor(() => imageOpened);

			Assert.HasCount(2, logs, string.Join(Environment.NewLine, logs));
			Assert.AreEqual("BitmapImage_ImageOpened. 100x150", logs[0]);
			Assert.AreEqual("Image_ImageOpened", logs[1]);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[PlatformSensitive]
		public async Task When_Loaded_From_AppData_LocalFolder()
		{
			var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/test_image_100_150.png"));
			await file.CopyAsync(ApplicationData.Current.LocalFolder, "newfile.png", NameCollisionOption.ReplaceExisting);
			var uri = new Uri($"ms-appdata:///Local/newfile.png");
			var bitmapImage = new BitmapImage(uri);
			var image = new Image() { Source = bitmapImage };
			TestServices.WindowHelper.WindowContent = image;
			await WindowHelper.WaitForLoaded(image);
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("ms-appx:///Assets/couch.svg")]
		[DataRow("ms-appx:///Uno.UI.RuntimeTests/Assets/couch.svg")]
		[DataRow("ms-appx:///Uno.UI.RuntimeTests/Assets/help.svg")]
		public async Task When_SVGImageSource(string imagePath)
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive("RenderTargetBitmap is not supported on this platform");
			}

			var svgImageSource = new SvgImageSource(new Uri(imagePath));
			var image = new Image() { Source = svgImageSource, Width = 100, Height = 100 };
			TestServices.WindowHelper.WindowContent = image;
			await WindowHelper.WaitForLoaded(image);
		}

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)] // No sockets in the browser
		public async Task When_SVGImageSource_Assigned_While_Opening()
		{
			// The source starts opening as soon as its UriSource is set, so an Image given the source in the same tick
			// subscribes while that open is still in flight. A slow server keeps it in flight deterministically.
			const string svg = "<svg xmlns='http://www.w3.org/2000/svg' width='100' height='100'><rect width='100' height='100' fill='red'/></svg>";
			using var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
			server.Start();
			var port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
			var serving = ServeOnceAsync(server, svg);

			var svgImageSource = new SvgImageSource(new Uri($"http://127.0.0.1:{port}/red.svg"));
			var image = new Image() { Source = svgImageSource, Width = 100, Height = 100 };
			var imageOpened = false;
			image.ImageOpened += (_, _) => imageOpened = true;

			var border = new Border() { Background = new SolidColorBrush(Colors.White), Child = image };
			await UITestHelper.Load(border);
			await serving;
			await WindowHelper.WaitFor(() => imageOpened);

			var screenshot = await UITestHelper.ScreenShot(border);
			ImageAssert.HasColorAt(screenshot, screenshot.Width / 2, screenshot.Height / 2, Colors.Red, tolerance: 10);

			static async Task ServeOnceAsync(System.Net.Sockets.TcpListener server, string body)
			{
				using var client = await server.AcceptTcpClientAsync();
				using var stream = client.GetStream();
				var buffer = new byte[4096];
				_ = await stream.ReadAsync(buffer);
				await Task.Delay(200);

				var payload = Encoding.UTF8.GetBytes(body);
				var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: image/svg+xml\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
				try
				{
					await stream.WriteAsync(header);
					await stream.WriteAsync(payload);
				}
				catch (System.IO.IOException)
				{
					// The client gave up on the request; the assertions report the outcome.
				}
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(true)]
		[DataRow(false)]
		[PlatformSensitive]
		public async Task When_SVGImageSource_SetSourceAsync_File_Stream(bool assignSourceFirst)
		{
			// The file stream is read asynchronously, so the load is still in flight when anything re-opens the source.
			var file = await CreateSvgFileAsync("red");
			var svgImageSource = new SvgImageSource();
			var opened = false;
			SvgImageSourceLoadStatus? failedStatus = null;
			svgImageSource.Opened += (_, _) => opened = true;
			svgImageSource.OpenFailed += (_, e) => failedStatus = e.Status;

			var image = new Image() { Width = 100, Height = 100 };
			var border = new Border() { Background = new SolidColorBrush(Colors.White), Child = image };
			await UITestHelper.Load(border);

			if (assignSourceFirst)
			{
				image.Source = svgImageSource;
			}

			using (var stream = await file.OpenReadAsync())
			{
				Assert.AreEqual(SvgImageSourceLoadStatus.Success, await svgImageSource.SetSourceAsync(stream));
			}

			if (!assignSourceFirst)
			{
				image.Source = svgImageSource;
			}

			await WindowHelper.WaitFor(() => opened, message: "SvgImageSource.Opened was not raised.");
			Assert.IsNull(failedStatus);
			await AssertCenterColor(border, Colors.Red);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_SVGImageSource_SetSourceAsync_Twice()
		{
			var svgImageSource = new SvgImageSource();
			var openedCount = 0;
			svgImageSource.Opened += (_, _) => openedCount++;
			var image = new Image() { Source = svgImageSource, Width = 100, Height = 100 };
			var border = new Border() { Background = new SolidColorBrush(Colors.White), Child = image };
			await UITestHelper.Load(border);

			await SetSourceAndAssert("red", Colors.Red);
			await SetSourceAndAssert("blue", Colors.Blue);

			// As on WinUI, only the first load of a source raises Opened.
			Assert.AreEqual(1, openedCount);

			async Task SetSourceAndAssert(string fill, Color expectedColor)
			{
				var file = await CreateSvgFileAsync(fill);
				using (var stream = await file.OpenReadAsync())
				{
					Assert.AreEqual(SvgImageSourceLoadStatus.Success, await svgImageSource.SetSourceAsync(stream));
				}

				await AssertCenterColor(border, expectedColor);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SVGImageSource_SetSourceAsync_Not_Svg()
		{
			// WinUI completes the operation with E_INVALIDARG and reports the status through OpenFailed.
			var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/test_image_100_150.png"));
			var svgImageSource = new SvgImageSource();
			SvgImageSourceLoadStatus? failedStatus = null;
			svgImageSource.OpenFailed += (_, e) => failedStatus = e.Status;

			using (var stream = await file.OpenReadAsync())
			{
				await Assert.ThrowsExactlyAsync<ArgumentException>(async () => await svgImageSource.SetSourceAsync(stream));
			}

			await WindowHelper.WaitFor(() => failedStatus is not null, message: "SvgImageSource.OpenFailed was not raised.");
			Assert.AreEqual(SvgImageSourceLoadStatus.InvalidFormat, failedStatus);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_SVGImageSource_Reloaded_Then_ImageOpened_Once()
		{
			// WinUI raises ImageOpened on the images showing an SVG source together with the source's Opened, so only
			// for its first load.
			var svgImageSource = new SvgImageSource();
			var image1 = new Image() { Source = svgImageSource, Width = 100, Height = 100 };
			var image2 = new Image() { Source = svgImageSource, Width = 100, Height = 100 };
			var opened1 = 0;
			var opened2 = 0;
			image1.ImageOpened += (_, _) => opened1++;
			image2.ImageOpened += (_, _) => opened2++;
			await UITestHelper.Load(new StackPanel() { Children = { image1, image2 } });

			foreach (var (fill, color) in new[] { ("red", Colors.Red), ("blue", Colors.Blue) })
			{
				var file = await CreateSvgFileAsync(fill);
				using (var stream = await file.OpenReadAsync())
				{
					Assert.AreEqual(SvgImageSourceLoadStatus.Success, await svgImageSource.SetSourceAsync(stream));
				}

				await AssertCenterColor(image1, color);
				await AssertCenterColor(image2, color);
			}

			Assert.AreEqual(1, opened1);
			Assert.AreEqual(1, opened2);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_SVGImageSource_Reloaded_Before_Measure_Then_ImageOpened_Once()
		{
			// A collapsed image isn't measured, so it still holds the first load's data when the second load arrives.
			var svgImageSource = new SvgImageSource();
			var image = new Image() { Source = svgImageSource, Width = 100, Height = 100, Visibility = Visibility.Collapsed };
			var opened = 0;
			image.ImageOpened += (_, _) => opened++;
			var border = new Border() { Width = 100, Height = 100, Child = image };
			await UITestHelper.Load(border);

			foreach (var fill in new[] { "red", "blue" })
			{
				var file = await CreateSvgFileAsync(fill);
				using var stream = await file.OpenReadAsync();
				Assert.AreEqual(SvgImageSourceLoadStatus.Success, await svgImageSource.SetSourceAsync(stream));
			}

			image.Visibility = Visibility.Visible;
			await WindowHelper.WaitFor(() => image.ActualWidth > 0, message: "The image was not laid out.");
			await AssertCenterColor(border, Colors.Blue);
			Assert.AreEqual(1, opened);
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(true)]
		[DataRow(false)]
		[PlatformSensitive]
		public async Task When_SVGImageSource_SetSourceAsync_From_Opened(bool assignSourceFirst)
		{
			// The Opened handler gives the source another stream while the first operation is still running. Memory
			// streams, so that each load can complete without waiting.
			var svgImageSource = new SvgImageSource();
			var image = new Image() { Width = 100, Height = 100 };
			var border = new Border() { Background = new SolidColorBrush(Colors.White), Child = image };
			await UITestHelper.Load(border);

			if (assignSourceFirst)
			{
				image.Source = svgImageSource;
			}

			Task<SvgImageSourceLoadStatus> reload = null;
			svgImageSource.Opened += (_, _) => reload ??= svgImageSource.SetSourceAsync(CreateSvgStream("blue")).AsTask();

			// As on WinUI, the reload cancels the first operation.
			await Assert.ThrowsExactlyAsync<TaskCanceledException>(async () => await svgImageSource.SetSourceAsync(CreateSvgStream("red")));
			Assert.IsNotNull(reload);
			Assert.AreEqual(SvgImageSourceLoadStatus.Success, await reload);

			image.Source = svgImageSource;
			await AssertCenterColor(border, Colors.Blue);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_SVGImageSource_SetSourceAsync_From_OpenFailed()
		{
			// The OpenFailed handler of a stream that isn't SVG gives the source a valid one: each operation reports its
			// own outcome, as on WinUI.
			var png = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/test_image_100_150.png"));
			var svgImageSource = new SvgImageSource();
			var image = new Image() { Source = svgImageSource, Width = 100, Height = 100 };
			var border = new Border() { Background = new SolidColorBrush(Colors.White), Child = image };
			await UITestHelper.Load(border);

			using var svgStream = await (await CreateSvgFileAsync("red")).OpenReadAsync();
			Task<SvgImageSourceLoadStatus> retry = null;
			TypedEventHandler<SvgImageSource, SvgImageSourceFailedEventArgs> onOpenFailed = (_, _) => retry ??= svgImageSource.SetSourceAsync(svgStream).AsTask();
			svgImageSource.OpenFailed += onOpenFailed;

			try
			{
				using (var pngStream = await png.OpenReadAsync())
				{
					await Assert.ThrowsExactlyAsync<ArgumentException>(async () => await svgImageSource.SetSourceAsync(pngStream));
				}

				// WinUI can raise OpenFailed after the failed operation has completed.
				await WindowHelper.WaitFor(() => retry is not null, message: "SvgImageSource.OpenFailed was not raised.");
				Assert.AreEqual(SvgImageSourceLoadStatus.Success, await retry);
				await AssertCenterColor(border, Colors.Red);
			}
			finally
			{
				// A late OpenFailed must not reach svgStream once it's disposed: the exception would crash the test run.
				svgImageSource.OpenFailed -= onOpenFailed;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		[PlatformSensitive]
		public async Task When_SVGImageSource_SetSourceAsync_From_Image_ImageOpened(bool collapsed)
		{
			// As on WinUI, an image raises ImageOpened once the operation has completed, so a stream set from its handler
			// doesn't cancel the operation. A brush raises it before (see Given_ImageBrush).
			var svgImageSource = new SvgImageSource();
			var image = new Image() { Source = svgImageSource, Width = 100, Height = 100, Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible };
			var border = new Border() { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.White), Child = image };
			await UITestHelper.Load(border);

			using var blue = await (await CreateSvgFileAsync("blue")).OpenReadAsync();
			Task<SvgImageSourceLoadStatus> reload = null;
			image.ImageOpened += (_, _) => reload ??= svgImageSource.SetSourceAsync(blue).AsTask();

			using (var red = await (await CreateSvgFileAsync("red")).OpenReadAsync())
			{
				Assert.AreEqual(SvgImageSourceLoadStatus.Success, await svgImageSource.SetSourceAsync(red));
			}

			image.Visibility = Visibility.Visible;
			await WindowHelper.WaitFor(() => reload is not null, message: "Image.ImageOpened was not raised.");
			Assert.AreEqual(SvgImageSourceLoadStatus.Success, await reload);
			await AssertCenterColor(border, Colors.Blue);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)] // No sockets in the browser
		public async Task When_SVGImageSource_SetSourceAsync_Replaced_Before_Published()
		{
			// The Opened handler queues a new UriSource that runs after the load completed and before it is published, and
			// whose load never completes: the operation still completes, with Success as on WinUI, rather than waiting.
			using var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
			server.Start();
			var stalled = new Uri($"http://127.0.0.1:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}/stalled.svg");
			var svgImageSource = new SvgImageSource();
			var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
			svgImageSource.Opened += (_, _) => dispatcher.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () => svgImageSource.UriSource = stalled);

			var operation = svgImageSource.SetSourceAsync(CreateSvgStream("red")).AsTask();

			Assert.AreSame(operation, await Task.WhenAny(operation, Task.Delay(5000)), "The operation did not complete.");
			Assert.AreEqual(SvgImageSourceLoadStatus.Success, await operation);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_SVGImageSource_UriSource_Set_While_SetSourceAsync_Pending()
		{
			// A UriSource set while the operation's load is still reading replaces the stream. As on WinUI, the operation
			// still succeeds (only another SetSourceAsync cancels it).
			var blue = await CreateSvgFileAsync("blue");
			var svgImageSource = new SvgImageSource();
			var opened = false;
			svgImageSource.Opened += (_, _) => opened = true;
			var image = new Image() { Source = svgImageSource, Width = 100, Height = 100 };
			var border = new Border() { Background = new SolidColorBrush(Colors.White), Child = image };
			await UITestHelper.Load(border);

			using var red = await (await CreateSvgFileAsync("red")).OpenReadAsync();
			var operation = svgImageSource.SetSourceAsync(red).AsTask();
			svgImageSource.UriSource = new Uri($"ms-appdata:///local/{blue.Name}");

			Assert.AreEqual(SvgImageSourceLoadStatus.Success, await operation);
			await WindowHelper.WaitFor(() => opened, timeoutMS: 5000, message: "The URI's content was not opened.");
#if HAS_UNO
			// The URI, set last, is drawn. WinUI draws whichever of the stream's read and the URI's download ends last:
			// SvgImageSource::OnStreamReadCompleted sets the stream's bytes whatever the UriSource is by then.
			await AssertCenterColor(border, Colors.Blue);
#endif
		}

		private static Windows.Storage.Streams.IRandomAccessStream CreateSvgStream(string fill)
			=> System.IO.WindowsRuntimeStreamExtensions.AsRandomAccessStream(new System.IO.MemoryStream(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' width='100' height='100'><rect width='100' height='100' fill='{fill}'/></svg>")));

		private static async Task<StorageFile> CreateSvgFileAsync(string fill)
		{
			// A file of its own for each call: the source may keep the stream it was given open.
			var file = await ApplicationData.Current.LocalFolder.CreateFileAsync($"svg-stream-{fill}.svg", CreationCollisionOption.GenerateUniqueName);
			await FileIO.WriteTextAsync(file, $"<svg xmlns='http://www.w3.org/2000/svg' width='100' height='100'><rect width='100' height='100' fill='{fill}'/></svg>");
			return file;
		}

		private static async Task AssertCenterColor(FrameworkElement element, Color expected)
		{
			await WindowHelper.WaitForIdle();
			var screenshot = await UITestHelper.ScreenShot(element);
			ImageAssert.HasColorAt(screenshot, screenshot.Width / 2, screenshot.Height / 2, expected, tolerance: 10);
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false, DisplayName = "Same Image")]
		[DataRow(true, DisplayName = "Another Image")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop | RuntimeTestPlatforms.WinAppSDK)] // Loopback image server
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25114")]
		public async Task When_Source_Shown_Again_While_It_Opens_Again_Then_AutoSized_Image_Keeps_Its_Size(bool anotherImage)
		{
			// A source nothing displayed for more than the release delay (1 s, as on WinUI) may have released its pixels: with the
			// bitmap cache off, its URI downloads again once it is shown again. An auto-sized Image showing it then, the one that
			// showed it before or another one (a recycled item), must have the image's size meanwhile, not lay out at 0×0.
			using var server = await GatedImageServer.StartAsync();
			server.ReleaseResponses();
#if HAS_UNO
			var cacheWasEnabled = FeatureConfiguration.Image.EnableBitmapImageCache;
			var maxUndisplayedImageBytes = FeatureConfiguration.Image.MaxUndisplayedImageBytes;
#endif

			try
			{
#if HAS_UNO
				FeatureConfiguration.Image.EnableBitmapImageCache = false;
				FeatureConfiguration.Image.MaxUndisplayedImageBytes = 0; // Released once the pass after it left ends.
#endif
				var bitmap = new BitmapImage(server.Uri);
				var image = CreateAutoSizedImage(bitmap);
				var opened = false;
				image.ImageOpened += (_, _) => opened = true;
				var panel = new StackPanel { Children = { image } };

				await UITestHelper.Load(panel, x => x.IsLoaded);
				await WindowHelper.WaitFor(() => opened, message: "Pre-condition: the image opens");
				await WindowHelper.WaitForIdle();
				var size = new Size(image.ActualWidth, image.ActualHeight);
				Assert.IsTrue(size.Width > 0 && size.Height > 0, "Pre-condition: the Image takes the size of its image");

				server.HoldResponses();
				panel.Children.Remove(image);
				await WindowHelper.WaitForIdle();
				await Task.Delay(1500);

				// The layout changed meanwhile, so a returning Image is measured again.
				panel.Width = 300;
				var shown = anotherImage ? CreateAutoSizedImage(bitmap) : image;
				panel.Children.Add(shown);
				await UITestHelper.WaitForLoaded(shown, x => x.IsLoaded);
				await WindowHelper.WaitForIdle();
#if HAS_UNO
				await WindowHelper.WaitFor(() => server.RequestCount == 2, message: "Pre-condition: the released image downloads again");
				await WindowHelper.WaitForIdle();
#endif
				Assert.AreEqual(size, new Size(shown.ActualWidth, shown.ActualHeight), "The Image has the image's size while its source opens again");

				server.ReleaseResponses();
#if HAS_UNO
				await WindowHelper.WaitFor(() => bitmap.IsOpened, message: "Pre-condition: the source opens again");
#endif
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(size, new Size(shown.ActualWidth, shown.ActualHeight), "The Image keeps that size once its source opened again");
			}
			finally
			{
				WindowHelper.WindowContent = null;
#if HAS_UNO
				FeatureConfiguration.Image.EnableBitmapImageCache = cacheWasEnabled;
				FeatureConfiguration.Image.MaxUndisplayedImageBytes = maxUndisplayedImageBytes;
#endif
			}

			static Image CreateAutoSizedImage(ImageSource source) => new Image
			{
				Stretch = Stretch.None,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Source = source,
			};
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25114")]
		public async Task When_Image_Never_In_Tree_Then_Source_Not_Opened()
		{
			// As on WinUI, an Image opens its source once it is in the live tree.
			var bitmap = new BitmapImage();
			var opened = 0;
			var failed = 0;
			bitmap.ImageOpened += (_, _) => opened++;
			bitmap.ImageFailed += (_, _) => failed++;
			bitmap.UriSource = new Uri("ms-appx:///Assets/square100.png");
			var image = new Image { Source = bitmap };

			await Task.Delay(1000);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, opened, "An Image outside the tree must not open its source");
			Assert.AreEqual(0, failed, "An Image outside the tree must not open its source");

			await UITestHelper.Load(image);
			await WindowHelper.WaitFor(() => opened == 1, message: "The Image opens its source once in the tree");
			WindowHelper.WindowContent = null;
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SVGImageSource_Uri_Is_Null()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var svgImageSource = new SvgImageSource(null);
			var image = new Image() { Source = svgImageSource, Width = 100, Height = 100 };
			TestServices.WindowHelper.WindowContent = image;
			await WindowHelper.WaitForLoaded(image);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SVGImageSource_Uri_Is_Set_Null()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var svgImageSource = new SvgImageSource(new Uri("ms-appx:///Assets/couch.svg"));
			svgImageSource.UriSource = null;
			var image = new Image() { Source = svgImageSource, Width = 100, Height = 100 };
			TestServices.WindowHelper.WindowContent = image;
			await WindowHelper.WaitForLoaded(image);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_ImageFailed()
		{
			var image = new Image() { Width = 100, Height = 100 };
			TestServices.WindowHelper.WindowContent = image;
			await WindowHelper.WaitForLoaded(image);
			bool imageFailedRaised = false;
			image.ImageFailed += (s, e) =>
			{
				imageFailedRaised = true;
			};
			image.Source = new BitmapImage(new Uri("ms-appx:///image/definitely/does/not/exist.png"));

			await WindowHelper.WaitFor(() => imageFailedRaised);
		}

#if __SKIA__
		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		[RequiresScaling(1f)]
		[Ignore("We are no longer using CatmullRom in favor of better performance.")]
		public async Task When_Png_Should_Have_High_Quality()
		{
			var image = new Image() { Width = 100, Height = 100 };
			await UITestHelper.Load(image);
			bool imageOpenedRaised = false;
			image.ImageOpened += (s, e) =>
			{
				imageOpenedRaised = true;
			};

			image.Source = new BitmapImage(new Uri("ms-appx:///Assets/Icons/star_empty.png"));

			await WindowHelper.WaitFor(() => imageOpenedRaised);

			var storageFile = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Icons/star_empty.png"));
			var buffer = await FileIO.ReadBufferAsync(storageFile);
			var data = buffer.ToArray();

			var skBitmap = SKBitmap.FromImage(SKImage.FromEncodedData(data));

			var bitmap = await UITestHelper.ScreenShot(image);

			Assert.AreEqual(72, skBitmap.Width);
			Assert.AreEqual(72, skBitmap.Height);


			var skBitmapScaled = new SKBitmap(skBitmap.Info with { Width = 100, Height = 100 });

			Assert.IsTrue(skBitmap.ScalePixels(skBitmapScaled, new SKSamplingOptions(SKCubicResampler.CatmullRom)));

			for (int x = 0; x < 100; x++)
			{
				for (int y = 0; y < 100; y++)
				{
					var skColor = skBitmapScaled.GetPixel(x, y);
					var color1 = new Color(skColor.Alpha, skColor.Red, skColor.Green, skColor.Blue);
					var color2 = bitmap.GetPixel(x, y);
					if (color1 != color2)
					{
						Assert.Fail($"Color mismatch at {x}, {y}: {color1} != {color2}");
					}
				}
			}
		}
#endif

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		public async Task When_Exif_Rotated_MsAppx()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			await When_Exif_Rotated_Common(new Uri("ms-appx:///Assets/testimage_exif_rotated.jpg"));
		}

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		public async Task When_Exif_Rotated_MsAppx_Unequal_Dimensions()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var uri = new Uri("ms-appx:///Assets/testimage_exif_rotated_different_dimensions.jpg");
			var image = new Image();
			var bitmapImage = new BitmapImage(uri);
			var imageOpened = false;
			image.ImageOpened += (_, _) => imageOpened = true;
			image.Source = bitmapImage;
			WindowHelper.WindowContent = image;
			await WindowHelper.WaitForLoaded(image);
			await WindowHelper.WaitFor(() => imageOpened);
			var screenshot = await TakeScreenshot(image);
			ImageAssert.HasColorAt(screenshot, 5, screenshot.Height / 2, Color.FromArgb(0xFF, 0xED, 0x1B, 0x24), tolerance: 5);
			ImageAssert.HasColorAt(screenshot, screenshot.Width / 2.2f, screenshot.Height / 2, Color.FromArgb(0xFF, 0xED, 0x1B, 0x24), tolerance: 5);
			ImageAssert.HasColorAt(screenshot, screenshot.Width / 1.8f, screenshot.Height / 2, Color.FromArgb(0xFF, 0x23, 0xB1, 0x4D), tolerance: 5);
			ImageAssert.HasColorAt(screenshot, screenshot.Width - 5, screenshot.Height / 2, Color.FromArgb(0xFF, 0x23, 0xB1, 0x4D), tolerance: 5);

		}

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		public async Task When_Exif_Rotated_MsAppData()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/testimage_exif_rotated.jpg"));
			var fileName = $"{Guid.NewGuid()}.jpg";
			await file.CopyAsync(ApplicationData.Current.LocalFolder, fileName);
			var uri = new Uri($"ms-appdata:///Local/{fileName}");
			await When_Exif_Rotated_Common(uri);
		}

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/20727")]
		public async Task When_Alpha_Blending()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive("RenderTargetBitmap is not supported on this platform");
			}

			// Image generated with
			// using SkiaSharp;
			// var width = 100;
			// var height = 100;
			// var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
			// var idx = 0;
			// for (int i = 0; i < height; i++)
			// {
			// 	for (int j = 0; j < width; j++)
			// 	{
			// 		bitmap.SetPixel(j, i, new SKColor(0, 127, 0, 127));
			// 	}
			// }
			// using (var fs = new FileStream("when_alpha_blending.png", FileMode.OpenOrCreate))
			// {
			// 	bitmap.Encode(SKEncodedImageFormat.Png, 100).SaveTo(fs);
			// }
			var SUT = new Image { Source = new BitmapImage { UriSource = new Uri("ms-appx:///Assets/when_alpha_blending.png") } };
			var loaded = false;
			SUT.ImageOpened += (_, _) => loaded = true;
			var border = new Border()
			{
				Width = 100,
				Height = 100,
				Background = new SolidColorBrush(Colors.White),
				Child = SUT
			};
			await UITestHelper.Load(border);
			await UITestHelper.WaitFor(() => loaded);
			var screenShot = await UITestHelper.ScreenShot(border);
			ImageAssert.HasColorAt(screenShot, screenShot.Width / 2, screenShot.Height / 2, Color.FromArgb(0xFF, 0x80, 0xBF, 0x80));
		}

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		public async Task When_Exif_Rotated_From_Stream()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/testimage_exif_rotated.jpg"));
			var image = new Image();
			var bitmapImage = new BitmapImage();
			await bitmapImage.SetSourceAsync(await file.OpenReadAsync());

			var imageOpened = false;
			image.ImageOpened += (_, _) => imageOpened = true;
			image.Source = bitmapImage;
			WindowHelper.WindowContent = image;
			await WindowHelper.WaitForLoaded(image);
			await WindowHelper.WaitFor(() => imageOpened);
			var screenshot = await TakeScreenshot(image);
			ImageAssert.HasColorAt(screenshot, screenshot.Width / 2, 5, Color.FromArgb(0xFF, 0x23, 0xB1, 0x4D), tolerance: 5);
			ImageAssert.HasColorAt(screenshot, screenshot.Width / 2, screenshot.Height - 5, Color.FromArgb(0xFF, 0xED, 0x1B, 0x24), tolerance: 5);
		}

		private async Task When_Exif_Rotated_Common(Uri uri)
		{
			var image = new Image();
			var bitmapImage = new BitmapImage(uri);
			var imageOpened = false;
			image.ImageOpened += (_, _) => imageOpened = true;
			image.Source = bitmapImage;
			WindowHelper.WindowContent = image;
			await WindowHelper.WaitForLoaded(image);
			await WindowHelper.WaitFor(() => imageOpened);
			var screenshot = await TakeScreenshot(image);
			ImageAssert.HasColorAt(screenshot, screenshot.Width / 2, 5, Color.FromArgb(0xFF, 0x23, 0xB1, 0x4D), tolerance: 5);
			ImageAssert.HasColorAt(screenshot, screenshot.Width / 2, screenshot.Height - 5, Color.FromArgb(0xFF, 0xED, 0x1B, 0x24), tolerance: 5);
		}

		private Task<RawBitmap> TakeScreenshot(FrameworkElement SUT)
			=> UITestHelper.ScreenShot(SUT);

#if __SKIA__
		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_StaticWebP_Loads()
		{
			var image = new Image
			{
				Width = 100,
				Height = 100,
				Source = new BitmapImage(new Uri("ms-appx:///Assets/Formats/uno-overalls.webp")),
			};

			var imageOpened = false;
			image.ImageOpened += (_, _) => imageOpened = true;
			image.ImageFailed += (_, e) => Assert.Fail($"ImageFailed: {e.ErrorMessage}");

			await UITestHelper.Load(image);
			await WindowHelper.WaitFor(() => imageOpened, message: "Static WebP should fire ImageOpened");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		public async Task When_AnimatedWebP_Loads()
		{
			var image = new Image
			{
				Width = 100,
				Height = 100,
				Source = new BitmapImage(new Uri("ms-appx:///Assets/Formats/animated.webp")),
			};

			var imageOpened = false;
			image.ImageOpened += (_, _) => imageOpened = true;
			image.ImageFailed += (_, e) => Assert.Fail($"ImageFailed: {e.ErrorMessage}");

			await UITestHelper.Load(image);
			await WindowHelper.WaitFor(() => imageOpened, message: "Animated WebP should fire ImageOpened");
		}

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		public async Task When_AnimatedWebP_Changes_Frames()
		{
			var image = new Image
			{
				Width = 100,
				Height = 100,
				Source = new BitmapImage(new Uri("ms-appx:///Assets/Formats/animated.webp")),
			};

			var imageOpened = false;
			image.ImageOpened += (_, _) => imageOpened = true;

			await UITestHelper.Load(image);
			await WindowHelper.WaitFor(() => imageOpened, message: "Animated WebP should fire ImageOpened");

			// Take first screenshot.
			var screenshot1 = await UITestHelper.ScreenShot(image);
			var pixel1 = screenshot1.GetPixel(screenshot1.Width / 2, screenshot1.Height / 2);

			// Poll until the center pixel changes (animation has frames every 200ms).
			// Use a polling loop instead of a fixed delay to avoid flakiness on slow CI.
			var changed = false;
			var sw = Stopwatch.StartNew();
			while (sw.Elapsed < TimeSpan.FromSeconds(5))
			{
				await Task.Delay(100);
				var screenshot2 = await UITestHelper.ScreenShot(image);
				var pixel2 = screenshot2.GetPixel(screenshot2.Width / 2, screenshot2.Height / 2);
				if (pixel2 != pixel1)
				{
					changed = true;
					break;
				}
			}

			Assert.IsTrue(changed, "Animated WebP should show different frames over time");
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25543")]
		public async Task When_AnimatedGif_From_Stream_Changes_Frames()
			=> await AssertFramesAdvance(await FromStreamAsync("ms-appx:///Assets/Formats/animated.gif"), "An animated GIF set from a stream");

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25543")]
		public async Task When_AnimatedWebP_From_Stream_Changes_Frames()
			=> await AssertFramesAdvance(await FromStreamAsync("ms-appx:///Assets/Formats/animated.webp"), "An animated WebP set from a stream");

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25543")]
		public async Task When_AnimatedGif_From_Uri_Without_Extension_Changes_Frames()
		{
			var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Formats/animated.gif"));
			var copy = await file.CopyAsync(ApplicationData.Current.LocalFolder, Guid.NewGuid().ToString("N"));
			try
			{
				var bitmap = new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache, UriSource = new Uri($"ms-appdata:///Local/{copy.Name}") };
				await AssertFramesAdvance(bitmap, "An animated GIF from a URI without an extension");
			}
			finally
			{
				await copy.DeleteAsync();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25543")]
		public async Task When_Encoded_Image_May_Be_Animated()
		{
			// Content that may be animated skips the browser decode, which keeps only the first frame.
			static bool MayBeAnimated(ReadOnlySpan<byte> encoded) => Uno.Helpers.ImageSourceHelpers.MayBeAnimated(encoded);

			Assert.IsTrue(MayBeAnimated(await ReadAssetAsync("ms-appx:///Assets/Formats/animated.gif")));
			Assert.IsTrue(MayBeAnimated(await ReadAssetAsync("ms-appx:///Assets/Formats/uno-overalls.gif")), "Any GIF may be animated");
			Assert.IsTrue(MayBeAnimated("GIF87a"u8));
			Assert.IsTrue(MayBeAnimated(await ReadAssetAsync("ms-appx:///Assets/Formats/animated.webp")));

			Assert.IsFalse(MayBeAnimated(await ReadAssetAsync("ms-appx:///Assets/Formats/uno-overalls.webp")), "An extended WebP without the animation flag is still");
			Assert.IsFalse(MayBeAnimated("RIFF\0\0\0\0WEBPVP8 \0\0\0\0\x02"u8), "A simple lossy WebP is still");
			Assert.IsFalse(MayBeAnimated("RIFF\0\0\0\0WEBPVP8L\0\0\0\0\x02"u8), "A simple lossless WebP is still");
			Assert.IsFalse(MayBeAnimated("RIFF\0\0\0\0WEBPVP8X\0\0\0\0"u8), "A truncated header is not read past its end");
			Assert.IsFalse(MayBeAnimated(await ReadAssetAsync("ms-appx:///Assets/Formats/uno-overalls.png")));
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25543")]
		[DataRow("ms-appx:///Assets/Formats/animated.gif", 480)]
		[DataRow("ms-appx:///Assets/Formats/animated.webp", 24)]
		public async Task When_Codec_Declines_Animated_Image_Then_Browser_Shows_It(string uri, int size)
		{
			// A codec that can't decode the animation (as the managed decoder can't an animated WebP) leaves its first
			// frame to the browser decode, as before the content check sent the image to the codec.
			using var _ = DecliningDecoder.Register();
			var bitmap = await FromStreamAsync(uri);
			var image = new Image { Width = 100, Height = 100, Source = bitmap };
			string failure = null;
			var opened = false;
			image.ImageOpened += (_, _) => opened = true;
			image.ImageFailed += (_, e) => failure = e.ErrorMessage;

			await UITestHelper.Load(image);
			await WindowHelper.WaitFor(() => opened || failure is not null, timeoutMS: 10000, message: "The image should open or fail");

			Assert.IsNull(failure, $"The image failed to open: {failure}");
			Microsoft.UI.Composition.CompositionImageSurface surface = null;
			bitmap.Subscribe(data => surface = data.CompositionSurface as Microsoft.UI.Composition.CompositionImageSurface).Dispose();
			Assert.IsNotNull(surface?.Image, "The browser should decode the first frame.");
			Assert.AreEqual((size, size), (surface.Image.PixelWidth, surface.Image.PixelHeight));
		}

		private sealed class DecliningDecoder : Uno.UI.Composition.Drawing.IImageEncoderDecoder
		{
			private readonly Uno.UI.Composition.Drawing.IImageEncoderDecoder _inner;

			private DecliningDecoder(Uno.UI.Composition.Drawing.IImageEncoderDecoder inner) => _inner = inner;

			public static IDisposable Register()
			{
				var inner = Uno.UI.Composition.Drawing.ImageEncoderDecoder.Current;
				Uno.UI.Composition.Drawing.ImageEncoderDecoder.Current = new DecliningDecoder(inner);
				return Uno.Disposables.Disposable.Create(() => Uno.UI.Composition.Drawing.ImageEncoderDecoder.Current = inner);
			}

			public bool TryDecode(System.IO.Stream stream, int? targetWidth, int? targetHeight, out Uno.UI.Composition.Drawing.ImageFrames frames)
			{
				frames = null;
				return false;
			}

			public Uno.UI.Composition.Drawing.IImage CreateImage(int pixelWidth, int pixelHeight, ReadOnlySpan<byte> bgraPremul)
				=> _inner.CreateImage(pixelWidth, pixelHeight, bgraPremul);

			public Uno.UI.Composition.Drawing.ImageFrames CreateFrames(Uno.UI.Composition.Drawing.IImage image) => _inner.CreateFrames(image);

			public void Encode(System.IO.Stream destination, byte[] pixels, int width, int height, Windows.Graphics.Imaging.BitmapPixelFormat pixelFormat, Windows.Graphics.Imaging.BitmapAlphaMode alphaMode, Uno.UI.Composition.Drawing.BitmapEncoderFormat format, int quality)
				=> _inner.Encode(destination, pixels, width, height, pixelFormat, alphaMode, format, quality);
		}

		private static async Task AssertFramesAdvance(BitmapImage bitmap, string what)
		{
			var image = new Image { Width = 100, Height = 100, Source = bitmap };
			string failure = null;
			var opened = false;
			image.ImageOpened += (_, _) => opened = true;
			image.ImageFailed += (_, e) => failure = e.ErrorMessage;

			await UITestHelper.Load(image);
			await WindowHelper.WaitFor(() => opened || failure is not null, timeoutMS: 10000, message: $"{what} should open");
			Assert.IsNull(failure, $"{what} failed to open: {failure}");

			Microsoft.UI.Composition.CompositionImageSurface surface = null;
			bitmap.Subscribe(data => surface = data.CompositionSurface as Microsoft.UI.Composition.CompositionImageSurface).Dispose();
			Assert.IsNotNull(surface);

			// An animated surface moves to its next frame on a timer; a decode that kept only the first frame never does.
			var firstFrame = surface.Image;
			await WindowHelper.WaitFor(() => !ReferenceEquals(surface.Image, firstFrame), timeoutMS: 5000, message: $"{what} should move past its first frame");
		}

		private static async Task<BitmapImage> FromStreamAsync(string uri)
		{
			var bitmap = new BitmapImage();
			using var stream = await (await StorageFile.GetFileFromApplicationUriAsync(new Uri(uri))).OpenReadAsync();
			await bitmap.SetSourceAsync(stream);
			return bitmap;
		}

		private static async Task<byte[]> ReadAssetAsync(string uri)
			=> (await FileIO.ReadBufferAsync(await StorageFile.GetFileFromApplicationUriAsync(new Uri(uri)))).ToArray();
#endif
	}
}
