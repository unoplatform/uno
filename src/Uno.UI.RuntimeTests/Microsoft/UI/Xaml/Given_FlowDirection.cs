using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Private.Infrastructure;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Uno.UI.DevTools.Input;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

[TestClass]
#if !SUPPORTS_RTL && !WINAPPSDK
[Ignore("RTL is not supported")]
#endif
public class Given_FlowDirection
{
	private static Rectangle CreateRectangle(Stretch stretch, Color fillColor)
	{
		return new Rectangle()
		{
			Stretch = stretch,
			UseLayoutRounding = false,
			Fill = new SolidColorBrush(fillColor),
		};
	}

	private static Grid CreateGrid(Color background)
	{
		return new Grid()
		{
			UseLayoutRounding = false,
			Background = new SolidColorBrush(background),
		};
	}

	private static Grid CreateRTLGrid200x200WithTwoRowsAndTwoColumns()
	{
		return new Grid()
		{
			RowDefinitions =
			{
				new RowDefinition() { Height = new GridLength(1, GridUnitType.Star) },
				new RowDefinition() { Height = new GridLength(1, GridUnitType.Star) },
			},
			ColumnDefinitions =
			{
				new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) },
				new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) },
			},
			Width = 200,
			Height = 200,
			FlowDirection = FlowDirection.RightToLeft,
			UseLayoutRounding = false,
		};
	}

	private static void AssertRects(Rect rect1, Rect rect2)
	{
		Assert.AreEqual(rect1.X, rect2.X, delta: 1);
		Assert.AreEqual(rect1.Y, rect2.Y, delta: 1);
		// Width and Height can have difference of 1 or 2, depending on whether the window width/height is even or odd.
		// This is the same as what happens on WinUI
		Assert.AreEqual(rect1.Width, rect2.Width, delta: 2);
		Assert.AreEqual(rect1.Height, rect2.Height, delta: 2);
	}

	private static Rect GetWindowBounds() => LayoutInformation.GetLayoutSlot((FrameworkElement)TestServices.WindowHelper.XamlRoot.Content);

	private static Rect Get100x100RectAt(double x, double y) => new Rect(new Point(x, y), new Size(100, 100));
	private static Rect Get50x50RectAt(double x, double y) => new Rect(new Point(x, y), new Size(50, 50));

	[TestMethod]
	[PlatformSensitive]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_RTL()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
		}

		var rootGrid = CreateGrid(Colors.WhiteSmoke);

		var grid = CreateRTLGrid200x200WithTwoRowsAndTwoColumns();

		rootGrid.Children.Add(grid);

		var red = CreateRectangle(Stretch.Fill, Colors.Red);
		Grid.SetRow(red, 0);
		Grid.SetColumn(red, 0);

		var green = CreateRectangle(Stretch.Fill, Colors.Green);
		Grid.SetRow(green, 0);
		Grid.SetColumn(green, 1);

		var blue = CreateRectangle(Stretch.Fill, Colors.Blue);
		Grid.SetRow(blue, 1);
		Grid.SetColumn(blue, 0);

		var yellow = CreateRectangle(Stretch.Fill, Colors.Yellow);
		Grid.SetRow(yellow, 1);
		Grid.SetColumn(yellow, 1);

		Assert.AreEqual(FlowDirection.LeftToRight, red.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, green.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, blue.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, yellow.FlowDirection);

		grid.Children.Add(red);
		grid.Children.Add(green);
		grid.Children.Add(blue);
		grid.Children.Add(yellow);

		Assert.AreEqual(FlowDirection.RightToLeft, red.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, green.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, blue.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, yellow.FlowDirection);

		TestServices.WindowHelper.WindowContent = rootGrid;
		await TestServices.WindowHelper.WaitForLoaded(rootGrid);

#if !__SKIA__ // RenderTargetBitmap doesn't handle MatrixTransformation properly, which is used in the case of RTL.
		var rendererGrid = new RenderTargetBitmap();
		await rendererGrid.RenderAsync(grid);
		var bitmapGrid = await RawBitmap.From(rendererGrid, grid);
		//await TestServices.WindowHelper.WaitForever();
		Assert.AreEqual(200, bitmapGrid.Width);
		Assert.AreEqual(200, bitmapGrid.Height);

		AssertRects(Get100x100RectAt(0, 0), ImageAssert.GetColorBounds(bitmapGrid, Colors.Green, tolerance: 10));
		AssertRects(Get100x100RectAt(100, 0), ImageAssert.GetColorBounds(bitmapGrid, Colors.Red, tolerance: 10));
		AssertRects(Get100x100RectAt(0, 100), ImageAssert.GetColorBounds(bitmapGrid, Colors.Yellow, tolerance: 10));
		AssertRects(Get100x100RectAt(100, 100), ImageAssert.GetColorBounds(bitmapGrid, Colors.Blue, tolerance: 10));
