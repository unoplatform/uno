#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.DevTools.Input;
using Windows.System;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// A RichEditBox lays its document out per block (BlockStack) once it is longer than a block. Its layout must equal a
// whole layout of the same document, draw the same, and answer input across block edges as a whole layout does.
public partial class Given_RichEditBox
{
	private const int WholeLayout = int.MaxValue;

	private static async Task<RichEditBox> LoadBlockEditor(string text, Action<RichEditBox>? configure = null, double width = 480, double height = 320)
	{
		var editor = new RichEditBox { Width = width, Height = height, TextWrapping = TextWrapping.Wrap, IsSpellCheckEnabled = false };
		configure?.Invoke(editor);
		editor.Document.SetText(TextSetOptions.None, text);
		WindowHelper.WindowContent = editor;
		await WindowHelper.WaitForLoaded(editor);
		await WindowHelper.WaitForIdle();
		return editor;
	}

	// Runs a scenario on blocks of the given length, then on a whole layout, at the positions the blocks were at (so
	// the scenario can aim at a block's edge), and asserts the two give the same values.
	private static async Task AssertBlocksAnswerAsWhole(
		string label,
		int blockLength,
		string text,
		Action<RichEditBox>? configure,
		Func<RichEditBox, BlockEntry[], Task<List<string>>> scenario,
		double? tolerance = null)
	{
		List<string> stack;
		BlockEntry[] entries;
		using (Given_TextBox.BlockLength(blockLength))
		{
			var editor = await LoadBlockEditor(text, configure);
			var table = editor.BlockStackForTesting?.Table;
			Assert.IsNotNull(table, "the block stack lays the document out");
			Assert.IsGreaterThan(1, table.Count, "the document is more than one block");
			entries = table.Entries.Take(table.Count).ToArray();
			stack = await scenario(editor, entries);
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}

		using (Given_TextBox.BlockLength(WholeLayout))
		{
			var editor = await LoadBlockEditor(text, configure);
			Assert.IsNull(editor.BlockStackForTesting, "a whole layout");
			var whole = await scenario(editor, entries);
			Given_TextBox.AssertSameLayout(label, whole, stack, tolerance);
		}
	}

	// Mixed font sizes give fractional line heights. A block's tops are a double sum of the block heights above it added to
	// the block's own float tops, and a whole layout's are one float sum, so the two round apart, by a few millionths of a
	// pixel; geometry still agrees in every index, line and count. Drawn coordinates are printed to a thousandth, so one
	// can print a step apart.
	private const double MixedSizeTolerance = 0.0015;

	private static List<string> RebLayoutSnapshot(RichEditBox editor)
		=> Given_TextBox.LayoutSnapshot(GetDisplayBlock(editor), editor.GetRenderedTextForTesting());

	// What the layout draws, in order. A whole layout draws its images after every line's text and the stack after each
	// block's, so with images the order is compared within the kinds only: the same primitives at the same places.
	private static List<string> RebDrawSnapshot(RichEditBox editor, int? caret, (int start, int length) selection, bool ordered = true)
	{
		var (entries, kinds, glyphRuns) = Given_TextBox.RecordDraw(GetDisplayBlock(editor), caret, selection, null, squiggles: false);
		var draws = entries.Select(e => "draw " + e);
		return ordered
			? draws.Append("kinds " + string.Join(",", kinds)).Append("glyph runs " + glyphRuns).ToList()
			: draws.OrderBy(e => e, StringComparer.Ordinal).ToList();
	}

	// The formatted document: a 20 pt run, bold, a list, a centred paragraph, a hyperlink and an inline image, repeated
	// through the document so every block holds some. Applied from the end, so an image's character moves nothing yet
	// to be formatted.
	private static int ApplyBlockFormatting(RichEditBox editor)
	{
		var images = 0;
		var document = editor.Document;
		document.GetText(TextGetOptions.None, out var text);
		var starts = new List<int> { 0 };
		for (var i = 0; i < text.Length; i++)
		{
			if (text[i] == '\r' && i + 1 < text.Length)
			{
				starts.Add(i + 1);
			}
		}

		for (var k = starts.Count - 1; k >= 0; k--)
		{
			var start = starts[k];
			var end = k + 1 < starts.Count ? starts[k + 1] - 1 : text.Length;
			if (end - start < 16)
			{
				continue;
			}

			switch (k % 9)
			{
				case 1:
					document.GetRange(start + 2, start + 12).CharacterFormat.Size = 20;
					break;
				case 3:
					document.GetRange(start, start + 15).CharacterFormat.Bold = FormatEffect.On;
					break;
				case 4:
				case 5:
					document.GetRange(start, start).ParagraphFormat.ListType = MarkerType.Bullet;
					break;
				case 6:
					document.GetRange(start, start).ParagraphFormat.Alignment = ParagraphAlignment.Center;
					break;
				case 7:
					document.GetRange(start + 3, start + 10).Link = "\"https://contoso.example\"";
					break;
				case 8:
					document.GetRange(start + 4, start + 4).InsertImage(20, 14, 10, VerticalCharacterAlignment.Baseline, "image", CreateImageStream(Microsoft.UI.Colors.Red));
					images++;
					break;
			}
		}

		return images;
	}

