using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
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
	//   TextBox, right to left, Latin first: WinUI lays the line out left to right (382/382: its left end). Which end Uno
	//     draws its start at follows the line's base direction, so these rows read it from the ink ("Drawn").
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
	[DataRow("TextBox", true, "LatinFirst", "Drawn")]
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
	[DataRow("PasswordBox", true, "LatinFirst", "Drawn")]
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
		var startsAtRight = startsAt == "Right" || (startsAt == "Drawn" && await IsStartDrawnAtRight(text, rightToLeftBox));
		var startInset = 0.0;
		if (startsAt == "AfterFirstWord")
		{
			var firstWord = new TextBlock { Text = text[..text.IndexOf(" hello", System.StringComparison.Ordinal)], FontSize = 20 };
			firstWord.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
			// The view opens at the caret, drawn one caret width inside the word, and the scroll that shows it goes one more
			// caret width past it, rounded up (RichEditBox.UpdateScrollingToIndex).
#if HAS_UNO
			var caretThickness = TextBlock.CaretThickness;
#else
			var caretThickness = 1.0; // Uno's TextBlock.CaretThickness, internal; this row doesn't run on WinUI.
#endif
			startInset = firstWord.DesiredSize.Width - 2 * caretThickness;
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

		Task<(Control box, ScrollViewer scrollViewer, Button other)> Load() => LoadBox(control, rightToLeftBox, text, rightToLeftParagraph);
	}

	// The view a box opens on, and the one after a text set from code, is there by the first frame: that scroll doesn't
	// animate, as WinUI's doesn't. A caret moved by typing or keys keeps its animation.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow("TextBox", true, "Latin", "Left")]
	[DataRow("RichEditBox", true, "Latin", "Left")]
	public Task When_Long_Line_Box_Shows_Its_Start_From_The_First_Frame(string control, bool rightToLeftBox, string kind, string startsAt)
		=> CheckStartFromTheFirstFrame(control, rightToLeftBox, kind, startsAt);

	// The same for lines that start at their right end and for PasswordBox, which WinUI shows otherwise unfocused (see above).
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	[DataRow("TextBox", false, "Hebrew", "Right")]
	[DataRow("RichEditBox", false, "Hebrew", "Right")]
	[DataRow("PasswordBox", true, "Latin", "Left")]
	public Task When_Long_Right_To_Left_Line_Box_Shows_Its_Start_From_The_First_Frame(string control, bool rightToLeftBox, string kind, string startsAt)
		=> CheckStartFromTheFirstFrame(control, rightToLeftBox, kind, startsAt);

	private static async Task CheckStartFromTheFirstFrame(string control, bool rightToLeftBox, string kind, string startsAt)
	{
		var text = kind == "Latin" ? Latin : Hebrew;
		var box = CreateBox(control, rightToLeftBox, text);
		ScrollViewer scrollViewer = null;
		(double offset, double scrollable)? sample = null;
		var sampling = true;

		// Every frame is sampled from the first one on: the first in which the box has a viewport is the one checked.
		void OnRendering(object sender, object e)
		{
			scrollViewer ??= FindDescendants<ScrollViewer>(box).FirstOrDefault();
			if (sampling && sample is null && scrollViewer is { ViewportWidth: > 0 })
			{
				sample = (scrollViewer.HorizontalOffset, scrollViewer.ScrollableWidth);
			}
		}

		CompositionTarget.Rendering += OnRendering;
		try
		{
			WindowHelper.WindowContent = new StackPanel { Width = 400, FlowDirection = FlowDirection.LeftToRight, Children = { box } };
			await WaitForSample();
			Check("at load");

			sampling = false;
			SetText(box, "x");
			await Settle(scrollViewer);
			sample = null;
			sampling = true;
			SetText(box, text);
			await WaitForSample();
			Check("after its text is set");
		}
		finally
		{
			CompositionTarget.Rendering -= OnRendering;
			WindowHelper.WindowContent = null;
		}

		async Task WaitForSample()
		{
			for (var frame = 0; frame < 100 && sample is null; frame++)
			{
				await NextFrame();
			}
			Assert.IsNotNull(sample, "a frame with the box's viewport");
		}

		void Check(string state)
		{
			var (offset, scrollable) = sample.Value;
			var expected = (startsAt == "Right") != rightToLeftBox ? scrollable : 0;
			Assert.AreEqual(expected, offset, 2, $"{state}: the first frame shows the line's start (offset {offset} of {scrollable})");
		}
	}

	// A scroll to the caret caused by a load or by a text set from code lands at once; every other one (keys, typing, a
	// programmatic selection) animates as before. Every frame is sampled from the action on; "at once" means every frame
	// already shows the final offset, "animated" that the frames pass through more than two offsets.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	[DataRow("TextBox", false, "EndKey")]
	[DataRow("TextBox", true, "EndKey")]
	[DataRow("TextBox", false, "SetAfterKey")]
	[DataRow("TextBox", true, "SetAfterKey")]
	[DataRow("TextBox", false, "SecondSet")]
	[DataRow("TextBox", true, "SecondSet")]
	[DataRow("TextBox", false, "Uncollapse")]
	[DataRow("TextBox", true, "Uncollapse")]
	[DataRow("TextBox", false, "SelectEnd")]
	[DataRow("TextBox", true, "SelectEnd")]
	[DataRow("TextBox", false, "SelectAll")]
	[DataRow("TextBox", true, "SelectAll")]
	[DataRow("TextBox", false, "KeyRightAfterSet")]
	[DataRow("TextBox", true, "KeyRightAfterSet")]
	[DataRow("RichEditBox", false, "EndKey")]
	[DataRow("RichEditBox", true, "EndKey")]
	[DataRow("RichEditBox", false, "SetAfterKey")]
	[DataRow("RichEditBox", true, "SetAfterKey")]
	[DataRow("RichEditBox", false, "SecondSet")]
	[DataRow("RichEditBox", true, "SecondSet")]
	[DataRow("RichEditBox", false, "Uncollapse")]
	[DataRow("RichEditBox", true, "Uncollapse")]
	[DataRow("RichEditBox", false, "SelectEnd")]
	[DataRow("RichEditBox", true, "SelectEnd")]
	[DataRow("RichEditBox", false, "SelectAll")]
	[DataRow("RichEditBox", true, "SelectAll")]
	[DataRow("RichEditBox", false, "KeyRightAfterSet")]
	[DataRow("RichEditBox", true, "KeyRightAfterSet")]
	public async Task When_Caret_Scroll_Comes_From_Code_It_Lands_At_Once_Else_It_Animates(string control, bool rightToLeftBox, string scenario)
	{
		var (box, scrollViewer, _) = await LoadBox(control, rightToLeftBox, Latin);
		var samples = new System.Collections.Generic.List<double>();
		void OnRendering(object sender, object e) => samples.Add(scrollViewer.HorizontalOffset);
		try
		{
			await Settle(scrollViewer);
			var expectAtOnce = scenario is "SetAfterKey" or "SecondSet" or "Uncollapse";
			var text = scenario == "Uncollapse" ? Hebrew : Latin + ", and once more";
			var secondText = text + " and again";
			switch (scenario)
			{
				case "SetAfterKey":
					box.Focus(FocusState.Programmatic);
					await KeyboardHelper.PressKeySequence("$d$_end#$u$_end", box);
					await Settle(scrollViewer);
					break;
				case "SecondSet":
					SetText(box, text);
					await Settle(scrollViewer);
					box.Focus(FocusState.Programmatic);
					SelectEnd();
					await Settle(scrollViewer);
					break;
				case "Uncollapse":
					box.Visibility = Visibility.Collapsed;
					await WindowHelper.WaitForIdle();
					SetText(box, text);
					await WindowHelper.WaitForIdle();
					break;
				default:
					box.Focus(FocusState.Programmatic);
					await Settle(scrollViewer);
					break;
			}
			var before = scrollViewer.HorizontalOffset;

			CompositionTarget.Rendering += OnRendering;
			switch (scenario)
			{
				case "EndKey":
					await KeyboardHelper.PressKeySequence("$d$_end#$u$_end", box);
					break;
				case "KeyRightAfterSet":
					// The key arrives before the text set's layout pass: the user's key wins, and its scroll animates.
					SetText(box, text);
					await KeyboardHelper.PressKeySequence("$d$_end#$u$_end", box);
					break;
				case "SetAfterKey":
					SetText(box, text);
					break;
				case "SecondSet":
					SetText(box, secondText);
					break;
				case "Uncollapse":
					box.Visibility = Visibility.Visible;
					break;
				case "SelectEnd":
					SelectEnd();
					break;
				case "SelectAll":
					if (box is TextBox textBox)
					{
						textBox.SelectAll();
					}
					else
					{
						((RichEditBox)box).Document.Selection.SetRange(0, Latin.Length);
					}
					break;
			}
			var after = await Settle(scrollViewer);
			CompositionTarget.Rendering -= OnRendering;

			if (scenario == "KeyRightAfterSet")
			{
				// The end of the new, longer line.
				Assert.AreEqual(rightToLeftBox ? 0 : scrollViewer.ScrollableWidth, after, 2, $"the box shows the new line's end (offset {after} of {scrollViewer.ScrollableWidth})");
			}
			if (scenario == "Uncollapse")
			{
				// The Hebrew line's start is at its right end.
				Assert.AreEqual(rightToLeftBox ? 0 : scrollViewer.ScrollableWidth, after, 2, $"the box shows the new line's start (offset {after} of {scrollViewer.ScrollableWidth})");
			}
			Assert.IsTrue(Math.Abs(after - before) > 100, $"the view moves ({before} to {after})");
			var offsets = samples.Select(o => Math.Round(o)).Distinct().ToArray();
			var frames = string.Join(", ", samples.Select(o => o.ToString("0", System.Globalization.CultureInfo.InvariantCulture)));
			if (expectAtOnce)
			{
				Assert.AreEqual(1, offsets.Length, $"the view lands at once: {frames}");
			}
			else
			{
				Assert.IsTrue(offsets.Length > 2, $"the view animates: {frames}");
			}
		}
		finally
		{
			CompositionTarget.Rendering -= OnRendering;
			WindowHelper.WindowContent = null;
		}

		void SelectEnd()
		{
			if (box is TextBox selected)
			{
				selected.Select(selected.Text.Length, 0);
			}
			else
			{
				var end = ((RichEditBox)box).Document.GetRange(0, int.MaxValue).EndPosition;
				((RichEditBox)box).Document.Selection.SetRange(end, end);
			}
		}
	}

	// Text set while the box is out of the tree is scrolled to once, when the box is laid out: later layouts leave the view
	// where the user scrolled it.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)] // Uno's scroll that waits for a layout
	[DataRow("TextBox", false)]
	[DataRow("TextBox", true)]
	[DataRow("RichEditBox", false)]
	[DataRow("RichEditBox", true)]
	[DataRow("PasswordBox", false)]
	[DataRow("PasswordBox", true)]
	public async Task When_Text_Is_Set_While_Unloaded_Then_The_View_Stays_Where_It_Is_Scrolled(string control, bool loadCollapsed)
	{
		var (box, _, other) = await LoadBox(control, rightToLeftBox: false, "x");
		try
		{
			var panel = (StackPanel)WindowHelper.WindowContent;
			panel.Children.Remove(box);
			await WindowHelper.WaitForIdle();
			SetText(box, Latin);
			box.Visibility = loadCollapsed ? Visibility.Collapsed : Visibility.Visible;
			panel.Children.Insert(0, box);
			await WindowHelper.WaitFor(() => box.IsLoaded);
			await WindowHelper.WaitForIdle();
			box.Visibility = Visibility.Visible;
			var scrollViewer = FindDescendants<ScrollViewer>(box).First();
			Assert.AreEqual(0, await Settle(scrollViewer), 2, "the box shows the line's start");

			scrollViewer.ChangeView(scrollViewer.ScrollableWidth, null, null, disableAnimation: true);
			var scrolled = await Settle(scrollViewer);
			Assert.IsTrue(scrolled > 100, $"the view is scrolled away from the start ({scrolled})");

			other.Width = 200;
			Assert.AreEqual(scrolled, await Settle(scrollViewer), 2, "the view stays after a layout");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

#if HAS_UNO
	// While the start gripper is dragged the view follows the selection's start, also when that scroll waits for a layout.
	[TestMethod]
	[RequiresScaling(1f)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Start_Gripper_Scroll_Waits_For_Layout_Then_The_Selection_Start_Is_Shown(bool rightToLeftBox)
	{
		var (box, scrollViewer, _) = await LoadBox("TextBox", rightToLeftBox, Latin);
		try
		{
			var textBox = (TextBox)box;
			textBox.Height = 60; // The larger font below must not resize the box, which would scroll it to the selection's end.
			textBox.Focus(FocusState.Programmatic);
			textBox.SelectAll();
			var offset = await Settle(scrollViewer);
			Assert.AreEqual(rightToLeftBox ? 0 : scrollViewer.ScrollableWidth, offset, 2, "the view shows the selection's end");

			textBox.FontSize = 22;
			Assert.IsFalse(textBox.TextBoxView.DisplayBlock.IsLaidOutIn(scrollViewer), "the text waits for a layout");
			((ITextSelectionGripperHost)textBox.Core).ScrollForGripper(isEndGripper: false);
			offset = await Settle(scrollViewer);

			Assert.AreEqual(rightToLeftBox ? scrollViewer.ScrollableWidth : 0, offset, 2, $"the view shows the selection's start (offset {offset} of {scrollViewer.ScrollableWidth})");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
#endif

#if HAS_UNO
	// The layout that has the new text also scrolls it, so a frame drawn before any dispatched work shows the line's start.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow(true, "Latin")]
	[DataRow(false, "Hebrew")]
	public async Task When_RichEditBox_Text_Is_Set_Then_Its_Layout_Shows_The_Start(bool rightToLeftBox, string kind)
	{
		var text = kind == "Latin" ? Latin : Hebrew;
		var (box, scrollViewer, _) = await LoadBox("RichEditBox", rightToLeftBox, text);
		try
		{
			SetText(box, "x");
			await Settle(scrollViewer);

			SetText(box, text);
			box.UpdateLayout();

			Assert.IsTrue(scrollViewer.ScrollableWidth > 100, "the line doesn't fit");
			Assert.AreEqual(scrollViewer.ScrollableWidth, scrollViewer.HorizontalOffset, 2, "the view shows the line's start");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
#endif

	private static Control CreateBox(string control, bool rightToLeftBox, string text, bool rightToLeftParagraph = false)
	{
		Control created = control switch
		{
			"TextBox" => new TextBox { Width = 260, FontSize = 20, TextWrapping = TextWrapping.NoWrap },
			"RichEditBox" => new RichEditBox { Width = 260, FontSize = 20, TextWrapping = TextWrapping.NoWrap },
			_ => new PasswordBox { Width = 260, FontSize = 20, PasswordRevealMode = PasswordRevealMode.Visible },
		};
		created.FlowDirection = rightToLeftBox ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		SetText(created, text, rightToLeftParagraph);
		return created;
	}

	private static async Task<(Control box, ScrollViewer scrollViewer, Button other)> LoadBox(string control, bool rightToLeftBox, string text, bool rightToLeftParagraph = false)
	{
		var created = CreateBox(control, rightToLeftBox, text, rightToLeftParagraph);
		var other = new Button { Content = "other" };
		WindowHelper.WindowContent = new StackPanel { Width = 400, FlowDirection = FlowDirection.LeftToRight, Children = { created, other } };
		await WindowHelper.WaitForLoaded(created);
		return (created, FindDescendants<ScrollViewer>(created).First(), other);
	}

	// rightToLeftParagraph flags a RichEditBox's paragraph right to left (ITextParagraphFormat.RightToLeft), which text set
	// from code doesn't get.
	private static void SetText(Control target, string value, bool rightToLeftParagraph = false)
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

	// Whether the line's start (index 0) is drawn at its right end: its first character alone in red, in a TextBlock that lays
	// the line out as the box's text does (smaller, so the whole line fits in the window), and where the red ink is.
	private static async Task<bool> IsStartDrawnAtRight(string text, bool rightToLeftBox)
	{
		var block = new TextBlock { FontSize = 12, FlowDirection = rightToLeftBox ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
		block.Inlines.Add(new Run { Text = text[..1], Foreground = new SolidColorBrush(Colors.Red) });
		block.Inlines.Add(new Run { Text = text[1..] });
		var host = new Border { FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Colors.White), Child = block };
		WindowHelper.WindowContent = host;
		try
		{
			await WindowHelper.WaitForLoaded(block);
			await WindowHelper.WaitForIdle();
			var bitmap = await UITestHelper.ScreenShot(host);
			var (left, right, dark) = (int.MaxValue, int.MinValue, 0);
			for (var y = 0; y < bitmap.Height; y++)
			{
				for (var x = 0; x < bitmap.Width; x++)
				{
					var pixel = bitmap.GetPixel(x, y);
					if (pixel.R - pixel.G > 80 && pixel.R - pixel.B > 80)
					{
						(left, right) = (System.Math.Min(left, x), System.Math.Max(right, x));
					}
					else if (pixel.R + pixel.G + pixel.B < 300)
					{
						dark++;
					}
				}
			}
			Assert.IsTrue(left <= right, $"the first character is drawn ({bitmap.Width}x{bitmap.Height}, {dark} dark pixels)");
			Assert.IsTrue(block.ActualWidth < 400, $"the whole line fits ({block.ActualWidth} wide)");
			return left + right > bitmap.Width;
		}
		finally
		{
			WindowHelper.WindowContent = null;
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
