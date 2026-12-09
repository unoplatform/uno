using System;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.Win32;
using Windows.Foundation;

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

	// The bridge path every text range takes: the provider answers in root DIPs and is mapped to the screen once.
	[TestMethod]
	public void When_Range_Rects_Then_Mapped_To_The_Screen_Once()
	{
		var range = new FakeRange([10, 20, 30, 16]);

		var screen = Win32UiaCoordinateMath.GetScreenRects(range, new Win32UiaClientArea(1.25, 400, -300));

		CollectionAssert.AreEqual(new double[] { 412.5, -275, 37.5, 20 }, screen);
	}

	[TestMethod]
	public void When_Range_Has_No_Rects_Or_No_Client_Area_Then_None()
	{
		Assert.IsEmpty(Win32UiaCoordinateMath.GetScreenRects(new FakeRange([]), new Win32UiaClientArea(1, 0, 0)));
		Assert.IsEmpty(Win32UiaCoordinateMath.GetScreenRects(new FakeRange([1, 2, 3, 4]), null));
	}

	[TestMethod]
	public void When_Screen_Point_Then_The_Provider_Gets_Root_Dips()
	{
		var provider = new FakeTextProvider();

		var range = Win32UiaCoordinateMath.RangeFromScreenPoint(provider, 412.5, -275, new Win32UiaClientArea(1.25, 400, -300));

		Assert.AreSame(provider.Range, range);
		Assert.AreEqual(new Point(10, 20), provider.Point);
	}

	[TestMethod]
	public void When_Screen_Point_Without_Client_Area_Then_The_Provider_Is_Not_Asked()
	{
		var provider = new FakeTextProvider();

		Assert.IsNull(Win32UiaCoordinateMath.RangeFromScreenPoint(provider, 1, 2, null));
		Assert.IsNull(provider.Point);
	}

	private sealed class FakeTextProvider : ITextProvider
	{
		public ITextRangeProvider Range { get; } = new FakeRange([]);

		public Point? Point { get; private set; }

		public ITextRangeProvider RangeFromPoint(Point screenLocation)
		{
			Point = screenLocation;
			return Range;
		}

		public ITextRangeProvider DocumentRange => throw new NotSupportedException();
		public SupportedTextSelection SupportedTextSelection => throw new NotSupportedException();
		public ITextRangeProvider[] GetSelection() => throw new NotSupportedException();
		public ITextRangeProvider[] GetVisibleRanges() => throw new NotSupportedException();
		public ITextRangeProvider RangeFromChild(IRawElementProviderSimple childElement) => throw new NotSupportedException();
	}

	private sealed class FakeRange(double[] rects) : ITextRangeProvider
	{
		public void GetBoundingRectangles(out double[] returnValue) => returnValue = rects;

		public ITextRangeProvider Clone() => throw new NotSupportedException();
		public bool Compare(ITextRangeProvider textRangeProvider) => throw new NotSupportedException();
		public int CompareEndpoints(TextPatternRangeEndpoint endpoint, ITextRangeProvider textRangeProvider, TextPatternRangeEndpoint targetEndpoint) => throw new NotSupportedException();
		public void ExpandToEnclosingUnit(TextUnit unit) => throw new NotSupportedException();
		public ITextRangeProvider FindAttribute(int attributeId, object value, bool backward) => throw new NotSupportedException();
		public ITextRangeProvider FindText(string text, bool backward, bool ignoreCase) => throw new NotSupportedException();
		public object GetAttributeValue(int attributeId) => throw new NotSupportedException();
		public IRawElementProviderSimple GetEnclosingElement() => throw new NotSupportedException();
		public string GetText(int maxLength) => throw new NotSupportedException();
		public int Move(TextUnit unit, int count) => throw new NotSupportedException();
		public int MoveEndpointByUnit(TextPatternRangeEndpoint endpoint, TextUnit unit, int count) => throw new NotSupportedException();
		public void MoveEndpointByRange(TextPatternRangeEndpoint endpoint, ITextRangeProvider textRangeProvider, TextPatternRangeEndpoint targetEndpoint) => throw new NotSupportedException();
		public void Select() => throw new NotSupportedException();
		public void AddToSelection() => throw new NotSupportedException();
		public void RemoveFromSelection() => throw new NotSupportedException();
		public void ScrollIntoView(bool alignToTop) => throw new NotSupportedException();
		public IRawElementProviderSimple[] GetChildren() => throw new NotSupportedException();
	}
}
