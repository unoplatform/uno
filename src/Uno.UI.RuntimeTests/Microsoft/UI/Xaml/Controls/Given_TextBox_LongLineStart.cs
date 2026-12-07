using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// Where an editor whose single line doesn't fit is scrolled when the caret isn't moved by the user: it shows the line's
/// start, as WinUI does once the box has focus.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_TextBox_LongLineStart
{
	private const string Latin = "The quick brown fox jumps over the lazy dog, again and again, until the end";
	private const string Hebrew = "שלום עולם זה טקסט ארוך בעברית שאינו נכנס בשורה אחת של התיבה בכלל";
	private const string Arabic = "مرحبا بالعالم هذا نص طويل باللغة العربية لا يتسع في سطر واحد من المربع";
	private const string LatinFirst = "Hello שלום עולם world again זה טקסט ארוך and more text at the end";
	private const string HebrewFirst = "שלום עולם hello world זה טקסט ארוך again and more עוד טקסט בסוף";

	// A box whose single line doesn't fit shows the line's start (index 0), focused or not: at load, after its text is set
	// from code, focused (where WinUI also scrolls to the caret) and after focus leaves. Each row says which end of the line
	// its start is at, as the box lays the line out. A Latin line starts at its left end: HorizontalOffset 0 in a
	// left-to-right box, ScrollableWidth in a right-to-left one, whose offset counts from the right.
	// WinUI, 260-wide box, offset/ScrollableWidth at load, after a set, focused, after focus leaves:
	//   TextBox, left to right: Latin 0/454 0/454 0/494 0/454; Latin first 0/382 0/382 0/423 0/382
	//   TextBox, right to left: Latin 454/454 454/454 494/494 454/454; Latin first 382/382 382/382 423/423 382/382
	//   RichEditBox, left to right: Latin 0/461 0/454 0/454 0/454; Latin first 0/389 0/382 0/382 0/382
	//   RichEditBox, right to left: Latin 461/461 454/454 454/454 454/454; Latin first 389/389 382/382 382/382 382/382
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow("TextBox", false, "Latin", "Left")]
	[DataRow("TextBox", true, "Latin", "Left")]
	[DataRow("TextBox", false, "LatinFirst", "Left")]
	[DataRow("RichEditBox", false, "Latin", "Left")]
	[DataRow("RichEditBox", true, "Latin", "Left")]
	[DataRow("RichEditBox", false, "LatinFirst", "Left")]
	[DataRow("RichEditBox", true, "LatinFirst", "Left")]
	public Task When_Long_Line_Box_Shows_Its_Start(string control, bool rightToLeftBox, string kind, string startsAt)
		=> CheckLongLineShowsItsStart(control, rightToLeftBox, kind, startsAt);

	// The same for lines that start at their right end, and for PasswordBox. Unfocused, WinUI shows these lines' left part
	// (their end) instead, and their start only once focused, so these rows differ from WinUI on purpose: the start is what
	// WinUI itself shows once the box has focus. WinUI, as above:
	//   TextBox, left to right: Hebrew 0/409 0/409 450/450 409/409; Arabic 0/373 0/373 414/414 373/373;
	//     Hebrew first 0/381 0/381 422/422 381/381
	//   TextBox, right to left: Hebrew 409/409 409/409 0/450 0/409; Arabic 373/373 373/373 0/414 0/373;
	//     Hebrew first 381/381 381/381 0/422 0/381
	//   RichEditBox, left to right: Hebrew 0/415 0/409 409/409 409/409; Arabic 0/378 0/373 373/373 373/373
	//   RichEditBox, right to left: Hebrew 415/415 409/409 0/409 0/409; Arabic 378/378 373/373 0/373 0/373
	//   RichEditBox, Hebrew first: WinUI lays the line out left to right in either box (index 0 at its left: 0/381
	//     throughout left to right, 381/381 right to left). The unflagged row is in a right-to-left box, where the first
	//     word, read right to left, is at the line's left end and the line starts at that word's right edge. The
	//     left-to-right row flags its paragraph right to left, as an app does for a right-to-left paragraph, so the line
	//     starts at its right end.
	//   TextBox, right to left, Latin first: WinUI lays the line out left to right (382/382: its left end); Uno right to
	//     left, so it starts at its right end.
	//   PasswordBox, revealed, varies with the state rather than the text: left to right Latin 454/454 0/454 0/454 454/454,
	//     Hebrew 409/409 0/409 409/409 409/409; right to left Latin 0/454 454/454 453/454 0/454, Hebrew 0/409 409/409 0/409 0/409.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	[DataRow("TextBox", false, "Hebrew", "Right")]
	[DataRow("TextBox", true, "Hebrew", "Right")]
	[DataRow("TextBox", false, "Arabic", "Right")]
	[DataRow("TextBox", true, "Arabic", "Right")]
	[DataRow("TextBox", false, "HebrewFirst", "Right")]
	[DataRow("TextBox", true, "HebrewFirst", "Right")]
	[DataRow("TextBox", true, "LatinFirst", "Right")]
	[DataRow("RichEditBox", false, "Hebrew", "Right")]
	[DataRow("RichEditBox", true, "Hebrew", "Right")]
	[DataRow("RichEditBox", false, "Arabic", "Right")]
	[DataRow("RichEditBox", true, "Arabic", "Right")]
	[DataRow("RichEditBox", false, "FlaggedHebrewFirst", "Right")]
	[DataRow("RichEditBox", true, "HebrewFirst", "AfterFirstWord")]
	[DataRow("PasswordBox", false, "Latin", "Left")]
	[DataRow("PasswordBox", true, "Latin", "Left")]
	[DataRow("PasswordBox", false, "Hebrew", "Right")]
	[DataRow("PasswordBox", true, "Hebrew", "Right")]
	[DataRow("PasswordBox", false, "Arabic", "Right")]
	[DataRow("PasswordBox", true, "Arabic", "Right")]
	[DataRow("PasswordBox", false, "LatinFirst", "Left")]
	[DataRow("PasswordBox", true, "LatinFirst", "Right")]
	[DataRow("PasswordBox", false, "HebrewFirst", "Right")]
	[DataRow("PasswordBox", true, "HebrewFirst", "Right")]
	[PlatformSensitive]
	public Task When_Long_Right_To_Left_Line_Box_Shows_Its_Start(string control, bool rightToLeftBox, string kind, string startsAt)
		=> CheckLongLineShowsItsStart(control, rightToLeftBox, kind, startsAt);

	private static async Task CheckLongLineShowsItsStart(string control, bool rightToLeftBox, string kind, string startsAt)
	{
		var text = kind switch
		{
			"Latin" => Latin,
			"Hebrew" => Hebrew,
			"Arabic" => Arabic,
			"LatinFirst" => LatinFirst,
			_ => HebrewFirst,
		};
		var rightToLeftParagraph = kind == "FlaggedHebrewFirst";
		// Which end of the line its start is at. "AfterFirstWord": a line that starts with a right-to-left word laid out left to
		// right starts at that word's right edge, the word being at the line's left end; the view's left edge is there.
		var startsAtRight = startsAt == "Right";
		var startInset = 0.0;
		if (startsAt == "AfterFirstWord")
		{
			var firstWord = new TextBlock { Text = text[..text.IndexOf(" hello", System.StringComparison.Ordinal)], FontSize = 20 };
			firstWord.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
			startInset = firstWord.DesiredSize.Width;
		}

		var (box, scrollViewer, other) = await Load();
		try
		{
			await Check("at load");

			SetText(box, "x", rightToLeftParagraph);
			await Settle(scrollViewer);
			SetText(box, text, rightToLeftParagraph);
			await Check("after its text is set");

			box.Focus(FocusState.Programmatic);
			await Check("focused");

			other.Focus(FocusState.Programmatic);
			await Check("after focus leaves");

			async Task Check(string state)
			{
				var offset = await Settle(scrollViewer);
				Assert.IsTrue(scrollViewer.ScrollableWidth > 100, $"{state}: the line doesn't fit");

				// The offset that shows that end (a focused TextBox's extent is wider: its delete button). A right-to-left box
				// counts its offset from the right.
				var expected = startsAtRight != rightToLeftBox ? scrollViewer.ScrollableWidth - startInset : startInset;
				Assert.AreEqual(expected, offset, 2, $"{state}: the box shows the line's start (offset {offset} of {scrollViewer.ScrollableWidth})");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}

		async Task<(Control box, ScrollViewer scrollViewer, Button other)> Load()
		{
			Control created = control switch
			{
				"TextBox" => new TextBox { Width = 260, FontSize = 20, TextWrapping = TextWrapping.NoWrap },
				"RichEditBox" => new RichEditBox { Width = 260, FontSize = 20, TextWrapping = TextWrapping.NoWrap },
				_ => new PasswordBox { Width = 260, FontSize = 20, PasswordRevealMode = PasswordRevealMode.Visible },
			};
			created.FlowDirection = rightToLeftBox ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			SetText(created, text, rightToLeftParagraph);
			var other = new Button { Content = "other" };
			WindowHelper.WindowContent = new StackPanel { Width = 400, FlowDirection = FlowDirection.LeftToRight, Children = { created, other } };
			await WindowHelper.WaitForLoaded(created);
			return (created, FindDescendants<ScrollViewer>(created).First(), other);
		}

		// rightToLeftParagraph flags a RichEditBox's paragraph right to left (ITextParagraphFormat.RightToLeft), which text set
		// from code doesn't get.
		static void SetText(Control target, string value, bool rightToLeftParagraph)
		{
			switch (target)
			{
				case TextBox textBox:
					textBox.Text = value;
					break;
				case RichEditBox richEditBox:
					richEditBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, value);
					if (rightToLeftParagraph)
					{
						richEditBox.Document.GetRange(0, value.Length).ParagraphFormat.RightToLeft = Microsoft.UI.Text.FormatEffect.On;
					}
					break;
				case PasswordBox passwordBox:
					passwordBox.Password = value;
					break;
			}
		}
	}

	// Until the offset has held for a few frames: a scroll, animated or not, has ended. WinUI's frames come every few
	// milliseconds, so there the offset must also hold for a while, in case an animation starts a few frames late.
	private static async Task<double> Settle(ScrollViewer scrollViewer)
	{
#if HAS_UNO
		const int MinimumHoldMilliseconds = 0;
#else
		const int MinimumHoldMilliseconds = 300;
#endif
		await WindowHelper.WaitForIdle();
		var (offset, still) = (double.NaN, 0);
		var held = System.Diagnostics.Stopwatch.StartNew();
		for (var frame = 0; frame < 600 && (still < 5 || held.ElapsedMilliseconds < MinimumHoldMilliseconds); frame++)
		{
			await NextFrame();
			if (scrollViewer.HorizontalOffset == offset)
			{
				still++;
			}
			else
			{
				(offset, still) = (scrollViewer.HorizontalOffset, 0);
				held.Restart();
			}
		}
		Assert.IsTrue(still >= 5, "the scroll settled");
		return offset;
	}

	// The next frame. On WinUI, UITestHelper.WaitForRender is a 1 s delay, which made a row take about 30 s there.
	private static Task NextFrame()
	{
#if HAS_UNO
		return UITestHelper.WaitForRender();
#else
		var frame = new TaskCompletionSource();
		void OnRendering(object sender, object e)
		{
			CompositionTarget.Rendering -= OnRendering;
			frame.TrySetResult();
		}
		CompositionTarget.Rendering += OnRendering;
		return frame.Task;
#endif
	}

	private static System.Collections.Generic.IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is T match)
			{
				yield return match;
			}
			foreach (var descendant in FindDescendants<T>(child))
			{
				yield return descendant;
			}
		}
	}
}
