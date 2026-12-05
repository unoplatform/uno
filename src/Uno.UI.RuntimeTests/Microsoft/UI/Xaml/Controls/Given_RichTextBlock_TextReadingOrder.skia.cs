using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Helpers.TextInkHelper;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// A hyperlink in a right-to-left RichTextBlock is clicked and reported by automation where it is drawn, at each
// TextReadingOrder. "Link שלום" reads with the link on the left from its content, and with the link on the right in
// the control's direction. Injected input and HyperlinkAutomationPeer have no WinUI counterpart to run against here.
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)] // Needs a Hebrew fallback font, which only Windows is known to have here.
public class Given_RichTextBlock_TextReadingOrder_Skia
{
	private static (RichTextBlock Sut, Hyperlink Link) Create(TextReadingOrder readingOrder)
	{
		var link = new Hyperlink { Foreground = new SolidColorBrush(Colors.Red), UnderlineStyle = UnderlineStyle.None };
		link.Inlines.Add(new Run { Text = "Link" });
		var paragraph = new Paragraph();
		paragraph.Inlines.Add(link);
		paragraph.Inlines.Add(new Run { Text = " שלום", Foreground = new SolidColorBrush(Colors.Green) });
		var sut = new RichTextBlock { Width = 300, FontSize = 24, FlowDirection = FlowDirection.RightToLeft, TextReadingOrder = readingOrder };
		sut.Blocks.Add(paragraph);
		return (sut, link);
	}

	private static void AssertLinkSide(TextReadingOrder readingOrder, InkSpan link, InkSpan hebrew)
		=> Assert.AreEqual(
			readingOrder == TextReadingOrder.DetectFromContent,
			link.Max < hebrew.Min,
			$"Whether the link ({link}) is drawn left of the Hebrew word ({hebrew})");

	[TestMethod]
	[Timeout(120_000)]
	[DataRow(TextReadingOrder.UseFlowDirection)]
	[DataRow(TextReadingOrder.DetectFromContent)]
	public async Task When_Hyperlink_Clicked_Where_Drawn(TextReadingOrder readingOrder)
	{
		var (sut, link) = Create(readingOrder);
		var clicks = 0;
		link.Click += (_, _) => clicks++;

		try
		{
			var (host, bitmap) = await Show(sut);
			var linkInk = DrawnX(bitmap, Colors.Red);
			var hebrewInk = DrawnX(bitmap, Colors.Green);
			AssertLinkSide(readingOrder, linkInk, hebrewInk);

			var origin = host.TransformToVisual(null).TransformPoint(new Point(0, 0));
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			async Task Click(InkSpan ink)
			{
				mouse.MoveTo(new Point(origin.X + (ink.Min + ink.Max) / 2.0, origin.Y + 200));
				await WindowHelper.WaitForIdle();
				mouse.MoveTo(new Point(origin.X + (ink.Min + ink.Max) / 2.0, origin.Y + 14));
				await WindowHelper.WaitForIdle();
				mouse.Press();
				mouse.Release();
				await WindowHelper.WaitForIdle();
			}

			await Click(hebrewInk);
			Assert.AreEqual(0, clicks, "A click on the Hebrew word should not raise the link's Click");
			await Click(linkInk);
			Assert.AreEqual(1, clicks, "A click on the drawn link should raise its Click");

			mouse.MoveTo(new Point(origin.X, origin.Y + 200));
			await WindowHelper.WaitForIdle();
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextReadingOrder.UseFlowDirection)]
	[DataRow(TextReadingOrder.DetectFromContent)]
	public async Task When_Hyperlink_Automation_Bounds_Follow_Reading_Order(TextReadingOrder readingOrder)
	{
		var (sut, _) = Create(readingOrder);

		try
		{
			var (host, bitmap) = await Show(sut);
			var linkInk = DrawnX(bitmap, Colors.Red);
			AssertLinkSide(readingOrder, linkInk, DrawnX(bitmap, Colors.Green));
			var origin = host.TransformToVisual(null).TransformPoint(new Point(0, 0));

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var linkPeer = (peer.GetChildren() ?? new List<AutomationPeer>()).OfType<HyperlinkAutomationPeer>().Single();
			var rect = linkPeer.GetBoundingRectangle();

			Assert.AreEqual(origin.X + linkInk.Min, rect.X, 4, $"The rectangle {rect} should start at the link's ink ({linkInk})");
			Assert.AreEqual(origin.X + linkInk.Max + 1, rect.Right, 4, $"The rectangle {rect} should end at the link's ink ({linkInk})");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