#endif

		var rendererRoot = new RenderTargetBitmap();
		await rendererRoot.RenderAsync(rootGrid);
		var bitmapRoot = await RawBitmap.From(rendererRoot, rootGrid);
		Assert.AreEqual(GetWindowBounds().Width, bitmapRoot.Width);
		Assert.AreEqual(GetWindowBounds().Height, bitmapRoot.Height);

		var dX = (bitmapRoot.Width - 200) / 2;
		var dY = (bitmapRoot.Height - 200) / 2;

		AssertRects(Get100x100RectAt(dX, dY), ImageAssert.GetColorBounds(bitmapRoot, Colors.Green, tolerance: 10));
		AssertRects(Get100x100RectAt(dX + 100, dY), ImageAssert.GetColorBounds(bitmapRoot, Colors.Red, tolerance: 10));
		AssertRects(Get100x100RectAt(dX, dY + 100), ImageAssert.GetColorBounds(bitmapRoot, Colors.Yellow, tolerance: 10));
		AssertRects(Get100x100RectAt(dX + 100, dY + 100), ImageAssert.GetColorBounds(bitmapRoot, Colors.Blue, tolerance: 10));

		var redTransformToGreen = (MatrixTransform)red.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,-100,0", redTransformToGreen.Matrix.ToString());
		var redTransformToYellow = (MatrixTransform)red.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,-100,-100", redTransformToYellow.Matrix.ToString());
		var redTransformToBlue = (MatrixTransform)red.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,0,-100", redTransformToBlue.Matrix.ToString());

		var greenTransformToRed = (MatrixTransform)green.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,100,0", greenTransformToRed.Matrix.ToString());
		var greenTransformToYellow = (MatrixTransform)green.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,0,-100", greenTransformToYellow.Matrix.ToString());
		var greenTransformToBlue = (MatrixTransform)green.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,100,-100", greenTransformToBlue.Matrix.ToString());

		var blueTransformToRed = (MatrixTransform)blue.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,0,100", blueTransformToRed.Matrix.ToString());
		var blueTransformToYellow = (MatrixTransform)blue.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,-100,0", blueTransformToYellow.Matrix.ToString());
		var blueTransformToGreen = (MatrixTransform)blue.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,-100,100", blueTransformToGreen.Matrix.ToString());

		var yellowTransformToGreen = (MatrixTransform)yellow.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,0,100", yellowTransformToGreen.Matrix.ToString());
		var yellowTransformToRed = (MatrixTransform)yellow.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,100,100", yellowTransformToRed.Matrix.ToString());
		var yellowTransformToBlue = (MatrixTransform)yellow.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,100,0", yellowTransformToBlue.Matrix.ToString());

		var redTransformToGrid = (MatrixTransform)red.TransformToVisual(grid);
		Assert.IsTrue(redTransformToGrid.Matrix.IsIdentity);
		var greenTransformToGrid = (MatrixTransform)green.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,100,0", greenTransformToGrid.Matrix.ToString());
		var yellowTransformToGrid = (MatrixTransform)yellow.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,100,100", yellowTransformToGrid.Matrix.ToString());
		var blueTransformToGrid = (MatrixTransform)blue.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,0,100", blueTransformToGrid.Matrix.ToString());

		var m31 = GetWindowBounds().Width - (GetWindowBounds().Width - 200) / 2;
		var m32 = (GetWindowBounds().Height - 200) / 2;
		var gridTransformToRoot = (MatrixTransform)grid.TransformToVisual(null);
		Assert.AreEqual($"-1,0,0,1,{m31},{m32}", gridTransformToRoot.Matrix.ToString());

		var redTransformToRoot = (MatrixTransform)red.TransformToVisual(null);
		Assert.AreEqual($"-1,0,0,1,{m31},{m32}", redTransformToRoot.Matrix.ToString());
	}

#if HAS_UNO
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_RTL_HitTesting()
	{
		// copied from When_RTL
		var rootGrid = CreateGrid(Colors.WhiteSmoke);

		var grid = CreateRTLGrid200x200WithTwoRowsAndTwoColumns();

		rootGrid.Children.Add(grid);

		var red = CreateRectangle(Stretch.Fill, Colors.Red);
		Grid.SetRow(red, 0);
		Grid.SetColumn(red, 0);

		var green = CreateRectangle(Stretch.Fill, Colors.Green);
		Grid.SetRow(green, 0);
		Grid.SetColumn(green, 1);

		var blue = CreateRectangle(Stretch.Fill, Colors.Blue);
		Grid.SetRow(blue, 1);
		Grid.SetColumn(blue, 0);

		var yellow = CreateRectangle(Stretch.Fill, Colors.Yellow);
		Grid.SetRow(yellow, 1);
		Grid.SetColumn(yellow, 1);

		grid.Children.Add(red);
		grid.Children.Add(green);
		grid.Children.Add(blue);
		grid.Children.Add(yellow);

		TestServices.WindowHelper.WindowContent = rootGrid;
		await TestServices.WindowHelper.WaitForLoaded(rootGrid);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		// points are relative to rootGrid
		var pointToTarget = new Dictionary<Point, string>
		{
			{ new Point(50, 50), "green" },
			{ new Point(150, 50), "red" },
			{ new Point(50, 150), "yellow" },
			{ new Point(150, 150), "blue" },
		};

		var greenPresses = 0;
		var redPresses = 0;
		var yellowPresses = 0;
		var bluePresses = 0;

		green.PointerPressed += (_, _) => greenPresses++;
		red.PointerPressed += (_, _) => redPresses++;
		yellow.PointerPressed += (_, _) => yellowPresses++;
		blue.PointerPressed += (_, _) => bluePresses++;

		var expectedGreenPresses = 0;
		var expectedRedPresses = 0;
		var expectedYellowPresses = 0;
		var expectedBluePresses = 0;

		await Task.Delay(100); // wait for the renderer
		foreach (var (point, target) in pointToTarget)
		{
			mouse.MoveTo(rootGrid.TransformToVisual(null).TransformPoint(point), 1);
			mouse.Press();
			mouse.Release();

			switch (target)
			{
				case "green":
					expectedGreenPresses++;
					break;
				case "red":
					expectedRedPresses++;
					break;
				case "yellow":
					expectedYellowPresses++;
					break;
				case "blue":
					expectedBluePresses++;
					break;
			}

			Assert.AreEqual(expectedGreenPresses, greenPresses);
			Assert.AreEqual(expectedRedPresses, redPresses);
			Assert.AreEqual(expectedYellowPresses, yellowPresses);
			Assert.AreEqual(expectedBluePresses, bluePresses);
		}
	}
#endif

	[TestMethod]
	[PlatformSensitive]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_RTL_RenderTransform_Translation()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
		}

		var rootGrid = CreateGrid(Colors.WhiteSmoke);

		var grid = CreateRTLGrid200x200WithTwoRowsAndTwoColumns();
		grid.RenderTransform = new TranslateTransform()
		{
			X = 30,
			Y = 30,
		};

		rootGrid.Children.Add(grid);

		var red = CreateRectangle(Stretch.Fill, Colors.Red);
		Grid.SetRow(red, 0);
		Grid.SetColumn(red, 0);

		var green = CreateRectangle(Stretch.Fill, Colors.Green);
		Grid.SetRow(green, 0);
		Grid.SetColumn(green, 1);

		var blue = CreateRectangle(Stretch.Fill, Colors.Blue);
		Grid.SetRow(blue, 1);
		Grid.SetColumn(blue, 0);

		var yellow = CreateRectangle(Stretch.Fill, Colors.Yellow);
		Grid.SetRow(yellow, 1);
		Grid.SetColumn(yellow, 1);

		Assert.AreEqual(FlowDirection.LeftToRight, red.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, green.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, blue.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, yellow.FlowDirection);

		grid.Children.Add(red);
		grid.Children.Add(green);
		grid.Children.Add(blue);
		grid.Children.Add(yellow);

		Assert.AreEqual(FlowDirection.RightToLeft, red.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, green.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, blue.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, yellow.FlowDirection);

		TestServices.WindowHelper.WindowContent = rootGrid;
		await TestServices.WindowHelper.WaitForLoaded(rootGrid);

