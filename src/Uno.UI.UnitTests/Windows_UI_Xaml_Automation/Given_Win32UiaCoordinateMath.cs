using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.Win32;

namespace Uno.UI.Tests.Windows_UI_Xaml_Automation;

/// <summary>
/// Tests for <see cref="Win32UiaCoordinateMath"/>: text ranges give rects and take points in logical client
/// coordinates, UI Automation wants physical screen pixels.
/// </summary>
[UITestClass]
public class Given_Win32UiaCoordinateMath
{
	private const double Tolerance = 0.0001;

	[TestMethod]
	[DataRow(96u, 1.0)]
	[DataRow(120u, 1.25)]
	[DataRow(192u, 2.0)]
	[DataRow(0u, 1.0)]
	public void When_Dpi_Then_ScaleIsRelativeTo96(uint dpi, double expected)
		=> Assert.AreEqual(expected, Win32UiaCoordinateMath.GetScale(dpi), Tolerance);

	[TestMethod]
	public void When_ClientRects_Then_ScaledAndOffsetByTheClientOrigin()
	{
		var screen = Win32UiaCoordinateMath.ClientRectsToScreen(
			[10, 20, 30, 16, 50, 40, 8, 16],
			scale: 1.25,
			originX: 400,
			originY: -300);

		CollectionAssert.AreEqual(
			new double[] { 412.5, -275, 37.5, 20, 462.5, -250, 10, 20 },
			screen);
	}

	[TestMethod]
	public void When_PartialRect_Then_Dropped()
		=> Assert.AreEqual(4, Win32UiaCoordinateMath.ClientRectsToScreen([1, 2, 3, 4, 5, 6], 1.0, 0, 0).Length);

	[TestMethod]
	[DataRow(1.0, 0, 0)]
	[DataRow(1.25, 400, -300)]
	[DataRow(1.5, -1920, 120)]
	public void When_ScreenPoint_Then_InverseOfTheRectMapping(double scale, int originX, int originY)
	{
		var rect = Win32UiaCoordinateMath.ClientRectsToScreen([37.2, 14.6, 0, 0], scale, originX, originY);

		var (x, y) = Win32UiaCoordinateMath.ScreenPointToClient(rect[0], rect[1], scale, originX, originY);

		Assert.AreEqual(37.2, x, Tolerance);
		Assert.AreEqual(14.6, y, Tolerance);
	}
}
