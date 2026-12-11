#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// Input that crosses block edges (injected pointers, an IME composition, a touch gripper) does in a box laid out per
	// block what it does in one laid out whole, step by step.
	public partial class Given_TextBox
	{
		// Runs a scenario on a stacked box, then on a whole one (kept whole throughout), with the stacked box's blocks to aim
		// at, and compares what each step recorded.
		private static async Task AssertInputAsInWholeText(string text, Action<TextBox>? configure, Func<TextBox, BlockTable, Task<List<string>>> scenario)
		{
			var stackBox = await LoadMultiline(text, whole: false, configure: configure);
			var table = ((TextBoxBlockFeed)stackBox.TextBoxView!.DisplayBlock.CustomTextLayout!).Stack.Table;
			Assert.IsTrue(table.Count > 3, "the text spans several blocks");
			var stack = await scenario(stackBox, table);
			Assert.IsInstanceOfType<TextBoxBlockFeed>(stackBox.TextBoxView!.DisplayBlock.CustomTextLayout, "the stack still lays the text out");

			List<string> whole;
			using (TextBoxView.DisableBlockStackForTesting())
			{
				var wholeBox = await LoadMultiline(text, whole: true, configure: configure);
				whole = await scenario(wholeBox, table);
				Assert.IsNull(wholeBox.TextBoxView!.DisplayBlock.CustomTextLayout, "the whole layout still lays the text out");
			}

			var differences = whole.Count == stack.Count
				? Enumerable.Range(0, whole.Count).Where(i => !SameUpToRounding(whole[i], stack[i], DrawTolerance)).Select(i => $"whole [{whole[i]}]\n  stack [{stack[i]}]").ToList()
				: [$"whole {whole.Count} steps, stack {stack.Count}"];
			Assert.AreEqual(0, differences.Count, string.Join("\n", differences.Take(10)));
		}

		// A point in the window, from one in the display block, at the middle of the line of an index.
		private static Point AtIndex(TextBox box, int index, double? x = null)
		{
			var block = box.TextBoxView!.DisplayBlock;
			var rect = block.ParsedText.GetRectForIndex(index);
			return x is { } elementX
				? block.TransformToVisual(null).TransformPoint(new Point(elementX, rect.Y + rect.Height / 2))
				: TextPhysical.Point(block, new Point(rect.X + 1, rect.Y + rect.Height / 2));
		}

		private static string Selection(TextBox box) => $"{box.SelectionStart}+{box.SelectionLength}{(box.IsBackwardSelection ? " back" : "")}";

		// A mouse drag from block 1's last line into block 3, then below the text and left of it, where the whole layout
		// selects to the text's start.
		[TestMethod]
		[DataRow(TextAlignment.Left)]
		[DataRow(TextAlignment.Center)]
		public async Task When_Mouse_Drags_Across_Block_Edges_Then_Selection_Is_As_In_Whole_Text(TextAlignment alignment)
		{
			using var _ = BlockLength(32);
			using var __ = new TextBoxFeatureConfigDisposable();
			try
			{
				await WaitForBlockStackFonts(BlockStackText("mixed", 400));
				await AssertInputAsInWholeText(BlockStackText("mixed", 400), b => b.TextAlignment = alignment, async (box, table) =>
				{
					var log = new List<string>();
					box.Focus(FocusState.Programmatic);
					await WindowHelper.WaitForIdle();
					var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
					using var mouse = injector.GetMouse();
					var block = box.TextBoxView!.DisplayBlock;

					mouse.MoveTo(AtIndex(box, table.Entries[1].End - 2));
					await WindowHelper.WaitForIdle();
					mouse.Press();
					await WindowHelper.WaitForIdle();
					log.Add("press " + Selection(box));

					var middle = table.Entries[3];
					mouse.MoveTo(AtIndex(box, middle.Start + middle.Length / 2), steps: 4);
					await WindowHelper.WaitForIdle();
					log.Add("block 3 " + Selection(box));

					mouse.MoveTo(block.TransformToVisual(null).TransformPoint(new Point(-5, block.ActualHeight + 10)), steps: 4);
					await WindowHelper.WaitForIdle();
					log.Add("below and left " + Selection(box));

					mouse.Release();
					await WindowHelper.WaitForIdle();
					log.Add("release " + Selection(box));
					return log;
				});
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A double-click on block 2's first word, held and dragged back into block 1: the selection grows by words, through
		// the word lookups at the block edge.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)] // As When_Chunk_DoubleTapHeld: flaky on Skia WASM #9080
		public async Task When_Word_Selection_Dragged_Back_Across_Block_Edge_Then_Selection_Is_As_In_Whole_Text()
		{
			using var _ = BlockLength(32);
			using var __ = new TextBoxFeatureConfigDisposable();
			try
			{
				await AssertInputAsInWholeText(BlockStackText("short", 400), null, async (box, table) =>
				{
					var log = new List<string>();
					box.Focus(FocusState.Programmatic);
					await WindowHelper.WaitForIdle();
					var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
					using var mouse = injector.GetMouse();
					var start = table.Entries[2].Start;
					var firstWord = box.TextBoxView!.DisplayBlock.ParsedText.GetWordAt(start, true);

					mouse.MoveTo(AtIndex(box, start + 1));
					await WindowHelper.WaitForIdle();
					mouse.Press();
					mouse.Release();
					mouse.Press();
					await WindowHelper.WaitFor(() => box.SelectionLength > 0, message: "the double-click selects a word");
					log.Add("word " + Selection(box) + $" (block 2's first word {firstWord})");

					mouse.MoveTo(AtIndex(box, table.Entries[1].End - 8), steps: 4);
					await WindowHelper.WaitForIdle();
					log.Add("into block 1 " + Selection(box));

					mouse.Release();
					await WindowHelper.WaitForIdle();
					log.Add("release " + Selection(box));
					return log;
				});
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// An IME composition that starts four characters before a block's end and grows to nine: its underline, the
		// candidate window's rectangle while composing, and the layout after the commit.
		[TestMethod]
		public async Task When_Ime_Composes_At_Block_Edge_Then_Underline_Candidate_Window_And_Layout_Are_As_In_Whole_Text()
		{
			using var _ = BlockLength(64);
			using var __ = new TextBoxFeatureConfigDisposable();
			var ime = new FakeImeTextBoxExtension();
			using var imeOverride = TextBox.SetImeExtensionForTesting(ime);
			try
			{
				await AssertInputAsInWholeText(BlockStackText("short", 2000), null, async (box, table) =>
				{
					var log = new List<string>();
					box.Focus(FocusState.Programmatic);
					await WindowHelper.WaitForIdle();
					box.Select(table.Entries[2].Start - 4, 0);
					await WindowHelper.WaitForIdle();

					ime.SimulateCompositionStart();
					ime.SimulateCompositionUpdate("abc");
					await WindowHelper.WaitForIdle();
					ime.SimulateCompositionUpdate("abcdefghi");
					await WindowHelper.WaitForIdle();
					Assert.IsTrue(box.IsComposing, "composing");
					var host = (IImeSessionHost)box.Core;
					Assert.IsTrue(host.TryGetCandidateWindowRect(out var candidate), "a candidate window rectangle");
					log.Add("candidate " + R(candidate));
					log.Add("text " + box.Text.Length + " selection " + Selection(box));
					log.AddRange(RecordBlockDraw(box.TextBoxView!.DisplayBlock));

					ime.SimulateCompositionComplete("ABCDEFGHI");
					await WindowHelper.WaitForIdle();
					Assert.IsFalse(box.IsComposing, "committed");
					log.Add("committed " + box.Text.Substring(table.Entries[2].Start - 6, 14).Replace("\r", "\\r") + " selection " + Selection(box));
					log.AddRange(LayoutSnapshot(box));
					return log;
				});
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A touch gripper dragged from block 1's last line into block 2's first, in aligned text: the selection as the drag
		// goes, and the loupe's copy of the text, which takes its alignment and width from the layout.
		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop)] // The iOS convention's loupe, drawn by Uno where the host has none
		[DataRow(TextAlignment.Right)]
		[DataRow(TextAlignment.Center)]
		public async Task When_Gripper_Dragged_Across_Block_Edge_Then_Selection_And_Loupe_Are_As_In_Whole_Text(TextAlignment alignment)
		{
			using var _ = BlockLength(64);
			try
			{
				await AssertInputAsInWholeText(BlockStackText("short", 2000), b => (b.TextAlignment, b.TouchSelectionConvention) = (alignment, TextBoxCore.TouchTextSelectionConvention.iOS), async (box, table) =>
				{
					var log = new List<string>();
					var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
					using var finger = injector.GetFinger();
					var lastWord = table.Entries[1].End - 4;

					// Double-tap a word on block 1's last line, then wait for the end gripper to be placed.
					var wordPoint = AtIndex(box, lastWord);
					finger.Press(wordPoint);
					finger.Release();
					finger.Press(wordPoint);
					finger.Release();
					await WindowHelper.WaitFor(() => box.CaretMode == TextBoxCore.CaretDisplayMode.CaretWithThumbsBothEndsShowing, message: "the double-tap selects a word and shows both thumbs");
					await WindowHelper.WaitFor(() => box.VisibleGrippersForTesting is { } g && g.end.GetAbsoluteBoundsRect().Width > 0, timeoutMS: 3000, message: "the end gripper is placed");
					log.Add("word " + Selection(box));

					var gripper = box.VisibleGrippersForTesting!.Value.end.GetAbsoluteBoundsRect().GetCenter();
					var from = AtIndex(box, box.SelectionStart + box.SelectionLength);
					var to = AtIndex(box, table.Entries[2].Start + 6);
					finger.Press(gripper);
					finger.MoveBy(to.X - from.X, to.Y - from.Y, stepOffsetInMilliseconds: 50);
					await WindowHelper.WaitFor(() => box.Core.IsManagedLoupeShowing, message: "the loupe shows while the gripper is dragged");
					var loupe = box.Core.ManagedLoupeTextForTesting!;
					log.Add("dragged " + Selection(box) + FormattableString.Invariant($" loupe {loupe.TextAlignment} {loupe.Width:R}"));

					finger.Release();
					await WindowHelper.WaitForIdle();
					log.Add("release " + Selection(box));
					return log;
				});
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// What the display block draws as the TextBox draws it: its highlighters with the selection, and the composition.
		private static List<string> RecordBlockDraw(TextBlock block)
		{
			var recorder = new DrawRecorder();
			var visual = new CallbackVisual(block.Visual.Compositor, (in Microsoft.UI.Composition.Visual.PaintingSession session) => block.Draw(in session));
			visual.Size = new Vector2(1000, 100_000);
			visual.RenderRootVisual(recorder, offsetOverride: Vector2.Zero);
			Assert.IsTrue(recorder.GlyphCount > 0, "the layout drew its glyphs");
			return recorder.Entries.OrderBy(e => e, StringComparer.Ordinal).ToList();
		}
	}
}