#if !__SKIA__ // RenderTargetBitmap doesn't handle MatrixTransformation properly, which is used in the case of RTL.
		var rendererGrid = new RenderTargetBitmap();
		await rendererGrid.RenderAsync(grid);
		var bitmapGrid = await RawBitmap.From(rendererGrid, grid);
		//await TestServices.WindowHelper.WaitForever();
		Assert.AreEqual(200, bitmapGrid.Width);
		Assert.AreEqual(200, bitmapGrid.Height);

		AssertRects(Get100x100RectAt(0, 0), ImageAssert.GetColorBounds(bitmapGrid, Colors.Green, tolerance: 10));
		AssertRects(Get100x100RectAt(100, 0), ImageAssert.GetColorBounds(bitmapGrid, Colors.Red, tolerance: 10));
		AssertRects(Get100x100RectAt(0, 100), ImageAssert.GetColorBounds(bitmapGrid, Colors.Yellow, tolerance: 10));
		AssertRects(Get100x100RectAt(100, 100), ImageAssert.GetColorBounds(bitmapGrid, Colors.Blue, tolerance: 10));
#endif

		var rendererRoot = new RenderTargetBitmap();
		await rendererRoot.RenderAsync(rootGrid);
		var bitmapRoot = await RawBitmap.From(rendererRoot, rootGrid);
		Assert.AreEqual(GetWindowBounds().Width, bitmapRoot.Width);
		Assert.AreEqual(GetWindowBounds().Height, bitmapRoot.Height);

		// We have a render transform of x=30 and y=30
		// Since the grid is RTL, the transform effect on x-axis will be negative.
		var dX = ((bitmapRoot.Width - 200) / 2) - 30;
		var dY = ((bitmapRoot.Height - 200) / 2) + 30;

		AssertRects(Get100x100RectAt(dX, dY), ImageAssert.GetColorBounds(bitmapRoot, Colors.Green, tolerance: 10));
		AssertRects(Get100x100RectAt(dX + 100, dY), ImageAssert.GetColorBounds(bitmapRoot, Colors.Red, tolerance: 10));
		AssertRects(Get100x100RectAt(dX, dY + 100), ImageAssert.GetColorBounds(bitmapRoot, Colors.Yellow, tolerance: 10));
		AssertRects(Get100x100RectAt(dX + 100, dY + 100), ImageAssert.GetColorBounds(bitmapRoot, Colors.Blue, tolerance: 10));

		var redTransformToGreen = (MatrixTransform)red.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,-100,0", redTransformToGreen.Matrix.ToString());
		var redTransformToYellow = (MatrixTransform)red.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,-100,-100", redTransformToYellow.Matrix.ToString());
		var redTransformToBlue = (MatrixTransform)red.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,0,-100", redTransformToBlue.Matrix.ToString());

		var greenTransformToRed = (MatrixTransform)green.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,100,0", greenTransformToRed.Matrix.ToString());
		var greenTransformToYellow = (MatrixTransform)green.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,0,-100", greenTransformToYellow.Matrix.ToString());
		var greenTransformToBlue = (MatrixTransform)green.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,100,-100", greenTransformToBlue.Matrix.ToString());

		var blueTransformToRed = (MatrixTransform)blue.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,0,100", blueTransformToRed.Matrix.ToString());
		var blueTransformToYellow = (MatrixTransform)blue.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,-100,0", blueTransformToYellow.Matrix.ToString());
		var blueTransformToGreen = (MatrixTransform)blue.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,-100,100", blueTransformToGreen.Matrix.ToString());

		var yellowTransformToGreen = (MatrixTransform)yellow.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,0,100", yellowTransformToGreen.Matrix.ToString());
		var yellowTransformToRed = (MatrixTransform)yellow.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,100,100", yellowTransformToRed.Matrix.ToString());
		var yellowTransformToBlue = (MatrixTransform)yellow.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,100,0", yellowTransformToBlue.Matrix.ToString());

		var redTransformToGrid = (MatrixTransform)red.TransformToVisual(grid);
		Assert.IsTrue(redTransformToGrid.Matrix.IsIdentity);
		var greenTransformToGrid = (MatrixTransform)green.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,100,0", greenTransformToGrid.Matrix.ToString());
		var yellowTransformToGrid = (MatrixTransform)yellow.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,100,100", yellowTransformToGrid.Matrix.ToString());
		var blueTransformToGrid = (MatrixTransform)blue.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,0,100", blueTransformToGrid.Matrix.ToString());

		var m31 = GetWindowBounds().Width - (GetWindowBounds().Width - 200) / 2 - 30;
		var m32 = (GetWindowBounds().Height - 200) / 2 + 30;
		var gridTransformToRoot = (MatrixTransform)grid.TransformToVisual(null);
		Assert.AreEqual($"-1,0,0,1,{m31},{m32}", gridTransformToRoot.Matrix.ToString());

		var redTransformToRoot = (MatrixTransform)red.TransformToVisual(null);
		Assert.AreEqual($"-1,0,0,1,{m31},{m32}", redTransformToRoot.Matrix.ToString());
	}

	[TestMethod]
	[PlatformSensitive]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_RTL_RenderTransform_Scaling()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
		}

		var rootGrid = CreateGrid(Colors.WhiteSmoke);

		var grid = CreateRTLGrid200x200WithTwoRowsAndTwoColumns();
		grid.RenderTransform = new ScaleTransform()
		{
			ScaleX = 0.5,
			ScaleY = 0.5,
		};

		rootGrid.Children.Add(grid);

		var red = CreateRectangle(Stretch.Fill, Colors.Red);
		Grid.SetRow(red, 0);
		Grid.SetColumn(red, 0);

		var green = CreateRectangle(Stretch.Fill, Colors.Green);
		Grid.SetRow(green, 0);
		Grid.SetColumn(green, 1);

		var blue = CreateRectangle(Stretch.Fill, Colors.Blue);
		Grid.SetRow(blue, 1);
		Grid.SetColumn(blue, 0);

		var yellow = CreateRectangle(Stretch.Fill, Colors.Yellow);
		Grid.SetRow(yellow, 1);
		Grid.SetColumn(yellow, 1);

		Assert.AreEqual(FlowDirection.LeftToRight, red.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, green.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, blue.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, yellow.FlowDirection);

		grid.Children.Add(red);
		grid.Children.Add(green);
		grid.Children.Add(blue);
		grid.Children.Add(yellow);

		Assert.AreEqual(FlowDirection.RightToLeft, red.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, green.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, blue.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, yellow.FlowDirection);

		TestServices.WindowHelper.WindowContent = rootGrid;
		await TestServices.WindowHelper.WaitForLoaded(rootGrid);

