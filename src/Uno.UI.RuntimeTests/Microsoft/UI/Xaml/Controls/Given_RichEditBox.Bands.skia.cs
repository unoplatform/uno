#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_RichEditBox
{
	// Enter as a keyboard delivers it, with its character.
	private static async Task TypeEnter(RichEditBox editor)
	{
		editor.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(editor, VirtualKey.Enter, VirtualKeyModifiers.None, unicodeKey: '\r'));
		editor.SafeRaiseEvent(UIElement.KeyUpEvent, new KeyRoutedEventArgs(editor, VirtualKey.Enter, VirtualKeyModifiers.None, unicodeKey: '\r'));
		await WindowHelper.WaitForIdle();
	}

	// A long formatted document (20 pt runs, bold, a list, centred paragraphs, links, inline images) draws in bands what one
	// recording of its layout draws, fresh and after edits, around the band edges at lines 32, 64 and 96: a band that kept a
	// recording it should have dropped shows its old lines there.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Formatted_Document_Is_Edited_Then_Bands_Draw_As_One_Recording(bool rightToLeft)
	{
		using var blocks = Given_TextBox.BlockLength(64);
		try
		{
			// A tall editor at a small font, so that bands 0 to 3 are in view and record in the live tree.
			var editor = await LoadBlockEditor(Given_TextBox_Bands.Lines(12000), e =>
			{
				e.FontSize = 4;
				e.FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			}, width: 420, height: 700);
			var images = ApplyBlockFormatting(editor);
			await WindowHelper.WaitForIdle();
			Assert.IsGreaterThan(0, images, "The document has images.");
			var block = GetDisplayBlock(editor);
			Assert.IsInstanceOfType(block.ParsedText, typeof(BlockStackParsedText), "The block stack lays the document out.");
			Assert.IsGreaterThan(3, block.BandCountForTesting, "The display block is banded.");

			var one = Given_TextBox_Bands.OneRecording(block);
			var probes = new[] { 32, 64, 96 };
			var failures = new List<string>();
			async Task Step(string what)
			{
				await WindowHelper.WaitForIdle();
				var differences = await Given_TextBox_Bands.Compare(block, one, editor.ActualWidth, probes);
				if (differences != 0)
				{
					failures.Add($"{what}: {differences} px");
				}
			}

			int LineStart(int line) => block.ParsedText.GetVisualLine(line).Start;
			editor.Focus(FocusState.Programmatic);
			editor.Document.Selection.SetRange(LineStart(30) + 2, LineStart(34) + 3);
			await Step("a selection across the band edge at line 32");
			editor.Document.Selection.SetRange(LineStart(40) + 3, LineStart(40) + 3);
			await Step("the caret on line 40");
			await KeyboardHelper.InputText("x", editor);
			await Step("a character typed on line 40");
			await TypeEnter(editor);
			await Step("a line break typed on line 40");
			await KeyboardHelper.Backspace(editor);
			await Step("the line break deleted");

			// An image taller than a band, on line 33: it pushes everything below it down.
			var at = LineStart(33) + 2;
			editor.Document.GetRange(at, at).InsertImage(30, 240, 200, VerticalCharacterAlignment.Baseline, "tall", CreateImageStream(Microsoft.UI.Colors.Blue));
			await Step("an image taller than a band inserted on line 33");
			editor.Document.Selection.SetRange(LineStart(50), LineStart(70));
			await KeyboardHelper.Delete(editor);
			await Step("lines 50 to 70 deleted, across blocks");
			await KeyboardHelper.PressKeySequence("$d$_ctrl#$d$_z#$u$_z#$u$_ctrl", editor);
			await Step("the delete undone");

			Assert.AreEqual(0, failures.Count, string.Join("; ", failures));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A caret move and a character typed record the one or two bands they touch, not every band in view.
	// An IME composition's underline goes when the composition ends or moves without changing the text (a commit of what
	// was composed, an update that only resolves part of it), in a band that keeps its layout. The caret is hidden so that
	// its blink doesn't record the band again.
	[TestMethod]
	[PlatformSensitive]
	public async Task When_Composition_Changes_Without_The_Text_Then_Its_Underline_Follows_In_Bands()
	{
		var fake = new FakeImeTextBoxExtension();
		using var ime = RichEditBox.SetImeExtensionForTesting(fake);
		using var blocks = Given_TextBox.BlockLength(64);
		try
		{
			var editor = await LoadBlockEditor(Given_TextBox_Bands.Lines(12000), e => e.FontSize = 4, width: 420, height: 700);
			var block = GetDisplayBlock(editor);
			Assert.IsGreaterThan(3, block.BandCountForTesting, "The display block is banded.");
			var one = Given_TextBox_Bands.OneRecording(block);
			editor.Focus(FocusState.Programmatic);
			editor.Document.CaretType = CaretType.Null;
			var start = block.ParsedText.GetVisualLine(40).Start + 3;
			editor.Document.Selection.SetRange(start, start);
			await WindowHelper.WaitForIdle();
			var failures = new List<string>();
			async Task Step(string name, Action action)
			{
				action();
				await WindowHelper.WaitForIdle();
				if (await Given_TextBox_Bands.Compare(block, one, editor.ActualWidth, 40) is > 0 and var differences)
				{
					failures.Add($"{name}: {differences} px");
				}
			}

			await Step("composing", () => { fake.SimulateCompositionStart(); fake.SimulateCompositionUpdate("nihon"); });
			Assert.IsTrue(editor.IsComposing, "composing");
			await Step("part of it resolved, the same text", () => fake.SimulateCompositionUpdate("nihon", resolvedLength: 2));
			await Step("committed as composed", () => fake.SimulateCompositionComplete("nihon"));
			Assert.IsFalse(editor.IsComposing, "committed");
			await Step("composing again", () => { fake.SimulateCompositionStart(); fake.SimulateCompositionUpdate("go"); });
			await Step("canceled", () => fake.SimulateCompositionCancel());
			Assert.AreEqual(0, failures.Count, string.Join("; ", failures));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Caret_Moves_Or_A_Character_Is_Typed_Then_Its_Bands_Record()
	{
		using var blocks = Given_TextBox.BlockLength(64);
		try
		{
			var editor = await LoadBlockEditor(Given_TextBox_Bands.Lines(40000), e => e.FontSize = 4, width: 420, height: 700);
			var block = GetDisplayBlock(editor);
			var bands = TextBandHost.Find(block.Visual)!;
			Assert.IsNotNull(bands, "The display block is banded.");
			var records = new List<(int band, TextDrawLayers layer)>();
			bands.RecordsForTesting = records;
			int LineStart(int line) => block.ParsedText.GetVisualLine(line).Start;
			editor.Focus(FocusState.Programmatic);
			editor.Document.Selection.SetRange(LineStart(40) + 3, LineStart(40) + 3);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(3);

			async Task<int[]> Recorded(Func<Task> change)
			{
				records.Clear();
				await change();
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender(3);
				return records.Select(r => r.band).Distinct().OrderBy(b => b).ToArray();
			}

			var caret = await Recorded(() => KeyboardHelper.Down(editor));
			Assert.IsTrue(caret.Length is >= 1 and <= 2, $"A caret move records one or two bands: [{string.Join(", ", caret)}].");
			var typed = await Recorded(() => KeyboardHelper.InputText("x", editor));
			Assert.IsTrue(typed.Length is >= 1 and <= 2, $"A character typed records one or two bands: [{string.Join(", ", typed)}].");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Math is laid out whole (not by the block stack), so it keeps one recording, and still draws.
	[TestMethod]
	public async Task When_Math_Then_It_Keeps_One_Recording()
	{
		try
		{
			var editor = new RichEditBox { Width = 300, Height = 120 };
			WindowHelper.WindowContent = editor;
			await WindowHelper.WaitForLoaded(editor);
			editor.Document.SetMathMode(RichEditMathMode.MathOnly);
			editor.Document.SetMathML("<math xmlns=\"http://www.w3.org/1998/Math/MathML\"><mfrac><mi>ab</mi><mi>cd</mi></mfrac><msqrt><mi>xyz</mi></msqrt></math>");
			await WindowHelper.WaitForIdle();
			var block = GetDisplayBlock(editor);
			Assert.AreEqual(0, block.BandCountForTesting, "Math is not banded.");
			Assert.IsGreaterThan(0, block.ParsedText.VisualLineCount, "Math is laid out.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
