#nullable enable

using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// TOM coordinate spaces as RichEdit reports them on WinUI: ClientCoordinates are document coordinates relative to the
// text origin, so padding and scrolling don't change them. GetRect returns them with or without the flag; GetPoint and
// GetRangeFromPoint use screen pixels of the rendered (scrolled) text without it.
public partial class Given_RichEditBox
{
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
	public async Task When_Tom_ClientCoordinates_Start_At_The_Text_Origin()
	{
		var sut = await LoadScrollableRichEditBox();

		sut.Document.GetRange(0, 0).GetRect(PointOptions.ClientCoordinates, out var client, out _);
		sut.Document.GetRange(0, 0).GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Top, PointOptions.ClientCoordinates, out var point);

		// WinUI: exactly (0, 0) for both, whatever the padding and border.
		Assert.AreEqual(0, client.X, 0.5);
		Assert.AreEqual(0, client.Y, 0.5);
		Assert.AreEqual(client.X, point.X, 0.5);
		Assert.AreEqual(client.Y, point.Y, 0.5);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
	public async Task When_Tom_GetRect_Without_ClientCoordinates_Matches_ClientCoordinates()
	{
		var sut = await LoadScrollableRichEditBox();
		var range = sut.Document.GetRange(30, 30);

		range.GetRect(PointOptions.ClientCoordinates, out var client, out _);
		range.GetRect(PointOptions.None, out var none, out _);

		Assert.AreEqual(client, none);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
	public async Task When_Tom_Scrolled_Then_ClientCoordinates_Are_Unchanged_And_Screen_Follows_The_Text()
	{
		const PointOptions keepScroll = PointOptions.NoHorizontalScroll | PointOptions.NoVerticalScroll;
		var sut = await LoadScrollableRichEditBox();
		var range = sut.Document.GetRange(0, 0);
		range.GetRect(PointOptions.ClientCoordinates | keepScroll, out var clientBefore, out _);
		range.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Top, keepScroll, out var screenBefore);

		var scrollViewer = await ScrollToEnd(sut);

		range.GetRect(PointOptions.ClientCoordinates | keepScroll, out var clientAfter, out _);
		range.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Top, keepScroll, out var screenAfter);

		Assert.AreEqual(clientBefore, clientAfter);
		var scale = sut.XamlRoot!.RasterizationScale;
		Assert.AreEqual(scrollViewer.VerticalOffset * scale, screenBefore.Y - screenAfter.Y, 1.5, "Screen coordinates should move with the rendered text.");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
	public async Task When_Tom_GetRangeFromPoint_Round_Trips_Both_Coordinate_Spaces()
	{
		var sut = await LoadScrollableRichEditBox();
		await ScrollToEnd(sut);

		var range = sut.Document.GetRange(30, 30);
		range.GetRect(PointOptions.ClientCoordinates, out var client, out _);
		range.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Baseline, PointOptions.None, out var screen);

		var fromClient = sut.Document.GetRangeFromPoint(new Point(client.X + 1, client.Y + client.Height / 2), PointOptions.ClientCoordinates);
		var fromScreen = sut.Document.GetRangeFromPoint(new Point(screen.X + 1, screen.Y - 2), PointOptions.None);

		Assert.AreEqual(30, fromClient.StartPosition);
		Assert.AreEqual(30, fromScreen.StartPosition);
	}

	// WinUI can update VerticalOffset before the text it renders moves, so wait for the text itself.
	private static async Task<ScrollViewer> ScrollToEnd(RichEditBox sut)
	{
		var scrollViewer = GetGeometryScrollViewer(sut);
		var before = GetTextTop();
		scrollViewer.ChangeView(null, 1000, null, disableAnimation: true);
		await WindowHelper.WaitFor(() => scrollViewer.VerticalOffset > 0 && GetTextTop() != before, timeoutMS: 5000, message: "The text should scroll.");
		await WindowHelper.WaitForIdle();
		return scrollViewer;

		double GetTextTop()
		{
			sut.Document.GetRange(0, 0).GetPoint(
				HorizontalCharacterAlignment.Left,
				VerticalCharacterAlignment.Top,
				PointOptions.NoHorizontalScroll | PointOptions.NoVerticalScroll,
				out var point);
			return point.Y;
		}
	}

	private static async Task<RichEditBox> LoadScrollableRichEditBox()
	{
		var sut = new RichEditBox
		{
			Width = 300,
			Height = 70,
			Padding = new Thickness(10, 5, 6, 6),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Margin = new Thickness(100, 50, 0, 0),
		};
		await UITestHelper.Load(sut);
		sut.Document.SetText(TextSetOptions.None, "line1\rline2\rline3\rline4\rline5\rline6");
		await WindowHelper.WaitForIdle();
		return sut;
	}
}
