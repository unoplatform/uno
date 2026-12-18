using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// A double-tap on a word selects the word, in a TextBlock and a RichTextBlock (CTextBoxHelpers::SelectWordFromTextPosition),
// wherever on the word's last character it lands: on its first or latter half, or past it at the end of a line.
//
// Content: inlines separated by '|' ("<br>" a LineBreak, "<b>text" a Bold Run, "<ui>" an InlineUIContainer, "<p>" a new
// Paragraph), or "options;text" for TextBlock.Text (a single Run in a RichTextBlock), with options from "wrap" (wrapped
// after the second word), "hyphen" (wrapped after the last hyphen), "maxlines" (MaxLines 1, clicked on the lower half of
// the line), "rtl", "run" (a Run in a TextBlock), "word" or "char" (WordEllipsis or CharacterEllipsis) and "width=N" (or
// "width=rN", N times the text's width). Target: the text up to and including the character clicked, at 25 % or 75 % of
// its width, or "past" it (3 px) or "far" past it (60 px), or "+N" px from its leading edge (on an empty line), or the
// middle of the "ellipsis" after it; or the "center" of an empty block. Device: "mouse" and "touch" double-tap, or a touch
// "tap" with nothing selected, which selects the word too, except where the hit is on the line below: past the end of a
// line, or in a TextBlock on the latter half of its last character (TextSelectionManager::OnTapped).
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_DoubleTapWord
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/microsoft/microsoft-ui-xaml/issues/13245")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[DataRow("TextBlock", ";hello new world", "hello new world", "75", "mouse", "world")]
	[DataRow("TextBlock", ";hello new world", "hello new world", "past", "mouse", "world")]
	[DataRow("TextBlock", ";hello new world", "hello", "75", "mouse", "hello ")]
	[DataRow("TextBlock", ";first line\r\nsecond line", "first line", "25", "mouse", "line")]
	[DataRow("TextBlock", ";first line\r\nsecond line", "first line", "75", "mouse", "line")]
	[DataRow("TextBlock", ";first line\r\nsecond line", "first line", "past", "mouse", "line")]
	[DataRow("TextBlock", ";first line\nsecond line", "first line", "past", "mouse", "line")]
	[DataRow("TextBlock", "first line|<br>|second line", "first line", "75", "mouse", "line")]
	[DataRow("TextBlock", "wrap;alpha beta gamma", "alpha beta", "75", "mouse", "beta ")]
	[DataRow("TextBlock", "rtl;שלום עולם", "שלום עולם", "past", "mouse", "עולם")]
	[DataRow("TextBlock", ";hello word.", "hello word.", "past", "mouse", ".")]
	[DataRow("RichTextBlock", "wrap;alpha beta gamma", "alpha beta", "75", "mouse", "beta ")]
	[DataRow("RichTextBlock", "hello new world", "hello new world", "75", "mouse", "world")]
	[DataRow("RichTextBlock", "hello new world", "hello new world", "past", "mouse", "world")]
	[DataRow("RichTextBlock", ";first line\r\nsecond line", "first line", "75", "mouse", "line")]
	[DataRow("RichTextBlock", "first line|<br>|second line", "first line", "75", "mouse", "line")]
	[DataRow("RichTextBlock", "hello new world| next", "hello new world", "75", "mouse", "world")]
	[DataRow("RichTextBlock", "foo|<b>bar", "foo", "75", "mouse", "foo")]
	[DataRow("RichTextBlock", "hello world|<ui>| next", "hello world", "75", "mouse", "world")]
	[DataRow("TextBlock", ";hello new world", "hello new world", "25", "touch", "world")]
	[DataRow("TextBlock", "hello new world", "hello new world", "75", "touch", "world")]
	[DataRow("TextBlock", "hello new world", "hello new world", "past", "touch", "world")]
	[DataRow("TextBlock", ";first line\r\nsecond line", "first line", "past", "touch", "line")]
	[DataRow("TextBlock", ";first line\n\nthird", "first line", "past", "touch", "line")]
	[DataRow("TextBlock", "first line|<br>|second line", "first line", "75", "touch", "line")]
	[DataRow("TextBlock", "foo|<b>bar", "foo", "75", "touch", "foobar")]
	[DataRow("TextBlock", "foo|<b>bar", "foo", "75", "tap", "foobar")]
	[DataRow("TextBlock", ";", "", "center", "touch", "")]
	[DataRow("RichTextBlock", ";", "", "center", "touch", "")]
	[DataRow("RichTextBlock", "hello new world", "hello new world", "75", "touch", "world")]
	[DataRow("RichTextBlock", "hello new world", "hello new world", "past", "touch", "world")]
	[DataRow("RichTextBlock", ";first line\r\nsecond line", "first line", "75", "touch", "line")]
	[DataRow("RichTextBlock", ";first line\r\nsecond line", "first line", "75", "tap", "line")]
	[DataRow("RichTextBlock", "first line|<br>|second line", "first line", "75", "touch", "line")]
	[DataRow("RichTextBlock", "rtl;שלום עולם", "שלום עולם", "past", "touch", "עולם")]
	public Task When_DoubleTapped_Then_Word_Selected(string element, string content, string target, string click, string device, string expected)
		=> DoubleTapAndCheck(element, content, target, click, device, expected);

	// Where WinUI, also with microsoft/microsoft-ui-xaml#13258, selects something else, or where its result wasn't measured.
	// Mouse: past the end of a line that ends in a break, WinUI's hit is on the next line ("" for a LineBreak, "second " in a
	// RichTextBlock); past a soft wrap, it is the next line's start ("gamma"); a space at the start of a line selects the word
	// after it ("econd"). A TextBlock has no caret position on an inline's edge, so a Run's edge ends no word ("foobar", where
	// WinUI selects "foo" or "bar") and a next Run's leading space is the word's trailing space ("world "). Touch: a double-tap
	// on the latter half of a line's last character, or past it, selects the word, as the mouse does, where WinUI clears the
	// selection for a plain Text; a tap there clears it, where WinUI selects the word in a Run or a RichTextBlock. Past a line
	// that ends in spaces, the line's word is selected, never the break or the next line's word. A hit on the ellipsis of a
	// trimmed line is the first character it hides in every host, so a TextBlock.Text selects the word cut, or the first one
	// hidden, as a Run does, where WinUI's Text selects the text's last word.
	[TestMethod]
	[GitHubWorkItem("https://github.com/microsoft/microsoft-ui-xaml/issues/13245")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[DataRow("TextBlock", "first line|<br>|second line", "first line", "past", "mouse", "line")]
	[DataRow("TextBlock", "wrap;alpha beta gamma", "alpha beta ", "past", "mouse", "beta ")]
	[DataRow("TextBlock", ";FirstLine\r\n Second", "\n ", "25", "mouse", " ")]
	[DataRow("TextBlock", "FirstLine|<br>| Second", "\n ", "25", "mouse", " ")]
	[DataRow("TextBlock", "foo|<b>bar", "foo", "75", "mouse", "foobar")]
	[DataRow("TextBlock", "hello new world| next", "hello new world", "75", "mouse", "world ")]
	[DataRow("TextBlock", ";abc   \nxyz", "abc   ", "past", "mouse", "abc   ")]
	[DataRow("TextBlock", "hyphen;aaaa bbbb-cccc", "aaaa bbbb-", "past", "mouse", "-")]
	[DataRow("TextBlock", "maxlines;first alpha\nsecond beta", "first alpha", "past", "mouse", "alpha")]
	[DataRow("RichTextBlock", ";first line\r\nsecond line", "first line", "past", "mouse", "line")]
	[DataRow("RichTextBlock", "first line|<br>|second line", "first line", "past", "mouse", "line")]
	[DataRow("RichTextBlock", "first line|<p>|second line", "first line", "past", "mouse", "line")]
	[DataRow("RichTextBlock", "wrap;alpha beta gamma", "alpha beta ", "past", "mouse", "beta ")]
	[DataRow("RichTextBlock", ";abc   \nxyz", "abc   ", "past", "mouse", "abc   ")]
	[DataRow("RichTextBlock", ";ab😀\nx", "ab😀", "past", "mouse", "ab😀")]
	[DataRow("RichTextBlock", "hyphen;aaaa bbbb-cccc", "aaaa bbbb-", "past", "mouse", "-")]
	[DataRow("RichTextBlock", "maxlines;first alpha\nsecond beta", "first alpha", "past", "mouse", "alpha")]
	[DataRow("TextBlock", ";hello new world", "hello new world", "past", "touch", "world")]
	[DataRow("TextBlock", "wrap;alpha beta gamma", "alpha beta ", "past", "touch", "beta")]
	[DataRow("TextBlock", ";     ", "     ", "past", "touch", "     ")]
	[DataRow("TextBlock", ";FirstLine\r\n Second", "\n ", "25", "touch", "Second")]
	[DataRow("TextBlock", ";abc   \nxyz", "abc   ", "past", "touch", "abc")]
	[DataRow("TextBlock", ";ab\nlonger line", "ab", "far", "touch", "ab")]
	[DataRow("TextBlock", "maxlines;first alpha\nsecond beta", "first alpha", "past", "touch", "alpha")]
	[DataRow("TextBlock", "hello new world", "hello new world", "75", "tap", "")]
	[DataRow("TextBlock", ";first line\r\nsecond line", "first line", "75", "tap", "")]
	[DataRow("TextBlock", ";ab\nlonger line", "ab", "far", "tap", "")]
	[DataRow("RichTextBlock", ";first line\n\nthird", "first line", "past", "touch", "line")]
	[DataRow("RichTextBlock", "wrap;alpha beta gamma", "alpha beta ", "past", "touch", "beta")]
	[DataRow("RichTextBlock", ";abc   \nxyz", "abc   ", "past", "touch", "abc")]
	[DataRow("RichTextBlock", ";ab😀\nx", "ab😀", "past", "touch", "ab😀")]
	[DataRow("RichTextBlock", "hello|<ui>", "hello", "75", "touch", "hello")]
	[DataRow("RichTextBlock", "<b>alpha|<b>beta", "alphabeta", "past", "touch", "alphabeta")]
	[DataRow("TextBlock", ";a\n\nb", "a\n\n", "+40", "mouse", "\n")]
	[DataRow("TextBlock", ";a\n\nb", "a\n\n", "+40", "touch", "b")]
	[DataRow("TextBlock", ";abc\n   xyz", "abc\n ", "25", "tap", "xyz")]
	[DataRow("RichTextBlock", ";a\n\nb", "a\n\n", "+40", "mouse", "\n")]
	[DataRow("RichTextBlock", ";a\n\nb", "a\n\n", "+40", "touch", "b")]
	[DataRow("RichTextBlock", ";abc\n   xyz", "abc\n ", "25", "tap", "xyz")]
	[DataRow("RichTextBlock", ";hello שלום\nx", "hello שלום", "75", "tap", "שלום")]
	[DataRow("RichTextBlock", "rtl;שלום hello\nx", "שלום hello", "75", "tap", "hello")]
	[DataRow("TextBlock", ";a\r\nb", "a", "past", "tap", "")]
	[DataRow("RichTextBlock", "hello new world", "hello new world", "75", "tap", "")]
	[DataRow("RichTextBlock", ";first line\r\nsecond line", "first line", "past", "tap", "")]
	[DataRow("RichTextBlock", ";ab\nlonger line", "ab", "far", "tap", "")]
	[DataRow("TextBlock", "word,width=129.65;hello wonderful world", "hello", "ellipsis", "mouse", "wonderful ")]
	[DataRow("TextBlock", "char,width=129.65;hello wonderful world", "hello wonde", "ellipsis", "mouse", "wonderful ")]
	[DataRow("TextBlock", "rtl,word,width=r0.7;שלום נפלא עולם", "שלום", "ellipsis", "mouse", "נפלא ")]
	[DataRow("RichTextBlock", "rtl,char,width=r0.7;שלום נפלא עולם", "שלום נפ", "ellipsis", "mouse", "נפלא ")]
	[DataRow("RichTextBlock", "word,width=129.65;hello wonderful world", "hello", "ellipsis", "tap", "wonderful")]
	[DataRow("TextBlock", "word,width=129.65;hello wonderful world", "hello", "ellipsis", "touch", "wonderful")]
	public Task When_DoubleTapped_Then_Word_Selected_Unlike_WinUI(string element, string content, string target, string click, string device, string expected)
		=> DoubleTapAndCheck(element, content, target, click, device, expected);

	// On the ellipsis of a trimmed line, and on the last letter before it, in a Run and a RichTextBlock: the values native
	// WinUI selects, measured by a separate probe (from its ink). The click here is placed with Uno's measure, so these rows
	// run on Uno only and pin those values; they weren't run on WinAppSDK.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[DataRow("TextBlock", "run,word,width=129.65;hello wonderful world", "hello", "ellipsis", "mouse", "wonderful ")]
	[DataRow("RichTextBlock", "word,width=129.65;hello wonderful world", "hello", "ellipsis", "mouse", "wonderful ")]
	[DataRow("TextBlock", "run,char,width=129.65;hello wonderful world", "hello wonde", "ellipsis", "mouse", "wonderful ")]
	[DataRow("RichTextBlock", "char,width=129.65;hello wonderful world", "hello wonde", "ellipsis", "mouse", "wonderful ")]
	[DataRow("TextBlock", "run,char,width=63.82;hello wonderful world", "hello", "ellipsis", "mouse", "hello ")]
	[DataRow("RichTextBlock", "char,width=63.82;hello wonderful world", "hello", "ellipsis", "mouse", "hello ")]
	[DataRow("TextBlock", "run,word,width=129.65;hello wonderful world", "hello", "75", "mouse", "hello ")]
	[DataRow("RichTextBlock", "char,width=129.65;hello wonderful world", "hello wonde", "75", "mouse", "wonderful ")]
	public Task When_DoubleTapped_On_Ellipsis_Then_WinUI_Measured_Word_Selected(string element, string content, string target, string click, string device, string expected)
		=> DoubleTapAndCheck(element, content, target, click, device, expected);

	// Past the end of a line that ends in a break, in the RichTextBlockOverflow that shows the paragraph's second line.
	[TestMethod]
	[GitHubWorkItem("https://github.com/microsoft/microsoft-ui-xaml/issues/13245")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[DataRow("mouse")]
	[DataRow("touch")]
	public async Task When_DoubleTapped_Past_A_Line_In_Overflow_Then_Word_Selected(string device)
	{
		var lineHeight = Measure("X").Height;
		var rich = new RichTextBlock { IsTextSelectionEnabled = true, FontSize = 20, Width = 300, Height = lineHeight * 1.5 };
		rich.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "first line\nsecond line\nthird" } } });
		var overflow = new RichTextBlockOverflow { Width = 300, Height = lineHeight * 1.5 };
		rich.OverflowContentTarget = overflow;
		var panel = new StackPanel
		{
			Children = { rich, overflow },
			Margin = new Thickness(20),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};

		try
		{
			await UITestHelper.Load(panel, _ => overflow.IsLoaded);
			await WindowHelper.WaitForIdle();

			var point = overflow.TransformToVisual(null).TransformPoint(new Point(Measure("second line").Width + 3, lineHeight / 2));
			await Inject(device, point);

			Assert.AreEqual("line", rich.SelectedText, device);
#if HAS_UNO
			if (device != "mouse")
			{
				Assert.IsNotNull(rich.SelectionGrippersForTesting, "handles shown");
			}
#endif
		}
		finally
		{
			UITestHelper.CloseAllPopups();
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	private static async Task DoubleTapAndCheck(string kind, string content, string target, string click, string device, string expected)
	{
		var (element, select, selectedText, contentStart, contentEnd) = Create(kind, content);
		try
		{
			// An empty block, or one of spaces only, measures to nothing: wait for it to be loaded, not sized.
			await UITestHelper.Load(new Grid { Children = { element } }, _ => element.IsLoaded);
			await WindowHelper.WaitForIdle();

			// The text read through the selection from the start to each position in turn, and the position each character starts at.
			var text = "";
			var owners = new List<TextPointer>();
			for (var p = contentStart; p.Offset < contentEnd.Offset && p.GetPositionAtOffset(1, LogicalDirection.Forward) is { } next; p = next)
			{
				select(contentStart, next);
				var prefix = selectedText();
				for (var i = text.Length; i < prefix.Length; i++)
				{
					owners.Add(p);
				}

				text = prefix.Length > text.Length ? prefix : text;
			}
			select(contentStart, contentStart);

			Point point;
			if (click == "center")
			{
				point = element.TransformToVisual(null).TransformPoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
			}
			else
			{
				var at = text.IndexOf(target, StringComparison.Ordinal);
				Assert.IsTrue(at >= 0 && target.Length > 0, $"'{target}' isn't in '{Escape(text)}'");

				// The character's box runs from its leading edge to the trailing edge of the position after it.
				var character = owners[at + target.Length - 1];
				var lead = character.GetCharacterRect(LogicalDirection.Forward);
				var trail = character.GetPositionAtOffset(1, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Backward);
				var x = click switch
				{
					"past" => trail.X + 3 * Math.Sign(trail.X - lead.X),
					"far" => trail.X + 60 * Math.Sign(trail.X - lead.X),
					"ellipsis" => owners[0].GetCharacterRect(LogicalDirection.Forward).X + (Measure(target).Width + Measure("…").Width / 2) * Math.Sign(trail.X - lead.X),
					_ when click.StartsWith('+') => lead.X + int.Parse(click, System.Globalization.CultureInfo.InvariantCulture),
					_ => lead.X + (trail.X - lead.X) * int.Parse(click, System.Globalization.CultureInfo.InvariantCulture) / 100,
				};
				var y = lead.Y + lead.Height * (content.StartsWith("maxlines;", StringComparison.Ordinal) ? 0.75 : 0.5);
				point = element.TransformToVisual(null).TransformPoint(new Point(x, y));
			}

			await Inject(device, point);

			Assert.AreEqual(Escape(expected), Escape(selectedText()), $"{kind} '{Escape(content)}', '{Escape(target)}' at {click}, {device}");
#if HAS_UNO
			if (device != "mouse")
			{
				// The handles show on a selected word, and not on an empty selection.
				var grippers = element is TextBlock textBlock ? textBlock.SelectionGrippersForTesting : ((RichTextBlock)element).SelectionGrippersForTesting;
				Assert.AreEqual(expected.Length > 0, grippers is not null, $"handles shown, {kind} '{Escape(content)}', {click}, {device}");
			}
#endif
		}
		finally
		{
			UITestHelper.CloseAllPopups();
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	private static async Task Inject(string device, Point point)
	{
		// Far enough from the previous test's input not to pair with it.
		await Task.Delay(600);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		if (device == "mouse")
		{
			using var mouse = injector.GetMouse();
			mouse.MoveTo(point);
			await WindowHelper.WaitForIdle();
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
		}
		else
		{
			using var finger = injector.GetFinger();
			finger.Press(point);
			finger.Release();
			if (device == "touch")
			{
				finger.Press(point);
				finger.Release();
			}
		}
		await WindowHelper.WaitForIdle();
	}

	private static (FrameworkElement, Action<TextPointer, TextPointer>, Func<string>, TextPointer, TextPointer) Create(string kind, string content)
	{
		var options = content.Contains(';') ? content[..content.IndexOf(';')].Split(',') : Array.Empty<string>();
		var plain = content.Contains(';') ? content[(content.IndexOf(';') + 1)..] : null;

		var paragraphs = new List<List<Inline>> { new() };
		foreach (var part in plain is null ? content.Split('|') : new[] { plain })
		{
			if (part == "<p>")
			{
				paragraphs.Add(new());
				continue;
			}

			paragraphs[^1].Add(part switch
			{
				"<br>" => new LineBreak(),
				"<ui>" => new InlineUIContainer { Child = new Border { Width = 16, Height = 16 } },
				_ when part.StartsWith("<b>", StringComparison.Ordinal) => new Bold { Inlines = { new Run { Text = part[3..] } } },
				_ => new Run { Text = part },
			});
		}

		FrameworkElement element;
		if (kind == "TextBlock")
		{
			var textBlock = new TextBlock { IsTextSelectionEnabled = true };
			if (plain is not null && options.Contains("run"))
			{
				textBlock.Inlines.Add(new Run { Text = plain });
			}
			else if (plain is not null)
			{
				textBlock.Text = plain;
			}
			else
			{
				foreach (var inline in paragraphs.Single())
				{
					textBlock.Inlines.Add(inline);
				}
			}

			element = textBlock;
		}
		else
		{
			var richTextBlock = new RichTextBlock { IsTextSelectionEnabled = true };
			foreach (var inlines in paragraphs)
			{
				var paragraph = new Paragraph();
				foreach (var inline in inlines)
				{
					paragraph.Inlines.Add(inline);
				}

				richTextBlock.Blocks.Add(paragraph);
			}

			element = richTextBlock;
		}

		element.Width = 300;
		element.HorizontalAlignment = HorizontalAlignment.Left;
		element.VerticalAlignment = VerticalAlignment.Top;
		element.Margin = new Thickness(20);
		element.FlowDirection = options.Contains("rtl") ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		var wrapAfter = options.Contains("wrap") ? plain!.LastIndexOf(' ') : options.Contains("hyphen") ? plain!.LastIndexOf('-') + 1 : -1;
		if (wrapAfter >= 0)
		{
			// Between the width of the text up to the wrap point and that of the whole text: the rest wraps.
			element.Width = (Measure(plain!).Width + Measure(plain![..wrapAfter]).Width) / 2;
		}

		if (options.FirstOrDefault(o => o.StartsWith("width=", StringComparison.Ordinal)) is { } width)
		{
			element.Width = width[6] == 'r'
				? Measure(plain!).Width * double.Parse(width[7..], System.Globalization.CultureInfo.InvariantCulture)
				: double.Parse(width[6..], System.Globalization.CultureInfo.InvariantCulture);
		}

		var trimming = options.Contains("word") ? TextTrimming.WordEllipsis : options.Contains("char") ? TextTrimming.CharacterEllipsis : TextTrimming.None;

		if (element is TextBlock block)
		{
			block.FontSize = 20;
			block.TextWrapping = wrapAfter >= 0 ? TextWrapping.Wrap : TextWrapping.NoWrap;
			block.MaxLines = options.Contains("maxlines") ? 1 : 0;
			block.TextTrimming = trimming;
			return (block, block.Select, () => block.SelectedText, block.ContentStart, block.ContentEnd);
		}

		var rich = (RichTextBlock)element;
		rich.FontSize = 20;
		rich.MaxLines = options.Contains("maxlines") ? 1 : 0;
		rich.TextTrimming = trimming;
		if (trimming != TextTrimming.None)
		{
			rich.TextWrapping = TextWrapping.NoWrap;
		}
		return (rich, rich.Select, () => rich.SelectedText, rich.ContentStart, rich.ContentEnd);
	}

	private static Size Measure(string text)
	{
		var block = new TextBlock { Text = text, FontSize = 20 };
		block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		return block.DesiredSize;
	}

	private static string Escape(string text) => text.Replace("\r", "\\r").Replace("\n", "\\n");
}
