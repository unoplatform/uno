using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media;

[TestClass]
[RunsOnUIThread]
public class Given_VisualTreeHelper_TextElements
{
	private const string Throws = "THROWS";
	private const int UnexpectedHResult = unchecked((int)0x8000FFFF);

	private static string Probe(DependencyObject element)
	{
		try
		{
			return VisualTreeHelper.GetParent(element)?.GetType().Name ?? "null";
		}
		catch (COMException ex) when (ex.HResult == UnexpectedHResult)
		{
			return Throws;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27070")]
	public async Task When_GetParent_On_TextElements()
	{
		// RichTextBlock > Paragraph > { Run, Bold > Run, Hyperlink > Run }
		var rRun = new Run { Text = "a" };
		var rBoldRun = new Run { Text = "b" };
		var rBold = new Bold();
		rBold.Inlines.Add(rBoldRun);
		var rLinkRun = new Run { Text = "link" };
		var rLink = new Hyperlink();
		rLink.Inlines.Add(rLinkRun);
		var paragraph = new Paragraph();
		paragraph.Inlines.Add(rRun);
		paragraph.Inlines.Add(rBold);
		paragraph.Inlines.Add(rLink);
		var rtb = new RichTextBlock();
		rtb.Blocks.Add(paragraph);

		// TextBlock > { Run, Italic > Run, Hyperlink > Run }
		var tRun = new Run { Text = "a" };
		var tItalicRun = new Run { Text = "i" };
		var tItalic = new Italic();
		tItalic.Inlines.Add(tItalicRun);
		var tLinkRun = new Run { Text = "link" };
		var tLink = new Hyperlink();
		tLink.Inlines.Add(tLinkRun);
		var tb = new TextBlock();
		tb.Inlines.Add(tRun);
		tb.Inlines.Add(tItalic);
		tb.Inlines.Add(tLink);

		// Never added to the window
		var dLink = new Hyperlink();
		dLink.Inlines.Add(new Run { Text = "d" });
		var dParagraph = new Paragraph();
		dParagraph.Inlines.Add(dLink);
		var dRtb = new RichTextBlock();
		dRtb.Blocks.Add(dParagraph);
		var dRun = new Run { Text = "d" };
		var dTb = new TextBlock();
		dTb.Inlines.Add(dRun);

		var root = new StackPanel { Children = { rtb, tb } };
		await UITestHelper.Load(root);

		// Expected values observed on WinUI (WinAppSDK 1.8.260317003)
		var cases = new List<(string Label, DependencyObject Element, string Expected)>
		{
			("RTB Hyperlink", rLink, nameof(RichTextBlock)),
			("RTB Run in Hyperlink", rLinkRun, Throws),
			("RTB Run in Paragraph", rRun, Throws),
			("RTB Bold", rBold, Throws),
			("RTB Run in Bold", rBoldRun, Throws),
			("RTB Paragraph", paragraph, Throws),
			("RTB RichTextBlock", rtb, nameof(StackPanel)),
			("TB Hyperlink", tLink, nameof(TextBlock)),
			("TB Run in Hyperlink", tLinkRun, Throws),
			("TB Run in TextBlock", tRun, Throws),
			("TB Italic", tItalic, Throws),
			("TB Run in Italic", tItalicRun, Throws),
			("Detached Hyperlink in Paragraph", dLink, "null"),
			("Detached Paragraph in RichTextBlock", dParagraph, "null"),
			("Detached Run in TextBlock", dRun, "null"),
		};

		var report = new List<string>();
		var mismatches = 0;
		foreach (var (label, element, expected) in cases)
		{
			var actual = Probe(element);
			if (actual != expected)
			{
				mismatches++;
			}
			report.Add($"{label}: expected={expected} actual={actual}{(actual != expected ? "  <-- MISMATCH" : "")}");
		}

		Assert.AreEqual(0, mismatches, Environment.NewLine + string.Join(Environment.NewLine, report));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27070")]
	public void When_GetParent_On_NonLive_NonTextObject()
	{
		// WinUI checks the live-tree bit before the type, so a non-live object returns null.
		Assert.IsNull(VisualTreeHelper.GetParent(new SolidColorBrush()));
	}
}