	private static (string text, Action<RichEditBox>? configure) BlockDocument(string kind, int size) => kind switch
	{
		"plain" => (Given_TextBox.BlockStackText("short", size), null),
		"wrapped" => (Given_TextBox.BlockStackText("wrapped", size), null),
		"right to left" => (Given_TextBox.BlockStackText("mixed", size), e => e.FlowDirection = FlowDirection.RightToLeft),
		"formatted" => (Given_TextBox.BlockStackText("short", size), null),
		_ => throw new ArgumentOutOfRangeException(nameof(kind)),
	};

	// Flags the paragraphs that start with Hebrew or Arabic, as the "mixed" document's right-to-left ones do.
	private static void FlagRightToLeftParagraphs(RichEditBox editor)
	{
		var document = editor.Document;
		document.GetText(TextGetOptions.None, out var text);
		for (var start = 0; start < text.Length;)
		{
			var end = text.IndexOf('\r', start);
			end = end < 0 ? text.Length : end;
			if (end > start && text[start] is >= (char)0x0590 and <= (char)0x06FF)
			{
				document.GetRange(start, start).ParagraphFormat.RightToLeft = FormatEffect.On;
			}
			start = end + 1;
		}
	}

	// The stack's layout of a document, fresh and after edits (typing, a line break in, one out, a format across a
	// block edge, an alignment change, a paragraph flagged right to left past the first block and the first paragraph's
	// flag toggled), equals a whole layout's: every geometry query and every draw record. In the right-to-left document,
	// the Hebrew and Arabic paragraphs are flagged.
	[TestMethod]
	[DataRow("plain", 1, 2600)]
	[DataRow("plain", 1024, 2600)]
	[DataRow("plain", 1, 20000)]
	[DataRow("plain", 1024, 20000)]
	[DataRow("wrapped", 1024, 20000)]
	[DataRow("right to left", 1, 2600)]
	[DataRow("right to left", 1024, 2600)]
	[DataRow("right to left", 1024, 20000)]
	[DataRow("formatted", 1, 2600)]
	[DataRow("formatted", 1024, 2600)]
	[DataRow("formatted", 1, 20000)]
	[DataRow("formatted", 1024, 20000)]
	public async Task When_Document_Is_Laid_Out_In_Blocks_Then_It_Equals_A_Whole_Layout(string kind, int blockLength, int size)
	{
		var (text, configure) = BlockDocument(kind, size);
		await Windows_UI_Xaml_Documents.Given_UnicodeTextOptions.WaitForFonts(new Inline[] { new Run { Text = text } }, 480);
		try
		{
			await AssertBlocksAnswerAsWhole($"{kind}, N = {blockLength}, {size} characters", blockLength, text, configure, async (editor, entries) =>
			{
				if (kind == "formatted")
				{
					// The images decode asynchronously: compare once every one is drawn.
					var images = ApplyBlockFormatting(editor);
					await WindowHelper.WaitFor(
						() => RebDrawSnapshot(editor, 0, (0, 0)).Count(v => v.StartsWith("draw image", StringComparison.Ordinal)) == images,
						message: $"the {images} images are drawn");
				}

				if (kind == "right to left")
				{
					FlagRightToLeftParagraphs(editor);
					await WindowHelper.WaitForIdle();
				}

				var values = new List<string>();
				var edge = entries[1].Start;
				values.AddRange(RebLayoutSnapshot(editor).Select(v => "fresh " + v));
				values.AddRange(RebDrawSnapshot(editor, edge, (edge - 20, 60), ordered: kind != "formatted").Select(v => "fresh " + v));

				var document = editor.Document;
				document.GetRange(edge + 3, edge + 3).Text = "Zq ";
				var middle = document.TextLength / 2;
				document.GetRange(middle, middle).Text = "\r";
				document.GetText(TextGetOptions.None, out var current);
				var join = current.IndexOf('\r', document.TextLength * 3 / 4);
				if (join > 0 && join < document.TextLength - 1)
				{
					document.GetRange(join, join + 1).Text = "";
				}

				document.GetRange(Math.Max(0, edge - 5), edge + 10).CharacterFormat.Bold = FormatEffect.On;
				document.GetRange(document.TextLength / 3, document.TextLength / 3).ParagraphFormat.Alignment = ParagraphAlignment.Right;
				document.GetRange(document.TextLength * 2 / 3, document.TextLength * 2 / 3).ParagraphFormat.RightToLeft = FormatEffect.On;
				document.GetRange(0, 0).ParagraphFormat.RightToLeft = FormatEffect.Toggle;
				await WindowHelper.WaitForIdle();

				values.AddRange(RebLayoutSnapshot(editor).Select(v => "edited " + v));
				values.AddRange(RebDrawSnapshot(editor, edge, (edge - 20, 60), ordered: kind != "formatted").Select(v => "edited " + v));
				return values;
			}, kind == "formatted" ? MixedSizeTolerance : null);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The feed answers from the new document whenever the stack reads it: edits queued between layouts (several per
	// layout, random kinds and places, seeded) leave a block table that tiles the document at paragraph ends, and a
	// feed whose paragraph ends advance and match the rendered text. The result equals a whole layout of the same edits.
	[TestMethod]
	[DataRow(1)]
	[DataRow(64)]
	[DataRow(1024)]
	public async Task When_Edits_Are_Queued_Between_Layouts_Then_The_Feed_Keeps_Its_Contract(int blockLength)
	{
		var text = Given_TextBox.BlockStackText("short", 3000);
		var random = new Random(26_829 + blockLength);
		var edits = new List<Action<RichEditTextDocument>>();
		List<string> stack;
		try
		{
			using (Given_TextBox.BlockLength(blockLength))
			{
				var editor = await LoadBlockEditor(text);
				for (var step = 0; step < 60; step++)
				{
					for (var j = random.Next(1, 5); j > 0; j--)
					{
						var edit = RandomEdit(random, editor.Document.TextLength);
						edit(editor.Document);
						edits.Add(edit);
					}

					await WindowHelper.WaitForIdle();
					AssertFeedContract(editor, $"step {step}");
				}

				stack = RebLayoutSnapshot(editor);
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}

			using (Given_TextBox.BlockLength(WholeLayout))
			{
				var editor = await LoadBlockEditor(text);
				foreach (var edit in edits)
				{
					edit(editor.Document);
				}

				await WindowHelper.WaitForIdle();
				Given_TextBox.AssertSameLayout($"N = {blockLength}, {edits.Count} edits", RebLayoutSnapshot(editor), stack, MixedSizeTolerance);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static Action<RichEditTextDocument> RandomEdit(Random random, int length)
	{
		var at = random.Next(0, Math.Max(1, length - 1));
		var span = Math.Min(random.Next(0, 40), Math.Max(0, length - 1 - at));
		switch (random.Next(0, 16))
		{
			case 7:
				// At the end: before the final paragraph mark.
				var tail = "end" + random.Next(0, 100).ToString(CultureInfo.InvariantCulture) + (random.Next(0, 2) == 0 ? "\r" : " ");
				return d => d.GetRange(d.TextLength - 1, d.TextLength - 1).Text = tail;
			case 8:
				// Shrunk to one block or none (a short document, laid out whole), or grown back past a block: separate
				// edits, so a layout between them sees the short document and the stack is let go and made again.
				if (random.Next(0, 2) == 0)
				{
					var keep = random.Next(0, 600);
					return d => d.GetRange(Math.Min(keep, d.TextLength - 1), d.TextLength - 1).Text = "";
				}

				var regrown = Given_TextBox.BlockStackText("short", 1200 + random.Next(0, 2000));
				return d => d.GetRange(d.TextLength - 1, d.TextLength - 1).Text = regrown;
			case 9:
				return d =>
				{
					if (d.CanUndo())
					{
						d.Undo();
					}
				};
			case 10:
				return d =>
				{
					if (d.CanRedo())
					{
						d.Redo();
					}
				};
			case 11:
				var replaced = Given_TextBox.BlockStackText(random.Next(0, 2) == 0 ? "short" : "wrapped", 1500 + random.Next(0, 2500));
				return d => d.SetText(TextSetOptions.None, replaced);
			case 12:
				// Into math and back: the cache from before math must not survive it.
				var after = Given_TextBox.BlockStackText("short", 1500 + random.Next(0, 1500));
				return d =>
				{
					d.SetMathMode(RichEditMathMode.MathOnly);
					d.Selection.TypeText("x^2+1");
					d.SetMathMode(RichEditMathMode.NoMath);
					d.SetText(TextSetOptions.None, after);
				};
			case 13:
			case 14:
			case 15:
				var typed = "fuzz" + random.Next(0, 100).ToString(CultureInfo.InvariantCulture) + " ";
				return d => d.GetRange(at, at).Text = typed;
			case 0:
			case 1:
				var word = "edit" + random.Next(0, 100).ToString(CultureInfo.InvariantCulture) + (random.Next(0, 3) == 0 ? "\r" : " ");
				return d => d.GetRange(at, at).Text = word;
			case 2:
				return d => d.GetRange(at, at + span).Text = "";
			case 3:
				var bold = random.Next(0, 2) == 0 ? FormatEffect.On : FormatEffect.Off;
				return d => d.GetRange(at, at + span).CharacterFormat.Bold = bold;
			case 4:
				var size = 11 + random.Next(0, 3) * 4;
				return d => d.GetRange(at, at + span).CharacterFormat.Size = size;
			case 5:
				var alignment = random.Next(0, 3) switch { 0 => ParagraphAlignment.Left, 1 => ParagraphAlignment.Center, _ => ParagraphAlignment.Right };
				return d => d.GetRange(at, at).ParagraphFormat.Alignment = alignment;
			default:
				var list = random.Next(0, 2) == 0 ? MarkerType.Bullet : MarkerType.None;
				return d => d.GetRange(at, at + span).ParagraphFormat.ListType = list;
		}
	}

	private static void AssertFeedContract(RichEditBox editor, string label)
	{
		var text = editor.GetRenderedTextForTesting();
		var stack = editor.BlockStackForTesting;
		if (text.Length <= BlockStack.MinBlockLength)
		{
			Assert.IsNull(stack, $"{label}: a document of one block is laid out whole");
			return;
		}

		Assert.IsNotNull(stack, label);
		var table = stack.Table;
		Assert.AreEqual(text.Length, table.TextLength, $"{label}: the table spans the rendered text");
		var position = 0;
		for (var i = 0; i < table.Count; i++)
		{
			var entry = table.Entries[i];
			Assert.AreEqual(position, entry.Start, $"{label}: block {i} starts where block {i - 1} ends");
			Assert.IsGreaterThan(0, entry.Length, $"{label}: block {i} is not empty");
			position = entry.End;
			Assert.IsTrue(position == text.Length || text[position - 1] == '\r', $"{label}: block {i} ends at a paragraph end ({position})");
		}

		Assert.AreEqual(text.Length, position, $"{label}: the blocks tile the text");

		var feed = editor.CreateBlockFeedForTesting();
		Assert.IsNotNull(feed, label);
		for (var i = 0; i < text.Length; i++)
		{
			var lineBreak = text.IndexOf('\r', i);
			var expected = lineBreak < 0 ? text.Length : lineBreak + 1;
			var end = feed.NextParagraphEnd(i);
			if (end != expected)
			{
				Assert.Fail($"{label}: NextParagraphEnd({i}) is {end}, the rendered text's paragraph ends at {expected}");
			}
		}

		Assert.AreEqual(text.Length, feed.NextParagraphEnd(text.Length), $"{label}: at the end, the end");
	}

	// Very large documents (thousands of fragments) used to draw no selection and the caret at the start: the display
	// block had no text to clamp them to. Every size now takes the rendered length.
	[TestMethod]
	public async Task When_Document_Has_Thousands_Of_Fragments_Then_Selection_And_Caret_Are_Drawn()
	{
		var editor = new RichEditBox { Width = 480, Height = 200, TextWrapping = TextWrapping.Wrap, IsSpellCheckEnabled = false };
		try
		{
			editor.Document.SetText(TextSetOptions.FormatRtf, BuildAlternatingRunRtf(8200, 1));
			WindowHelper.WindowContent = editor;
			await WindowHelper.WaitForLoaded(editor);
			editor.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			var block = GetDisplayBlock(editor);

			editor.Document.Selection.SetRange(100, 110);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(new TextBlock.Range(100, 110), block.Selection, "the selection the display block draws");

			editor.Document.Selection.SetRange(5000, 5000);
			await WindowHelper.WaitFor(() => block.RenderCaret is not null, message: "the caret is drawn");
			Assert.AreEqual(5000, block.RenderCaret!.Value.index, "where the caret is drawn");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Math takes its styles from the document, not from inlines, and its selection and caret reach the display block
	// at their positions inside the math.
	[TestMethod]
	public async Task When_Math_Is_Selected_Then_Selection_And_Caret_Reach_The_Display_Block()
	{
		var editor = new RichEditBox { Width = 320, Height = 160, FontSize = 32, IsSpellCheckEnabled = false };
		try
		{
			editor.Document.SetMathMode(RichEditMathMode.MathOnly);
			editor.Document.SetMathML("<math xmlns=\"http://www.w3.org/1998/Math/MathML\"><mfrac><mi>ab</mi><mi>cd</mi></mfrac><msqrt><mi>xyz</mi></msqrt></math>");
			WindowHelper.WindowContent = editor;
			await WindowHelper.WaitForLoaded(editor);
			editor.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			var block = GetDisplayBlock(editor);
			Assert.IsInstanceOfType<MathTextLayoutSource>(block.CustomTextLayout);
			Assert.HasCount(0, block.Inlines, "the display block holds no inlines for math");
			Assert.IsNull(editor.BlockStackForTesting, "math isn't laid out in blocks");
			var styles = ((MathTextLayoutSource)block.CustomTextLayout!).StyleRuns;
			Assert.IsNotNull(styles);
			Assert.IsNotEmpty(styles, "the math's styles come from the document");

			editor.Document.Selection.SetRange(1, 3);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(new TextBlock.Range(1, 3), block.Selection);

			editor.Document.Selection.SetRange(11, 11);
			await WindowHelper.WaitFor(() => block.RenderCaret is not null, message: "the caret is drawn");
			Assert.AreEqual(11, block.RenderCaret!.Value.index);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Caret up and down keep their remembered x across a block edge, as in a whole layout.
	[TestMethod]
	[DataRow(VirtualKey.Down)]
	[DataRow(VirtualKey.Up)]
	public async Task When_Caret_Moves_Vertically_Across_Block_Edges_Then_It_Lands_As_In_Whole_Layout(VirtualKey key)
	{
		var text = Given_TextBox.BlockStackText("mixed", 2000);
		try
		{
			await AssertBlocksAnswerAsWhole($"{key}", 64, text, null, async (editor, entries) =>
			{
				editor.Focus(FocusState.Programmatic);
				var start = key == VirtualKey.Down ? entries[1].End - 12 : entries[4].Start + 7;
				editor.Document.Selection.SetRange(start, start);
				await WindowHelper.WaitForIdle();
				var positions = new List<string>();
				for (var i = 0; i < 12; i++)
				{
					RaiseKey(editor, key);
					await WindowHelper.WaitForIdle();
					positions.Add($"{key} {i}: {editor.Document.Selection.StartPosition}");
				}

				return positions;
			});
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Word navigation from a block's start goes into the block above, and back.
	[TestMethod]
	public async Task When_Word_Navigation_Starts_At_A_Block_Start_Then_It_Lands_As_In_Whole_Layout()
	{
		var text = Given_TextBox.BlockStackText("short", 2000);
		try
		{
			await AssertBlocksAnswerAsWhole("Ctrl+Left, Ctrl+Right", 64, text, null, async (editor, entries) =>
			{
				editor.Focus(FocusState.Programmatic);
				editor.Document.Selection.SetRange(entries[2].Start, entries[2].Start);
				await WindowHelper.WaitForIdle();
				var positions = new List<string>();
				foreach (var key in new[] { VirtualKey.Left, VirtualKey.Left, VirtualKey.Left, VirtualKey.Right, VirtualKey.Right, VirtualKey.Right, VirtualKey.Right })
				{
					RaiseKey(editor, key, VirtualKeyModifiers.Control);
					await WindowHelper.WaitForIdle();
					positions.Add($"{key}: {editor.Document.Selection.StartPosition}");
				}

				return positions;
			});
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A mouse drag from one block into a later one selects what it selects in a whole layout.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
	public async Task When_Mouse_Drags_Across_Blocks_Then_Selection_Is_As_In_Whole_Layout()
	{
		var text = Given_TextBox.BlockStackText("short", 1500);
		try
		{
			await AssertBlocksAnswerAsWhole("drag", 64, text, null, async (editor, entries) =>
			{
				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using var mouse = injector.GetMouse();
				var from = entries[0].End - 9;
				var to = entries[2].Start + 5;
				mouse.MoveTo(GetTextPoint(editor, from), steps: 1);
				mouse.Press();
				await WindowHelper.WaitForIdle();
				mouse.MoveTo(GetTextPoint(editor, to), steps: 10);
				mouse.Release();
				await WindowHelper.WaitForIdle();
				editor.SelectionFlyout?.Hide();
				var selection = editor.Document.Selection;
				var block = GetDisplayBlock(editor);
				return new List<string>
				{
					$"selection {selection.StartPosition}..{selection.EndPosition}",
					$"drawn {block.Selection}",
				};
			});
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// An IME composition that ends at a block's last character lays out and commits as in a whole layout.
	[TestMethod]
	public async Task When_Composition_Ends_At_A_Block_Edge_Then_It_Is_Laid_Out_As_In_Whole_Layout()
	{
		var text = Given_TextBox.BlockStackText("short", 2000);
		try
		{
			await AssertBlocksAnswerAsWhole("composition", 64, text, null, async (editor, entries) =>
			{
				var fake = new FakeImeTextBoxExtension();
				using var ime = RichEditBox.SetImeExtensionForTesting(fake);
				editor.Focus(FocusState.Programmatic);
				var edge = entries[1].End - 1;
				editor.Document.Selection.SetRange(edge, edge);
				await WindowHelper.WaitForIdle();
				var values = new List<string>();

				fake.SimulateCompositionStart();
				fake.SimulateCompositionUpdate("ni");
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(editor.IsComposing);
				var layout = GetDisplayBlock(editor).ParsedText;
				values.Add($"composing caret {editor.Document.Selection.StartPosition} {RectText(layout.GetRectForIndex(edge + 2))}");
				values.AddRange(RebLayoutSnapshot(editor).Select(v => "composing " + v));

				fake.SimulateCompositionComplete("nihao");
				await WindowHelper.WaitForIdle();
				values.Add($"committed {editor.Document.GetTextInRange(edge - 3, edge + 6)} caret {editor.Document.Selection.StartPosition}");
				values.AddRange(RebLayoutSnapshot(editor).Select(v => "committed " + v));
				return values;
			});
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static string RectText(Windows.Foundation.Rect r) => FormattableString.Invariant($"{r.X:R},{r.Y:R},{r.Width:R},{r.Height:R}");

	// The proofing menu reads its correction from the block that holds the caret, and its suggestion replaces the word.
	[TestMethod]
	public async Task When_Misspelled_Word_Is_In_A_Later_Block_Then_The_Proofing_Menu_Corrects_It()
	{
		using var _ = Given_TextBox.BlockLength(64);
		var previousChecker = UnicodeText.SpellCheckingServiceOverrideForTesting;
		UnicodeText.SpellCheckingServiceOverrideForTesting = new Given_TextBox.LetterLSpellChecker();
		try
		{
			var text = Given_TextBox.BlockStackText("short", 2000);
			var editor = await LoadBlockEditor(text, e => e.IsSpellCheckEnabled = true);
			var table = editor.BlockStackForTesting!.Table;
			var entry = table.Entries[3];
			editor.Document.GetText(TextGetOptions.None, out var documentText);
			var word = documentText.IndexOf(" l", entry.Start, entry.Length, StringComparison.Ordinal) + 1;
			var wordEnd = documentText.IndexOfAny(new[] { ' ', '\r' }, word);
			Assert.IsGreaterThan(entry.Start, word, "block 3 has a word starting with 'l'");

			var lengthBefore = editor.Document.TextLength;
			editor.Focus(FocusState.Programmatic);
			editor.Document.Selection.SetRange(word + 2, word + 2);
			await WindowHelper.WaitForIdle();
			var menu = (MenuFlyout)editor.ProofingMenuFlyout;
			var item = menu.Items.OfType<MenuFlyoutItem>().FirstOrDefault();
			Assert.IsNotNull(item, "the proofing menu has the block's suggestion");
			Assert.AreEqual("suggestion", item.Text);

			((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item)).Invoke();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("suggestion", editor.Document.GetTextInRange(word, word + "suggestion".Length));
			Assert.AreEqual(lengthBefore - (wordEnd - word) + "suggestion".Length, editor.Document.TextLength);
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = previousChecker;
			WindowHelper.WindowContent = null;
		}
	}

	// Hebrew typed at the start of a Latin paragraph doesn't change its direction (only its flag does), and every block is
	// still laid out as a whole layout lays it out.
	[TestMethod]
	[DataRow(true, true)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	[DataRow(false, false)]
	public async Task When_Hebrew_Is_Typed_At_The_Start_Then_Every_Block_Is_Laid_Out_As_In_Whole_Layout(bool typed, bool detectAlignment)
	{
		const string hebrew = "\u05E9\u05DC\u05D5\u05DD ";
		var text = Given_TextBox.BlockStackText("short", 2000);
		await Windows_UI_Xaml_Documents.Given_UnicodeTextOptions.WaitForFonts(new Inline[] { new Run { Text = hebrew + text } }, 480);
		try
		{
			Action<RichEditBox>? configure = detectAlignment ? e => e.TextAlignment = TextAlignment.DetectFromContent : null;
			await AssertBlocksAnswerAsWhole($"Hebrew at the start, typed {typed}, detected alignment {detectAlignment}", 64, typed ? text : hebrew + text, configure, async (editor, entries) =>
			{
				if (typed)
				{
					editor.Focus(FocusState.Programmatic);
					editor.Document.Selection.SetRange(0, 0);
					await WindowHelper.WaitForIdle();
					await TypeAsync(editor, hebrew);
				}

				return RebLayoutSnapshot(editor);
			});
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Flipping one paragraph's right-to-left flag lays its block out again, and no other block, once the document has a
	// flagged paragraph (the first one anywhere changes every block's key).
	[TestMethod]
	public async Task When_A_Paragraph_Flag_Flips_Then_Only_Its_Block_Is_Laid_Out()
	{
		try
		{
			using (Given_TextBox.BlockLength(256))
			{
				var editor = await LoadBlockEditor(Given_TextBox.BlockStackText("mixed", 6000), e => e.FlowDirection = FlowDirection.RightToLeft);
				FlagRightToLeftParagraphs(editor);
				await WindowHelper.WaitForIdle();
				var stack = editor.BlockStackForTesting;
				Assert.IsNotNull(stack);
				Assert.IsGreaterThan(4, stack.Table.Count, "the document is several blocks");
				// A paragraph well inside block 2: a format change also rebuilds the paragraph on each side of it, and the rebuilt
				// range starts a character before the first, so two paragraphs of the block come before it and one after.
				var block = stack.Table.Entries[2];
				editor.Document.GetText(TextGetOptions.None, out var text);
				var target = text.IndexOf('\r', text.IndexOf('\r', block.Start) + 1) + 1;
				Assert.IsTrue(text.IndexOf('\r', text.IndexOf('\r', target) + 1) < block.End - 1, "block 2 holds four paragraphs");

				var before = stack.Table.Entries.Take(stack.Table.Count).Select(e => e.Block).ToArray();
				var blocksLaidOut = 0;
				using (BlockStack.ObserveLayoutsForTesting((s, report) => blocksLaidOut += ReferenceEquals(s, stack) ? report.BlocksLaidOut : 0))
				{
					editor.Document.GetRange(target, target).ParagraphFormat.RightToLeft = FormatEffect.Toggle;
					await WindowHelper.WaitForIdle();
				}

				var replaced = Enumerable.Range(0, stack.Table.Count).Where(i => i >= before.Length || !ReferenceEquals(before[i], stack.Table.Entries[i].Block)).ToArray();
				Assert.AreEqual(1, blocksLaidOut, $"only the block of the flipped paragraph is laid out again; blocks replaced: {string.Join(", ", replaced)}");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The x of the fifth character: proportional to the font size.
	private static double FifthCharacterX(RichEditBox editor) => GetDisplayBlock(editor).ParsedText.GetRectForIndex(4).X;

	// A system text-scale change reaches the document whole or in blocks: the editor's run sits in no inline collection, so
	// the change that resets every inline's font must reach it another way.
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Text_Scale_Changes_Then_The_Document_Follows(bool large)
	{
		var previous = Uno.UI.Xaml.Core.CoreServices.Instance.FontScale;
		try
		{
			var editor = await LoadBlockEditor(large ? Given_TextBox.BlockStackText("short", 2000) : "Hello world");
			Assert.AreEqual(editor.Document.TextLength > Microsoft.UI.Xaml.Documents.BlockStack.MinBlockLength, editor.BlockStackForTesting is not null, "laid out in blocks once longer than a block");
			var x = FifthCharacterX(editor);
			Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(1.5);
			await WindowHelper.WaitForIdle();
			// Larger text scales by less than the factor (as on WinUI), so the check is that it grew.
			Assert.IsGreaterThan(x * 1.2, FifthCharacterX(editor), "the text follows the system text scale");
		}
		finally
		{
			Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(previous);
			WindowHelper.WindowContent = null;
		}
	}

	// The opt-out from the system text scale reaches the document whole or in blocks.
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Text_Scale_Is_Ignored_Then_The_Document_Keeps_Its_Size(bool large)
	{
		var previous = Uno.UI.Xaml.Core.CoreServices.Instance.FontScale;
		var previousIgnore = Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor;
		try
		{
			var editor = await LoadBlockEditor(large ? Given_TextBox.BlockStackText("short", 2000) : "Hello world");
			var x = FifthCharacterX(editor);
			Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(1.5);
			await WindowHelper.WaitForIdle();
			Assert.IsGreaterThan(x * 1.3, FifthCharacterX(editor), "scaled first");

			Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor = true;
			Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(1.5);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(x, FifthCharacterX(editor), 0.01, "the opt-out restores the unscaled size");
		}
		finally
		{
			Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor = previousIgnore;
			Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(previous);
			WindowHelper.WindowContent = null;
		}
	}

	// The colour of the first glyph drawn.
	private static string FirstGlyphColor(RichEditBox editor)
		=> RebDrawSnapshot(editor, null, (0, 0)).First(e => e.StartsWith("draw glyph", StringComparison.Ordinal)).Split(' ')[4];

	// A theme change reaches the document's default foreground, whole or in blocks.
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Theme_Changes_Then_The_Document_Takes_Its_Foreground(bool large)
	{
		try
		{
			var editor = await LoadBlockEditor(large ? Given_TextBox.BlockStackText("short", 2000) : "Hello world");
			var light = FirstGlyphColor(editor);
			using (ThemeHelper.UseDarkTheme())
			{
				await WindowHelper.WaitForIdle();
				Assert.AreNotEqual(light, FirstGlyphColor(editor), "the dark theme's foreground");
			}

			await WindowHelper.WaitForIdle();
			Assert.AreEqual(light, FirstGlyphColor(editor), "back to the light theme's");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The same document laid out whole, in this editor: the block length lifted, a new layout, then put back.
	private static async Task<List<string>> WholeLayoutSnapshot(RichEditBox editor)
	{
		List<string> whole;
		using (Given_TextBox.BlockLength(WholeLayout))
		{
			GetDisplayBlock(editor).InvalidateMeasure();
			await WindowHelper.WaitForIdle();
			Assert.IsNull(editor.BlockStackForTesting, "laid out whole");
			whole = RebLayoutSnapshot(editor);
		}

		GetDisplayBlock(editor).InvalidateMeasure();
		await WindowHelper.WaitForIdle();
		return whole;
	}

	// Math consumes the document's changes without the rich layout seeing them: leaving math, the rich layout starts from
	// the document, not from its paragraphs from before math.
	[TestMethod]
	public async Task When_Document_Leaves_Math_Then_Its_Layout_Is_The_Documents()
	{
		using var _ = Given_TextBox.BlockLength(64);
		try
		{
			var text = Given_TextBox.BlockStackText("short", 2000);
			var editor = await LoadBlockEditor(text);
			editor.Focus(FocusState.Programmatic);
			editor.Document.Selection.SetRange(10, 10);
			editor.Document.Selection.TypeText("typed ");
			await WindowHelper.WaitForIdle();
			Assert.IsNotNull(editor.BlockStackForTesting);

			editor.Document.SetMathMode(RichEditMathMode.MathOnly);
			editor.Document.Selection.TypeText("x^2+1");
			await WindowHelper.WaitForIdle();
			Assert.IsInstanceOfType<MathTextLayoutSource>(GetDisplayBlock(editor).CustomTextLayout, "in math");
			Assert.IsNull(editor.BlockStackForTesting, "the block layout isn't kept while math is shown");
			editor.Document.Selection.TypeText("+y");
			await WindowHelper.WaitForIdle();

			editor.Document.SetMathMode(RichEditMathMode.NoMath);
			editor.Document.SetText(TextSetOptions.None, text);
			await WindowHelper.WaitForIdle();
			editor.Document.GetRange(500, 500).Text = "edited ";
			editor.Document.GetRange(1500, 1500).Text = "\r";
			await WindowHelper.WaitForIdle();

			Assert.IsNotNull(editor.BlockStackForTesting, "laid out in blocks again");
			editor.Document.GetText(TextGetOptions.None, out var documentText);
			Assert.AreEqual(documentText.TrimEnd('\r'), editor.GetRenderedTextForTesting().TrimEnd('\r'), "the layout shows the document");
			var stack = RebLayoutSnapshot(editor);
			Given_TextBox.AssertSameLayout("after math", await WholeLayoutSnapshot(editor), stack);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Math takes each range's colour from the document: the coloured identifiers are drawn in their colours, in their
	// places (the first identifier leftmost, the last rightmost), and the operator between them in the default colour.
	[TestMethod]
	public async Task When_Math_Has_Coloured_Identifiers_Then_Each_Is_Drawn_In_Its_Colour()
	{
		var editor = new RichEditBox { Width = 320, Height = 160, FontSize = 32, IsSpellCheckEnabled = false };
		try
		{
			editor.Document.SetMathMode(RichEditMathMode.MathOnly);
			editor.Document.SetMathML("<math xmlns=\"http://www.w3.org/1998/Math/MathML\"><mi mathcolor=\"#00AA00\">a</mi><mo>+</mo><mi mathcolor=\"#0000FF\">b</mi></math>");
			WindowHelper.WindowContent = editor;
			await WindowHelper.WaitForLoaded(editor);
			await WindowHelper.WaitForIdle();
			Assert.IsInstanceOfType<MathTextLayoutSource>(GetDisplayBlock(editor).CustomTextLayout);

			var glyphs = RebDrawSnapshot(editor, null, (0, 0))
				.Where(e => e.StartsWith("draw glyph", StringComparison.Ordinal))
				.Select(e => e.Split(' '))
				.Select(p => (x: double.Parse(p[3].Split(',')[0], CultureInfo.InvariantCulture), color: p[4]))
				.OrderBy(g => g.x)
				.ToList();
			Assert.HasCount(3, glyphs, string.Join(", ", glyphs));
			Assert.AreEqual("#FF00AA00", glyphs[0].color, "the first identifier");
			Assert.AreEqual("#FF0000FF", glyphs[2].color, "the last identifier");
			Assert.AreNotEqual(glyphs[0].color, glyphs[1].color, "the operator keeps the default colour");
			Assert.AreNotEqual(glyphs[2].color, glyphs[1].color, "the operator keeps the default colour");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A link is the editor's at every size: a Ctrl+click navigates (a click when read-only), a plain click in an
	// editable editor places the caret, in a short document and in a later block of a long one.
	[TestMethod]
	[DataRow(false, false)]
	[DataRow(true, false)]
	[DataRow(false, true)]
	[DataRow(true, true)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
	public async Task When_Link_Is_Clicked_Then_It_Navigates_At_Every_Size(bool large, bool readOnly)
	{
		var launched = new List<Uri>();
		try
		{
			var editor = await LoadBlockEditor(large ? Given_TextBox.BlockStackText("short", 2000) : "see the link here", e =>
			{
				e.LinkLauncherForTesting = uri =>
				{
					launched.Add(uri);
					return Task.FromResult(true);
				};
				e.LinkConfirmationForTesting = _ => Task.FromResult(true);
			});
			var table = editor.BlockStackForTesting?.Table;
			var start = large ? table!.Entries[table.Count - 1].Start + 2 : 8;
			editor.Document.GetRange(start, start + 4).Link = "\"https://contoso.example/\"";
			editor.IsReadOnly = readOnly;
			// Scrolled into view, where the pointer can reach it.
			editor.Document.GetRange(start, start).ScrollIntoView(PointOptions.None);
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			var point = GetTextPoint(editor, start + 1);

			// A plain click: read-only navigates, editable places the caret on the link.
			mouse.MoveTo(point, steps: 1);
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();
			if (readOnly)
			{
				await WindowHelper.WaitFor(() => launched.Count == 1, message: "a click navigates when read-only");
			}
			else
			{
				Assert.HasCount(0, launched, "a plain click doesn't navigate when editable");
				Assert.AreEqual(start + 1, editor.Document.Selection.StartPosition, 1, "the caret on the link");

				// A Ctrl+click navigates.
				mouse.Press(VirtualKeyModifiers.Control);
				mouse.Release(VirtualKeyModifiers.Control);
				await WindowHelper.WaitFor(() => launched.Count == 1, message: "a Ctrl+click navigates");
			}

			Assert.AreEqual("https://contoso.example/", launched[0].OriginalString);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Math consumes the document's changes without the rich layout seeing them. A format change in math, and a deletion
	// the math rejects (it spans two tokens), each leave math with a change of only their range; the rich layout after it
	// must show the document, not its paragraphs from before math. Digits and operators keep their characters in math, so
	// the paragraphs from before math still tile the document and nothing else forces a rebuild.
	[TestMethod]
	[DataRow("format")]
	[DataRow("deletion")]
	public async Task When_A_Partial_Change_Leaves_Math_Then_The_Layout_Shows_The_Document(string change)
	{
		var editor = new RichEditBox { Width = 320, Height = 160, IsSpellCheckEnabled = false };
		try
		{
			editor.Document.SetMathMode(RichEditMathMode.MathOnly);
			editor.Document.SetText(TextSetOptions.None, "12+3\r45=6");
			WindowHelper.WindowContent = editor;
			await WindowHelper.WaitForLoaded(editor);
			editor.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			Assert.IsNotInstanceOfType<MathTextLayoutSource>(GetDisplayBlock(editor).CustomTextLayout, "a rich layout first");

			editor.Document.Selection.SetRange(9, 9);
			editor.Document.Selection.TypeText("7");
			await WindowHelper.WaitForIdle();
			editor.Document.Selection.SetRange(1, 2);
			editor.Document.Selection.TypeText("9");
			await WindowHelper.WaitForIdle();
			Assert.IsInstanceOfType<MathTextLayoutSource>(GetDisplayBlock(editor).CustomTextLayout, "math, its first paragraph edited");

			if (change == "format")
			{
				editor.Document.GetRange(6, 7).CharacterFormat.Bold = FormatEffect.On;
			}
			else
			{
				editor.Document.GetRange(6, 8).Text = "";
			}

			await WindowHelper.WaitForIdle();
			Assert.IsNotInstanceOfType<MathTextLayoutSource>(GetDisplayBlock(editor).CustomTextLayout, $"the {change} leaves math");
			// A math-only document gives its text through a range (GetText takes only RTF for it).
			var documentText = editor.Document.GetRange(0, int.MaxValue).Text;
			Assert.AreEqual(documentText.TrimEnd('\r'), editor.GetRenderedTextForTesting().TrimEnd('\r'), "the layout shows the document");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
