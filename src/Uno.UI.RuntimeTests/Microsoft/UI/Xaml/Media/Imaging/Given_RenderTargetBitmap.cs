using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Private.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Windows.Graphics.Display;
using Microsoft.UI;
using Windows.UI;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Data;
using SamplesApp.UITests;
using Uno.UI.RuntimeTests.Helpers;
using ItemsRepeater = Microsoft.UI.Xaml.Controls.ItemsRepeater;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Imaging
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_RenderTargetBitmap
	{
		private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush Background = new(Windows.UI.Color.FromArgb(255, 0, 0, 255));
		private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush BorderBrush = new(Windows.UI.Color.FromArgb(125, 125, 0, 0));
		private static readonly System.Numerics.Vector2 BorderSize = new(10, 10);

		[TestMethod]
		public async Task When_Render_Border_GetPixelsAsync()
		{
			var dpi = TestServices.WindowHelper.XamlRoot.RasterizationScale;
			if (dpi is not 1.0)
			{
				Assert.Inconclusive("This test is not compatible with non-default display scaling.");
				return;
			}

			var border = new Border()
			{
				Name = "TestBorder",
				Width = 10,
				Height = 10,
				BorderThickness = new Thickness(1),
				Background = Background,
				BorderBrush = BorderBrush,
			};

			var resourceName = GetType()
				.Assembly
				.GetManifestResourceNames()
				.FirstOrDefault(name => name.EndsWith("Border_Snapshot.bgra8"));

			Assert.IsNotNull(resourceName, "Do not find resource named Border_Snapshot.bgra8");

			var rawBorderSnapshot = GetType()
				.Assembly
				.GetManifestResourceStream(resourceName)
				.ReadAllBytes();

			await UITestHelper.Load(border);

			Assert.AreEqual(BorderSize, border.ActualSize, "Invalid Layouted.");

			var renderer = new RenderTargetBitmap();
			await renderer.RenderAsync(border);

			var pixels = (await renderer.GetPixelsAsync()).ToArray();

			//Using of the loop instead of IsSameData method to get more information in case of failure.
			Assert.HasCount(rawBorderSnapshot.Length, pixels, $"Invalid length. Expected {rawBorderSnapshot.Length} found {pixels.Length}.");

			for (var i = 0; i < pixels.Length; i += 4)
			{
				Assert.AreEqual(rawBorderSnapshot[i + 3], pixels[i + 3], $"The A channel of pixel {i / 4} is not same. Expected {rawBorderSnapshot[i + 3]:x2} found {pixels[i + 3]:x2}.");
				Assert.AreEqual(rawBorderSnapshot[i + 2], pixels[i + 2], $"The R channel of pixel {i / 4} is not same. Expected {rawBorderSnapshot[i + 2]:x2} found {pixels[i + 2]:x2}.");
				Assert.AreEqual(rawBorderSnapshot[i + 1], pixels[i + 1], $"The G channel of pixel {i / 4} is not same. Expected {rawBorderSnapshot[i + 1]:x2} found {pixels[i + 1]:x2}.");
				Assert.AreEqual(rawBorderSnapshot[i], pixels[i], $"The B channel of pixel {i / 4} is not same. Expected {rawBorderSnapshot[i]:x2} found {pixels[i]:x2}.");
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Render_Then_CanRenderOnCanvas()
		{
			var border = new Border()
			{
				Name = "TestBorder",
				Width = 10,
				Height = 10,
				BorderThickness = new Thickness(1),
				Background = Background,
				BorderBrush = BorderBrush
			};

			await UITestHelper.Load(border);

			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(border);

			var onCanvasReady = new TaskCompletionSource<object>();
			var onCanvasTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(Debugger.IsAttached ? 300 : 1));
			var onCanvas = new Image
			{
				Width = 10,
				Height = 10
			};
			onCanvasTimeout.Token.Register(() => onCanvasReady.TrySetException(new TimeoutException("Image didn't render")));
			onCanvas.ImageOpened += (snd, e) => onCanvasReady.TrySetResult(default);
			onCanvas.ImageFailed += (snd, e) => onCanvasReady.TrySetException(new InvalidOperationException(e.ErrorMessage));
			onCanvas.Source = sut;

			TestServices.WindowHelper.WindowContent = onCanvas;

			await onCanvasReady.Task;
			await TestServices.WindowHelper.WaitForLoaded(onCanvas);
			await TestServices.WindowHelper.WaitForIdle();

			// We are also using RenderTargetBitmap to validate the result ... weird but it works :)
			var result = await UITestHelper.ScreenShot(onCanvas);

			ImageAssert.HasColorAt(result, 5, 5, Background.Color);
		}

		[TestMethod]
		public async Task When_RenderNotOpaqueContent_Then_ImageNotOpaque()
		{
			var nonOpaqueColor = Color.FromArgb(0x80, 0xCC, 0x00, 0x00);
			var border = new Border()
			{
				Name = "TestBorder",
				Width = 10,
				Height = 10,
				Background = new SolidColorBrush(nonOpaqueColor),
			};

			await UITestHelper.Load(border);

			// Note: We do not use the UITestHelper.ScreenShot to ensure usage of the RenderTargetBitmap!
			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(border);
			var result = await RawBitmap.From(sut, border);

			ImageAssert.HasColorAt(result, 5, 5, nonOpaqueColor, tolerance: 1);
		}

		[TestMethod]
		public async Task When_Render_Asymmetric_Content_Then_Not_Flipped()
		{
			// Guards against vertically-flipped output when rendering through a GPU
			// backend whose window surface has a bottom-left origin (e.g. OpenGL).
			var grid = new Grid
			{
				Width = 20,
				Height = 40,
				RowDefinitions =
				{
					new RowDefinition(),
					new RowDefinition(),
				},
			};
			var top = new Border { Background = new SolidColorBrush(Colors.Red) };
			var bottom = new Border { Background = new SolidColorBrush(Colors.Blue) };
			Grid.SetRow(bottom, 1);
			grid.Children.Add(top);
			grid.Children.Add(bottom);

			await UITestHelper.Load(grid);

			// Note: We do not use the UITestHelper.ScreenShot to ensure usage of the RenderTargetBitmap!
			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(grid);
			var result = await RawBitmap.From(sut, grid);

			ImageAssert.HasColorAt(result, 10, 10, Colors.Red, tolerance: 1);
			ImageAssert.HasColorAt(result, 10, 30, Colors.Blue, tolerance: 1);
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		[DataRow(100, 0)]
		[DataRow(0, 100)]
		[DataRow(0, 0)]
		public async Task When_Element_Has_Zero_Size_Then_Renders_Empty(int width, int height)
		{
			var border = new Border { Width = width, Height = height, Background = Background };
			await UITestHelper.Load(border, x => x.IsLoaded);

			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(border);
			ForceFinalizers();

			Assert.AreEqual(width, sut.PixelWidth);
			Assert.AreEqual(height, sut.PixelHeight);
			Assert.AreEqual(0u, (await sut.GetPixelsAsync()).Length);
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		[DataRow(0.4, 0.4)]
		[DataRow(100, 0.4)]
		[DataRow(0.4, 100)]
		public async Task When_Element_Is_Smaller_Than_A_Pixel_Then_Pixels_Match_Size(double width, double height)
		{
			var border = new Border { Width = width, Height = height, UseLayoutRounding = false, Background = Background };
			await UITestHelper.Load(border, x => x.IsLoaded);

			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(border);
			ForceFinalizers();

			var pixels = await sut.GetPixelsAsync();
			Assert.AreEqual((uint)(sut.PixelWidth * sut.PixelHeight * 4), pixels.Length);
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		[DataRow(0, 0, 40, 20)]
		[DataRow(80, 0, 80, 40)]
		[DataRow(0, 10, 20, 10)]
		[DataRow(80, 10, 80, 10)]
		[DataRow(-5, 10, 20, 10)]
		[DataRow(80, -5, 80, 40)]
		[DataRow(-5, -5, 40, 20)]
		public async Task When_Scaled_Size_Is_Not_Positive_Then_Uses_Element_Scale(int scaledWidth, int scaledHeight, int expectedWidth, int expectedHeight)
		{
			var border = new Border { Width = 40, Height = 20, Background = Background };
			await UITestHelper.Load(border);

			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(border, scaledWidth, scaledHeight);
			ForceFinalizers();

			Assert.AreEqual(expectedWidth, sut.PixelWidth);
			Assert.AreEqual(expectedHeight, sut.PixelHeight);
			var pixels = (await sut.GetPixelsAsync()).ToArray();
			Assert.HasCount(expectedWidth * expectedHeight * 4, pixels);
			AssertPixelIsBackground(pixels, expectedWidth, expectedWidth / 2, expectedHeight / 2);
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		public async Task When_Zero_Size_Render_Between_Renders()
		{
			var sized = new Border { Width = 40, Height = 20, Background = Background };
			var empty = new Border { Width = 40, Height = 0 };
			await UITestHelper.Load(new StackPanel { Children = { sized, empty } });

			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(sized);
			Assert.HasCount(40 * 20 * 4, (await sut.GetPixelsAsync()).ToArray());

			await sut.RenderAsync(empty);
			ForceFinalizers();
			Assert.AreEqual(40, sut.PixelWidth);
			Assert.AreEqual(0, sut.PixelHeight);
			Assert.AreEqual(0u, (await sut.GetPixelsAsync()).Length);

			await sut.RenderAsync(sized);
			Assert.AreEqual(40, sut.PixelWidth);
			Assert.AreEqual(20, sut.PixelHeight);
			var pixels = (await sut.GetPixelsAsync()).ToArray();
			Assert.HasCount(40 * 20 * 4, pixels);
			AssertPixelIsBackground(pixels, 40, 20, 10);
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		[DataRow(40, 0, 0, 0, 40, 0)]
		[DataRow(40, 0, 80, 0, 80, 0)]
		[DataRow(40, 0, 0, 10, 40, 0)]
		[DataRow(40, 0, 80, 10, 80, 0)]
		[DataRow(0, 20, 0, 0, 0, 20)]
		[DataRow(0, 20, 10, 0, 0, 20)]
		[DataRow(0, 20, 0, 40, 0, 40)]
		[DataRow(0, 20, 10, 40, 0, 40)]
		[DataRow(0, 0, 10, 10, 0, 0)]
		public async Task When_Element_Has_Zero_Axis_Then_Scaled_Size_Keeps_It_Zero(int width, int height, int scaledWidth, int scaledHeight, int expectedWidth, int expectedHeight)
		{
			var border = new Border { Width = width, Height = height, Background = Background };
			await UITestHelper.Load(border, x => x.IsLoaded);

			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(border, scaledWidth, scaledHeight);
			ForceFinalizers();

			Assert.AreEqual(expectedWidth, sut.PixelWidth);
			Assert.AreEqual(expectedHeight, sut.PixelHeight);
			Assert.AreEqual(0u, (await sut.GetPixelsAsync()).Length);
		}

		// WinUI caps the bitmap at 4096 pixels per side instead, so these renders succeed there.
		[TestMethod]
		[RequiresScaling(1f)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		[DataRow(30000, 30000)]
		[DataRow(65536, 16385)]
		[DataRow(int.MaxValue, int.MaxValue)]
		public async Task When_Byte_Count_Overflows_Then_Render_Fails_Cleanly(int scaledWidth, int scaledHeight)
		{
			var border = new Border { Width = 40, Height = 20, Background = Background };
			await UITestHelper.Load(border);

			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(border, scaledWidth, scaledHeight);
			ForceFinalizers();
			Assert.AreEqual(0, sut.PixelWidth);
			Assert.AreEqual(0, sut.PixelHeight);
			Assert.AreEqual(0u, (await sut.GetPixelsAsync()).Length);

			await sut.RenderAsync(border);
			Assert.AreEqual(40, sut.PixelWidth);
			Assert.AreEqual(20, sut.PixelHeight);
			Assert.HasCount(40 * 20 * 4, (await sut.GetPixelsAsync()).ToArray());
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		public async Task When_Byte_Count_Overflows_Then_Nothing_Is_Allocated()
		{
			var border = new Border { Width = 40, Height = 20, Background = Background };
			await UITestHelper.Load(border);

			// 40000 x 40000 x 4 wraps to a positive int of about 2 GB.
			var sut = new RenderTargetBitmap();
			var before = GetPrivateBytes();
			await sut.RenderAsync(border, 40000, 40000);
			var allocated = GetPrivateBytes() - before;

			Assert.IsLessThan(1L << 30, allocated);
			GC.KeepAlive(sut);
		}

		private static long GetPrivateBytes()
		{
			using var process = Process.GetCurrentProcess();
			return process.PrivateMemorySize64;
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		public async Task When_Render_Fails_Then_Previous_Pixels_Are_Kept()
		{
			var border = new Border { Width = 40, Height = 20, Background = Background };
			await UITestHelper.Load(border);

			var sut = new RenderTargetBitmap();
			await sut.RenderAsync(border);
			var expected = (await sut.GetPixelsAsync()).ToArray();

			// Has a size but no window, so its render fails.
			var detached = new Border { Width = 400, Height = 200, Background = Background };
			detached.Measure(new(400, 200));
			detached.Arrange(new(0, 0, 400, 200));
			await sut.RenderAsync(detached);

			Assert.AreEqual(40, sut.PixelWidth);
			Assert.AreEqual(20, sut.PixelHeight);
			CollectionAssert.AreEqual(expected, (await sut.GetPixelsAsync()).ToArray());
		}

#if HAS_UNO
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		[DataRow(65536, 16385)]
		[DataRow(23171, 23171)]
		[DataRow(30000, 30000)]
		[DataRow(40000, 40000)]
		[DataRow(int.MaxValue, int.MaxValue)]
		public void When_Byte_Count_Does_Not_Fit_Then_Throws(int width, int height)
			=> Assert.ThrowsExactly<OverflowException>(() => RenderTargetBitmap.GetByteCount(width, height));

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		public void When_Byte_Count_Fits()
		{
			Assert.AreEqual(0, RenderTargetBitmap.GetByteCount(int.MaxValue, 0));
			Assert.AreEqual(40 * 20 * 4, RenderTargetBitmap.GetByteCount(40, 20));
			Assert.AreEqual(2_147_395_600, RenderTargetBitmap.GetByteCount(23170, 23170));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26150")]
		[DataRow(0)]
		[DataRow(-4)]
		public void When_Buffer_Length_Is_Invalid_Then_Finalizer_Does_Not_Throw(int length)
		{
			Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new RenderTargetBitmap.UnmanagedArrayOfBytes(length));
			ForceFinalizers();
		}
#endif

		// A buffer whose release throws ends the process on the finalizer thread: collect now so that
		// happens during the test that caused it.
		private static void ForceFinalizers()
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
		}

		private static void AssertPixelIsBackground(byte[] bgra, int width, int x, int y)
		{
			var i = (y * width + x) * 4;
			var expected = Background.Color;
			Assert.AreEqual(expected.B, bgra[i], $"B at ({x}, {y})");
			Assert.AreEqual(expected.G, bgra[i + 1], $"G at ({x}, {y})");
			Assert.AreEqual(expected.R, bgra[i + 2], $"R at ({x}, {y})");
			Assert.AreEqual(expected.A, bgra[i + 3], $"A at ({x}, {y})");
		}

#if HAS_UNO
		[TestMethod]
#if !__SKIA__
		[Ignore("The behaviour is only correct on skia due to the changes in https://github.com/unoplatform/uno/pull/15875")]
#endif
		public async Task When_ScrollViewer_Scrolled()
		{
			ItemsRepeater ir;
			var sv = new ScrollViewer
			{
				Width = 100,
				Height = 500,
				Content = ir = new ItemsRepeater
				{
					ItemTemplate = new DataTemplate(null, (_, _) => new Border
					{
						Height = 100,
						Child = new TextBlock().Apply(tb => tb.SetBinding(TextBlock.TextProperty, new Binding()))
					}),
					ItemsSource = "0123456789"
				}
			};

			await UITestHelper.Load(sv);

			var irBitmap1 = await UITestHelper.ScreenShot(ir);
			var svBitmap1 = await UITestHelper.ScreenShot(sv);

			sv.ScrollToVerticalOffset(100);
			await TestServices.WindowHelper.WaitForIdle();

			var irBitmap2 = await UITestHelper.ScreenShot(ir);
			var svBitmap2 = await UITestHelper.ScreenShot(sv);

			var bytesPerPixel = irBitmap1.GetPixels().Length / (irBitmap1.Width * irBitmap1.Height);
			var bytesToCompare = bytesPerPixel * (int)sv.ViewportHeight * irBitmap1.Width;
			CollectionAssert.AreEqual(irBitmap1.GetPixels()[..bytesToCompare], irBitmap2.GetPixels()[..bytesToCompare]);
			CollectionAssert.AreNotEqual(svBitmap1.GetPixels()[..bytesToCompare], svBitmap2.GetPixels()[..bytesToCompare]);
		}
#endif

#if HAS_UNO
		[TestMethod]
#if !__SKIA__
		[Ignore("The behaviour is only correct on skia due to the changes in https://github.com/unoplatform/uno/pull/15875")]
#endif
		public async Task When_Large_Image()
		{
			var outerBorder = new Border
			{
				Width = 100,
				Height = 100,
				Child = new Border
				{
					Width = 1000,
					Height = 1000,
					Background = new SolidColorBrush(Colors.Red),
					BorderBrush = new SolidColorBrush(Colors.Green),
					BorderThickness = new Thickness(10)
				}
			};

			await UITestHelper.Load(outerBorder);

			var irBitmap1 = await UITestHelper.ScreenShot(outerBorder.Child as FrameworkElement);

			ImageAssert.HasColorAt(irBitmap1, irBitmap1.Width - 5, irBitmap1.Height - 5, Colors.Green);
		}
#endif
	}
}