#if !__SKIA__ // RenderTargetBitmap doesn't handle MatrixTransformation properly, which is used in the case of RTL.
		var rendererGrid = new RenderTargetBitmap();
		await rendererGrid.RenderAsync(grid);
		var bitmapGrid = await RawBitmap.From(rendererGrid, grid);
		//await TestServices.WindowHelper.WaitForever();
		Assert.AreEqual(200, bitmapGrid.Width);
		Assert.AreEqual(200, bitmapGrid.Height);

		AssertRects(Get100x100RectAt(0, 0), ImageAssert.GetColorBounds(bitmapGrid, Colors.Green, tolerance: 10));
		AssertRects(Get100x100RectAt(100, 0), ImageAssert.GetColorBounds(bitmapGrid, Colors.Red, tolerance: 10));
		AssertRects(Get100x100RectAt(0, 100), ImageAssert.GetColorBounds(bitmapGrid, Colors.Yellow, tolerance: 10));
		AssertRects(Get100x100RectAt(100, 100), ImageAssert.GetColorBounds(bitmapGrid, Colors.Blue, tolerance: 10));
#endif

		var rendererRoot = new RenderTargetBitmap();
		await rendererRoot.RenderAsync(rootGrid);
		var bitmapRoot = await RawBitmap.From(rendererRoot, rootGrid);
		Assert.AreEqual(GetWindowBounds().Width, bitmapRoot.Width);
		Assert.AreEqual(GetWindowBounds().Height, bitmapRoot.Height);

		// The "(bitmapRoot.Width - 200) / 2" part is the dX from the right direction (because of RTL)
		// So to get dX from the left, we get the total width, and subtract the space
		// occupied by grid (Grid width * ScaleX), and also subtract the dX from the right.
		var dX = bitmapRoot.Width - 100 - (bitmapRoot.Width - 200) / 2;
		var dY = (bitmapRoot.Height - 200) / 2;

		AssertRects(Get50x50RectAt(dX, dY), ImageAssert.GetColorBounds(bitmapRoot, Colors.Green, tolerance: 10));
		AssertRects(Get50x50RectAt(dX + 50, dY), ImageAssert.GetColorBounds(bitmapRoot, Colors.Red, tolerance: 10));
		AssertRects(Get50x50RectAt(dX, dY + 50), ImageAssert.GetColorBounds(bitmapRoot, Colors.Yellow, tolerance: 10));
		AssertRects(Get50x50RectAt(dX + 50, dY + 50), ImageAssert.GetColorBounds(bitmapRoot, Colors.Blue, tolerance: 10));

		var redTransformToGreen = (MatrixTransform)red.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,-100,0", redTransformToGreen.Matrix.ToString());
		var redTransformToYellow = (MatrixTransform)red.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,-100,-100", redTransformToYellow.Matrix.ToString());
		var redTransformToBlue = (MatrixTransform)red.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,0,-100", redTransformToBlue.Matrix.ToString());

		var greenTransformToRed = (MatrixTransform)green.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,100,0", greenTransformToRed.Matrix.ToString());
		var greenTransformToYellow = (MatrixTransform)green.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,0,-100", greenTransformToYellow.Matrix.ToString());
		var greenTransformToBlue = (MatrixTransform)green.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,100,-100", greenTransformToBlue.Matrix.ToString());

		var blueTransformToRed = (MatrixTransform)blue.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,0,100", blueTransformToRed.Matrix.ToString());
		var blueTransformToYellow = (MatrixTransform)blue.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,-100,0", blueTransformToYellow.Matrix.ToString());
		var blueTransformToGreen = (MatrixTransform)blue.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,-100,100", blueTransformToGreen.Matrix.ToString());

		var yellowTransformToGreen = (MatrixTransform)yellow.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,0,100", yellowTransformToGreen.Matrix.ToString());
		var yellowTransformToRed = (MatrixTransform)yellow.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,100,100", yellowTransformToRed.Matrix.ToString());
		var yellowTransformToBlue = (MatrixTransform)yellow.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,100,0", yellowTransformToBlue.Matrix.ToString());

		var redTransformToGrid = (MatrixTransform)red.TransformToVisual(grid);
		Assert.IsTrue(redTransformToGrid.Matrix.IsIdentity);
		var greenTransformToGrid = (MatrixTransform)green.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,100,0", greenTransformToGrid.Matrix.ToString());
		var yellowTransformToGrid = (MatrixTransform)yellow.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,100,100", yellowTransformToGrid.Matrix.ToString());
		var blueTransformToGrid = (MatrixTransform)blue.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,0,100", blueTransformToGrid.Matrix.ToString());

		var m31 = GetWindowBounds().Width - (GetWindowBounds().Width - 200) / 2;
		var m32 = (GetWindowBounds().Height - 200) / 2;
		var gridTransformToRoot = (MatrixTransform)grid.TransformToVisual(null);
		Assert.AreEqual($"-0.5,0,0,0.5,{m31},{m32}", gridTransformToRoot.Matrix.ToString());

		var redTransformToRoot = (MatrixTransform)red.TransformToVisual(null);
		Assert.AreEqual($"-0.5,0,0,0.5,{m31},{m32}", redTransformToRoot.Matrix.ToString());
	}

	[TestMethod]
	[PlatformSensitive]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_RTL_RenderTransform_Composite()
	{
		if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
		{
			Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
		}

		var rootGrid = CreateGrid(Colors.WhiteSmoke);

		var grid = CreateRTLGrid200x200WithTwoRowsAndTwoColumns();
		grid.RenderTransform = new CompositeTransform()
		{
			ScaleX = 0.5,
			ScaleY = 0.5,
			TranslateX = 30,
			TranslateY = 30,
		};

		rootGrid.Children.Add(grid);

		var red = CreateRectangle(Stretch.Fill, Colors.Red);
		Grid.SetRow(red, 0);
		Grid.SetColumn(red, 0);

		var green = CreateRectangle(Stretch.Fill, Colors.Green);
		Grid.SetRow(green, 0);
		Grid.SetColumn(green, 1);

		var blue = CreateRectangle(Stretch.Fill, Colors.Blue);
		Grid.SetRow(blue, 1);
		Grid.SetColumn(blue, 0);

		var yellow = CreateRectangle(Stretch.Fill, Colors.Yellow);
		Grid.SetRow(yellow, 1);
		Grid.SetColumn(yellow, 1);

		Assert.AreEqual(FlowDirection.LeftToRight, red.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, green.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, blue.FlowDirection);
		Assert.AreEqual(FlowDirection.LeftToRight, yellow.FlowDirection);

		grid.Children.Add(red);
		grid.Children.Add(green);
		grid.Children.Add(blue);
		grid.Children.Add(yellow);

		Assert.AreEqual(FlowDirection.RightToLeft, red.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, green.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, blue.FlowDirection);
		Assert.AreEqual(FlowDirection.RightToLeft, yellow.FlowDirection);

		TestServices.WindowHelper.WindowContent = rootGrid;
		await TestServices.WindowHelper.WaitForLoaded(rootGrid);

#if !__SKIA__ // RenderTargetBitmap doesn't handle MatrixTransformation properly, which is used in the case of RTL.
		var rendererGrid = new RenderTargetBitmap();
		await rendererGrid.RenderAsync(grid);
		var bitmapGrid = await RawBitmap.From(rendererGrid, grid);
		//await TestServices.WindowHelper.WaitForever();
		Assert.AreEqual(200, bitmapGrid.Width);
		Assert.AreEqual(200, bitmapGrid.Height);

		AssertRects(Get100x100RectAt(0, 0), ImageAssert.GetColorBounds(bitmapGrid, Colors.Green, tolerance: 10));
		AssertRects(Get100x100RectAt(100, 0), ImageAssert.GetColorBounds(bitmapGrid, Colors.Red, tolerance: 10));
		AssertRects(Get100x100RectAt(0, 100), ImageAssert.GetColorBounds(bitmapGrid, Colors.Yellow, tolerance: 10));
		AssertRects(Get100x100RectAt(100, 100), ImageAssert.GetColorBounds(bitmapGrid, Colors.Blue, tolerance: 10));
#endif

		var rendererRoot = new RenderTargetBitmap();
		await rendererRoot.RenderAsync(rootGrid);
		var bitmapRoot = await RawBitmap.From(rendererRoot, rootGrid);
		Assert.AreEqual(GetWindowBounds().Width, bitmapRoot.Width);
		Assert.AreEqual(GetWindowBounds().Height, bitmapRoot.Height);

		// The "(bitmapRoot.Width - 200) / 2" part is the dX from the right direction (because of RTL)
		// So to get dX from the left, we get the total width, and subtract the space
		// occupied by grid (Grid width * ScaleX), and also subtract the dX from the right.
		// We then subtract 30 because of the translate part of transform.
		// It's subtraction, not addition, because we are RTL.
		var dX = bitmapRoot.Width - 100 - (bitmapRoot.Width - 200) / 2 - 30;
		var dY = (bitmapRoot.Height - 200) / 2 + 30;

		AssertRects(Get50x50RectAt(dX, dY), ImageAssert.GetColorBounds(bitmapRoot, Colors.Green, tolerance: 10));
		AssertRects(Get50x50RectAt(dX + 50, dY), ImageAssert.GetColorBounds(bitmapRoot, Colors.Red, tolerance: 10));
		AssertRects(Get50x50RectAt(dX, dY + 50), ImageAssert.GetColorBounds(bitmapRoot, Colors.Yellow, tolerance: 10));
		AssertRects(Get50x50RectAt(dX + 50, dY + 50), ImageAssert.GetColorBounds(bitmapRoot, Colors.Blue, tolerance: 10));

		var redTransformToGreen = (MatrixTransform)red.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,-100,0", redTransformToGreen.Matrix.ToString());
		var redTransformToYellow = (MatrixTransform)red.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,-100,-100", redTransformToYellow.Matrix.ToString());
		var redTransformToBlue = (MatrixTransform)red.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,0,-100", redTransformToBlue.Matrix.ToString());

		var greenTransformToRed = (MatrixTransform)green.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,100,0", greenTransformToRed.Matrix.ToString());
		var greenTransformToYellow = (MatrixTransform)green.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,0,-100", greenTransformToYellow.Matrix.ToString());
		var greenTransformToBlue = (MatrixTransform)green.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,100,-100", greenTransformToBlue.Matrix.ToString());

		var blueTransformToRed = (MatrixTransform)blue.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,0,100", blueTransformToRed.Matrix.ToString());
		var blueTransformToYellow = (MatrixTransform)blue.TransformToVisual(yellow);
		Assert.AreEqual("1,0,0,1,-100,0", blueTransformToYellow.Matrix.ToString());
		var blueTransformToGreen = (MatrixTransform)blue.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,-100,100", blueTransformToGreen.Matrix.ToString());

		var yellowTransformToGreen = (MatrixTransform)yellow.TransformToVisual(green);
		Assert.AreEqual("1,0,0,1,0,100", yellowTransformToGreen.Matrix.ToString());
		var yellowTransformToRed = (MatrixTransform)yellow.TransformToVisual(red);
		Assert.AreEqual("1,0,0,1,100,100", yellowTransformToRed.Matrix.ToString());
		var yellowTransformToBlue = (MatrixTransform)yellow.TransformToVisual(blue);
		Assert.AreEqual("1,0,0,1,100,0", yellowTransformToBlue.Matrix.ToString());

		var redTransformToGrid = (MatrixTransform)red.TransformToVisual(grid);
		Assert.IsTrue(redTransformToGrid.Matrix.IsIdentity);
		var greenTransformToGrid = (MatrixTransform)green.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,100,0", greenTransformToGrid.Matrix.ToString());
		var yellowTransformToGrid = (MatrixTransform)yellow.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,100,100", yellowTransformToGrid.Matrix.ToString());
		var blueTransformToGrid = (MatrixTransform)blue.TransformToVisual(grid);
		Assert.AreEqual("1,0,0,1,0,100", blueTransformToGrid.Matrix.ToString());

		var m31 = GetWindowBounds().Width - (GetWindowBounds().Width - 200) / 2 - 30;
		var m32 = (GetWindowBounds().Height - 200) / 2 + 30;
		var gridTransformToRoot = (MatrixTransform)grid.TransformToVisual(null);
		Assert.AreEqual($"-0.5,0,0,0.5,{m31},{m32}", gridTransformToRoot.Matrix.ToString());

		var redTransformToRoot = (MatrixTransform)red.TransformToVisual(null);
		Assert.AreEqual($"-0.5,0,0,0.5,{m31},{m32}", redTransformToRoot.Matrix.ToString());
	}

	[TestMethod]
	[PlatformSensitive]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_RTL_Element_Overflows_LTR_Slot()
	{
		// A right-to-left element at the boundary of a left-to-right layout is the element being mirrored, so its layout clip (the slot on
		// the left of its parent) must be mirrored along with its content: the visible part is what the element lays out on its left, which
		// is its last column.
		using var _ = UITestHelper.ResetWindowContent();
		var content = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() },
		};
		var first = new Border { Background = new SolidColorBrush(Colors.Red) };
		var second = new Border { Background = new SolidColorBrush(Colors.Lime) };
		Grid.SetColumn(second, 1);
		content.Children.Add(first);
		content.Children.Add(second);

		var rtlElement = new Border { Width = 200, Height = 40, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left, Child = content };
		var host = new Grid { Width = 100, Height = 40, Background = new SolidColorBrush(Colors.White), Children = { rtlElement } };
		var root = new Grid { Children = { host }, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);
		await TestServices.WindowHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorAt(screenshot, new Point(50, 20), Colors.Lime, tolerance: 20);
	}

	[TestMethod]
	[PlatformSensitive]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_RTL_Element_Overflows_Nested_RTL_LTR_RTL()
	{
		using var _ = UITestHelper.ResetWindowContent();

		// The innermost element lays out lime on its left (host 0-100) and red on its right (host 100-200), clipped to the 150px slot.
		var rtlElement = new Border { Width = 200, Height = 40, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left, Child = CreateRedLimeColumns() };
		var ltrHost = new Grid { Width = 150, Height = 40, FlowDirection = FlowDirection.LeftToRight, Background = new SolidColorBrush(Colors.White), Children = { rtlElement } };
		var rtlOuter = new Grid { Width = 150, Height = 40, FlowDirection = FlowDirection.RightToLeft, Children = { ltrHost } };
		var root = new Grid { Children = { rtlOuter }, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);
		await TestServices.WindowHelper.WaitForIdle();

		// The outer grid and the LTR host each mirror, so on screen the host is not mirrored: lime then red.
		var screenshot = await UITestHelper.ScreenShot(rtlOuter);
		var y = screenshot.Height / 2;
		ImageAssert.HasColorAt(screenshot, screenshot.Width * 25 / 150, y, Colors.Lime, tolerance: 20);
		ImageAssert.HasColorAt(screenshot, screenshot.Width * 75 / 150, y, Colors.Lime, tolerance: 20);
		ImageAssert.HasColorAt(screenshot, screenshot.Width * 125 / 150, y, Colors.Red, tolerance: 20);
	}

	[TestMethod]
	[PlatformSensitive]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_RTL_Panel_Overflows_LTR_Slot()
	{
		using var _ = UITestHelper.ResetWindowContent();

		// Panels apply their layout clip in the parent's coordinates (an ancestor clip), and WinUI mirrors it there too
		// (CFrameworkElement::UpdateLayoutClip): the 100px slot at the left of the parent becomes its 100-200 range.
		var rtlPanel = CreateRedLimeColumns();
		rtlPanel.Width = 200;
		rtlPanel.Height = 40;
		rtlPanel.FlowDirection = FlowDirection.RightToLeft;
		rtlPanel.HorizontalAlignment = HorizontalAlignment.Left;
		var host = new Grid { Width = 100, Height = 40, HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Colors.White), Children = { rtlPanel } };
		var root = new Grid { Width = 200, Background = new SolidColorBrush(Colors.Blue), Children = { host }, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);
		await TestServices.WindowHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(root);
		var y = screenshot.Height / 2;
		ImageAssert.HasColorAt(screenshot, screenshot.Width * 50 / 200, y, Colors.White, tolerance: 20);
		ImageAssert.HasColorAt(screenshot, screenshot.Width * 150 / 200, y, Colors.Red, tolerance: 20);
	}

	[TestMethod]
	[PlatformSensitive]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_RTL_TextBlock_Overflows_Slot()
	{
		// https://github.com/unoplatform/uno/issues/24423
		using var _ = UITestHelper.ResetWindowContent();

		// Left-to-right text in a right-to-left layout starts at the right edge and overflows on the left, so only its end is visible.
		var textBlock = new TextBlock { FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.Bold };
		textBlock.Inlines.Add(new Run { Text = "WWWWWWWWWW", Foreground = new SolidColorBrush(Colors.Red) });
		textBlock.Inlines.Add(new Run { Text = "WWWWWWWW", Foreground = new SolidColorBrush(Colors.Lime) });
		var host = new Grid { Width = 100, Height = 40, FlowDirection = FlowDirection.RightToLeft, Background = new SolidColorBrush(Colors.White), Children = { textBlock } };
		var root = new Grid { Children = { host }, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);
		await TestServices.WindowHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(host);
		var width = screenshot.Width;
		var height = screenshot.Height;
		ImageAssert.HasColorInRectangle(screenshot, new System.Drawing.Rectangle(0, 0, width / 4, height), Colors.Lime, tolerance: 20);
		ImageAssert.HasColorInRectangle(screenshot, new System.Drawing.Rectangle(width * 3 / 4, 0, width / 4, height), Colors.Lime, tolerance: 20);
		ImageAssert.DoesNotHaveColorInRectangle(screenshot, new System.Drawing.Rectangle(0, 0, width, height), Colors.Red, tolerance: 20);
	}

	private static Grid CreateRedLimeColumns()
	{
		var grid = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() },
		};
		var second = new Border { Background = new SolidColorBrush(Colors.Lime) };
		Grid.SetColumn(second, 1);
		grid.Children.Add(new Border { Background = new SolidColorBrush(Colors.Red) });
		grid.Children.Add(second);
		return grid;
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_Flyout_Opened_From_RTL_Target()
	{
		// The flow direction of the placement target is forwarded to the popup and presenter (WinUI: ForwardPopupFlowDirection /
		// ForwardTargetPropertiesToPresenter), so flyout content is laid out right-to-left when the target is.
		var first = new Border { Width = 40, Height = 20, Background = new SolidColorBrush(Colors.Red) };
		var second = new Border { Width = 40, Height = 20, Background = new SolidColorBrush(Colors.Green) };
		var content = new StackPanel { Orientation = Orientation.Horizontal, Children = { first, second } };
		var flyout = new Flyout { Content = content };
		var button = new Button
		{
			Content = "Open",
			FlowDirection = FlowDirection.RightToLeft,
			Flyout = flyout,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
		};
		var root = new Grid { Children = { button } };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);

		flyout.ShowAt(button);

		try
		{
			await TestServices.WindowHelper.WaitForLoaded(content);
			await TestServices.WindowHelper.WaitForIdle();

			var presenter = content.FindFirstParent<FlyoutPresenter>();
			Assert.IsNotNull(presenter);
			Assert.AreEqual(FlowDirection.RightToLeft, presenter.FlowDirection);
			Assert.AreEqual(FlowDirection.RightToLeft, content.FlowDirection);

#if SUPPORTS_RTL
			// The presenter is the element whose direction differs from its (popup panel) parent, so it is the one being mirrored.
			Assert.IsFalse(presenter.GetFlowDirectionTransform().IsIdentity);
#endif

			// Mirrored layout: the first child ends up to the right of the second one.
			var firstX = first.TransformToVisual(null).TransformPoint(new Point(0, 0)).X;
			var secondX = second.TransformToVisual(null).TransformPoint(new Point(0, 0)).X;
			Assert.IsTrue(firstX > secondX, $"Expected the first child ({firstX}) to be laid out to the right of the second one ({secondX}).");
		}
		finally
		{
			flyout.Hide();
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_MenuFlyout_Opened_From_RTL_Target()
	{
		var item = new MenuFlyoutItem { Text = "Item" };
		var flyout = new MenuFlyout { Items = { item } };
		var button = new Button
		{
			Content = "Open",
			FlowDirection = FlowDirection.RightToLeft,
			Flyout = flyout,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
		};
		var root = new Grid { Children = { button } };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);

		flyout.ShowAt(button);

		try
		{
			await TestServices.WindowHelper.WaitForLoaded(item);
			await TestServices.WindowHelper.WaitForIdle();

			var presenter = item.FindFirstParent<MenuFlyoutPresenter>();
			Assert.IsNotNull(presenter);
			Assert.AreEqual(FlowDirection.RightToLeft, presenter.FlowDirection);
			Assert.AreEqual(FlowDirection.RightToLeft, item.FlowDirection);
		}
		finally
		{
			flyout.Hide();
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	public async Task When_Flyout_Opened_From_LTR_Target()
	{
		var content = new Border { Width = 40, Height = 20 };
		var flyout = new Flyout { Content = content };
		var button = new Button { Content = "Open", Flyout = flyout, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		var root = new Grid { Children = { button } };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);

		flyout.ShowAt(button);

		try
		{
			await TestServices.WindowHelper.WaitForLoaded(content);
			await TestServices.WindowHelper.WaitForIdle();

			var presenter = content.FindFirstParent<FlyoutPresenter>();
			Assert.IsNotNull(presenter);
			Assert.AreEqual(FlowDirection.LeftToRight, presenter.FlowDirection);
#if SUPPORTS_RTL
			Assert.IsTrue(presenter.GetFlowDirectionTransform().IsIdentity);
#endif
		}
		finally
		{
			flyout.Hide();
		}
	}

	private static Rect GetVisualBounds(FrameworkElement element)
		=> element.TransformToVisual(null).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24422")]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_MenuFlyout_Shown_At_Point(FlowDirection flowDirection)
	{
		// A menu opens towards the trailing side of its point: to the right in left-to-right, to the left in right-to-left.
		using var _ = UITestHelper.ResetWindowContent();
		var target = new Border { Width = 200, Height = 200, Background = new SolidColorBrush(Colors.LightGray), FlowDirection = flowDirection };
		var root = new Grid { Width = 600, Height = 400, Children = { target } };
		var flyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "First item" }, new MenuFlyoutItem { Text = "Second item" } } };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);

		var position = new Point(60, 40);
		flyout.ShowAt(target, new FlyoutShowOptions { Position = position });

		try
		{
			var item = (MenuFlyoutItem)flyout.Items[0];
			await TestServices.WindowHelper.WaitForLoaded(item);
			await TestServices.WindowHelper.WaitForIdle();

			var presenter = item.FindFirstParent<MenuFlyoutPresenter>();
			Assert.IsNotNull(presenter);
			var bounds = GetVisualBounds(presenter);
			var expectedPoint = target.TransformToVisual(null).TransformPoint(position);

			Assert.AreEqual(expectedPoint.Y, bounds.Top, 2, "The menu should open below the point.");

			if (flowDirection is FlowDirection.LeftToRight)
			{
				Assert.AreEqual(expectedPoint.X, bounds.Left, 2, "The menu should open towards the right of the point.");
			}
			else
			{
				Assert.AreEqual(expectedPoint.X, bounds.Right, 2, "The menu should open towards the left of the point.");
			}
		}
		finally
		{
			flyout.Hide();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24422")]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[DataRow(FlyoutPlacementMode.Left, FlowDirection.LeftToRight)]
	[DataRow(FlyoutPlacementMode.Left, FlowDirection.RightToLeft)]
	[DataRow(FlyoutPlacementMode.BottomEdgeAlignedLeft, FlowDirection.LeftToRight)]
	[DataRow(FlyoutPlacementMode.BottomEdgeAlignedLeft, FlowDirection.RightToLeft)]
	public async Task When_Flyout_Placement_Is_Horizontal(FlyoutPlacementMode placement, FlowDirection flowDirection)
	{
		// The side the flyout opens on follows the target's flow direction (Left opens on the right in right-to-left),
		// but edge alignments like BottomEdgeAlignedLeft stay physical, matching WinUI.
		using var _ = UITestHelper.ResetWindowContent();
		var content = new Border { Width = 80, Height = 40, Background = new SolidColorBrush(Colors.Red) };
		var flyout = new Flyout { Content = content, Placement = placement };
		var target = new Button { Content = "Target", Width = 200, Height = 60, FlowDirection = flowDirection, Flyout = flyout, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		var root = new Grid { Width = 600, Height = 400, Children = { target } };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);

		flyout.ShowAt(target);

		try
		{
			await TestServices.WindowHelper.WaitForLoaded(content);
			await TestServices.WindowHelper.WaitForIdle();

			var presenter = content.FindFirstParent<FlyoutPresenter>();
			Assert.IsNotNull(presenter);
			var bounds = GetVisualBounds(presenter);
			var targetBounds = GetVisualBounds(target);
			bool isRightToLeft = flowDirection is FlowDirection.RightToLeft;

			if (placement is FlyoutPlacementMode.Left)
			{
				if (isRightToLeft)
				{
					Assert.IsTrue(bounds.Left >= targetBounds.Right - 1, $"Expected the flyout ({bounds}) on the right of the target ({targetBounds}).");
				}
				else
				{
					Assert.IsTrue(bounds.Right <= targetBounds.Left + 1, $"Expected the flyout ({bounds}) on the left of the target ({targetBounds}).");
				}
			}
			else
			{
				Assert.IsTrue(bounds.Top >= targetBounds.Bottom - 1, $"Expected the flyout ({bounds}) below the target ({targetBounds}).");
				Assert.AreEqual(targetBounds.Left, bounds.Left, 2, "Expected the flyout to be aligned with the target's physical left edge regardless of flow direction.");
			}
		}
		finally
		{
			flyout.Hide();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24422")]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[DataRow(FlowDirection.LeftToRight, FlyoutPlacementMode.Left)]
	[DataRow(FlowDirection.LeftToRight, FlyoutPlacementMode.Right)]
	[DataRow(FlowDirection.RightToLeft, FlyoutPlacementMode.Left)]
	[DataRow(FlowDirection.RightToLeft, FlyoutPlacementMode.Right)]
	[DataRow(FlowDirection.LeftToRight, FlyoutPlacementMode.Top)]
	[DataRow(FlowDirection.RightToLeft, FlyoutPlacementMode.Top)]
	public async Task When_Flyout_Shown_At_Point_With_Placement(FlowDirection flowDirection, FlyoutPlacementMode placement)
	{
		// WinUI places a right-to-left flyout shown at a point by its top-right corner, using the placement offsets of left-to-right.
		// So Right opens on the left of the point, Left ends one presenter width before the point and Top half a width before it.
		using var _ = UITestHelper.ResetWindowContent();
		var content = new Border { Width = 80, Height = 40, Background = new SolidColorBrush(Colors.Red) };
		var flyout = new Flyout { Content = content, Placement = placement };
		var target = new Border { Width = 200, Height = 200, Background = new SolidColorBrush(Colors.LightGray), FlowDirection = flowDirection };
		var root = new Grid { Width = 600, Height = 400, Children = { target } };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(root);

		var position = new Point(100, 100);
		flyout.ShowAt(target, new FlyoutShowOptions { Position = position });

		try
		{
			await TestServices.WindowHelper.WaitForLoaded(content);
			await TestServices.WindowHelper.WaitForIdle();

			var presenter = content.FindFirstParent<FlyoutPresenter>();
			Assert.IsNotNull(presenter);
			var bounds = GetVisualBounds(presenter);
			var expectedPoint = target.TransformToVisual(null).TransformPoint(position);

			var expectedRight = (flowDirection, placement) switch
			{
				(FlowDirection.LeftToRight, FlyoutPlacementMode.Left) => expectedPoint.X,
				(FlowDirection.LeftToRight, FlyoutPlacementMode.Right) => expectedPoint.X + bounds.Width,
				(FlowDirection.LeftToRight, _) => expectedPoint.X + bounds.Width / 2,
				(_, FlyoutPlacementMode.Left) => expectedPoint.X - bounds.Width,
				(_, FlyoutPlacementMode.Right) => expectedPoint.X,
				_ => expectedPoint.X - bounds.Width / 2,
			};

			Assert.AreEqual(expectedRight, bounds.Right, 2, $"Unexpected horizontal position for {placement} in {flowDirection}.");
		}
		finally
		{
			flyout.Hide();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24422")]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Flyout_Shown_At_Point_Near_Left_Edge(FlowDirection flowDirection)
	{
		// Right opens on the left of the point in right-to-left. When it doesn't fit there, it opens towards the right of the
		// point, like WinUI, instead of being moved to the left edge of the window. Left-to-right opens there anyway.
		using var _ = UITestHelper.ResetWindowContent();
		var content = new Border { Width = 80, Height = 40, Background = new SolidColorBrush(Colors.Red) };
		var flyout = new Flyout { Content = content, Placement = FlyoutPlacementMode.Right };
		var target = new Border { Width = 200, Height = 200, Background = new SolidColorBrush(Colors.LightGray), FlowDirection = flowDirection, HorizontalAlignment = HorizontalAlignment.Left };
		var root = new Grid { Children = { target } };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(target);

		// 20 from the left edge of the window, whichever flow direction the target has.
		var position = new Point(flowDirection is FlowDirection.LeftToRight ? 20 : 180, 100);
		flyout.ShowAt(target, new FlyoutShowOptions { Position = position });

		try
		{
			await TestServices.WindowHelper.WaitForLoaded(content);
			await TestServices.WindowHelper.WaitForIdle();

			var presenter = content.FindFirstParent<FlyoutPresenter>();
			Assert.IsNotNull(presenter);
			var bounds = GetVisualBounds(presenter);
			var rootBounds = GetVisualBounds(root);
			var expectedPoint = target.TransformToVisual(null).TransformPoint(position);

			Assert.AreEqual(rootBounds.Left + 20, expectedPoint.X, 2, "The point should be near the left edge of the window.");
			Assert.IsTrue(bounds.Width > 20, $"Test setup: the flyout ({bounds.Width} wide) must not fit on the left of the point.");
			// Moved inside the window instead, its left edge would be on the window's.
			Assert.AreEqual(expectedPoint.X, bounds.Left, 2, "The flyout should open towards the right of the point.");
		}
		finally
		{
			flyout.Hide();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24422")]
	[RunsOnUIThread]
	[RequiresFullWindow]
	// On WinUI a MenuFlyout is always a windowed popup, which flips against the monitor rather than the window, so it
	// doesn't flip at the window's edge there. Uno's popups are never windowed: a menu takes the window's branch, as
	// When_Flyout_Shown_At_Point_Near_Left_Edge does on both.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_MenuFlyout_Shown_At_Point_Near_Left_Edge(FlowDirection flowDirection)
	{
		// A menu that doesn't fit on the left of its point opens towards the right of it, instead of being moved to the left edge of the window.
		// Left-to-right opens there anyway; right-to-left flips there.
		using var _ = UITestHelper.ResetWindowContent();
		var flyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "First item" }, new MenuFlyoutItem { Text = "Second item" } } };
		var target = new Border { Width = 200, Height = 200, Background = new SolidColorBrush(Colors.LightGray), FlowDirection = flowDirection, HorizontalAlignment = HorizontalAlignment.Left };
		var root = new Grid { Children = { target } };

		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(target);

		// 20 from the left edge of the window, whichever flow direction the target has.
		var position = new Point(flowDirection is FlowDirection.LeftToRight ? 20 : 180, 100);
		flyout.ShowAt(target, new FlyoutShowOptions { Position = position });

		try
		{
			var item = (MenuFlyoutItem)flyout.Items[0];
			await TestServices.WindowHelper.WaitForLoaded(item);
			await TestServices.WindowHelper.WaitForIdle();

			var presenter = item.FindFirstParent<MenuFlyoutPresenter>();
			Assert.IsNotNull(presenter);
			var bounds = GetVisualBounds(presenter);
			var rootBounds = GetVisualBounds(root);
			var expectedPoint = target.TransformToVisual(null).TransformPoint(position);

			Assert.AreEqual(rootBounds.Left + 20, expectedPoint.X, 2, "The point should be near the left edge of the window.");
			Assert.IsTrue(bounds.Width > 20, $"Test setup: the menu ({bounds.Width} wide) must not fit on the left of the point.");
			Assert.AreEqual(expectedPoint.X, bounds.Left, 2, "The menu should open towards the right of the point.");
		}
		finally
		{
			flyout.Hide();
		}
	}
}
