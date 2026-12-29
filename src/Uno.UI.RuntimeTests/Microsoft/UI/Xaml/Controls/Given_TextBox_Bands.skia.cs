#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// The bands of an editor's display block: a long multi-line TextBox (and RichEditBox) laid out by the block stack draws
// in bands of 32 lines, which an edit records again only where it changed something.
[TestClass]
[RunsOnUIThread]
public class Given_TextBox_Bands
{
	private static readonly string[] Latin = "lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor incididunt ut labore et dolore magna aliqua enim ad minim veniam quis nostrud exercitation ullamco laboris nisi aliquip ex ea commodo consequat".Split(' ');

	// Lines of 25 to 45 characters, an empty one every sixth, separated by '\r' as a TextBox keeps them.
	internal static string Lines(int length)
	{
		var lines = new List<string>();
		int total = 0, i = 0, n = 0;
		while (total < length)
		{
			var line = new StringBuilder();
			var target = 25 + (n * 7) % 21;
			while (line.Length < target)
			{
				if (line.Length > 0)
				{
					line.Append(' ');
				}
				line.Append(Latin[(i++ * 7) % Latin.Length]);
			}
			lines.Add(line.ToString());
			total += line.Length + 1;
			n++;
			if (n % 6 == 0)
			{
				lines.Add("");
				total++;
			}
		}
		return string.Join("\r", lines);
	}

	// A tall box at a small font, so that bands 0 to 3 are in view and record in the live tree: a band that misses an
	// invalidation keeps its old recording there, and the comparison sees it.
	private static async Task<(TextBox box, TextBlock block)> LoadBanded(string text, TextWrapping wrapping = TextWrapping.Wrap, FlowDirection flow = FlowDirection.LeftToRight)
	{
		var box = new TextBox { Width = 420, Height = 700, FontSize = 4, AcceptsReturn = true, TextWrapping = wrapping, FlowDirection = flow, IsSpellCheckEnabled = false, Text = text };
		await UITestHelper.Load(box);
		var block = box.TextBoxView!.DisplayBlock;
		Assert.IsInstanceOfType(block.ParsedText, typeof(BlockStackParsedText), "The block stack lays the text out.");
		Assert.IsGreaterThan(3, block.BandCountForTesting, "The display block is banded.");
		return (box, block);
	}

	private delegate void PaintHandler(in Visual.PaintingSession session);

	private sealed class PaintVisual : ContainerVisual
	{
		private readonly PaintHandler _paint;

		public PaintVisual(Compositor compositor, PaintHandler paint) : base(compositor) => _paint = paint;

		internal override void Paint(in PaintingSession session) => _paint(session);

		internal override bool CanPaint() => true;

		internal override bool PaintsWithinOwnSize => true;
	}

	// One recording of the whole layout: the stack's own draw, layer by layer over its blocks, through the block's text
	// view as TextBlock.Draw does.
	internal static Visual OneRecording(TextBlock block)
	{
		// Placed as the block's own visual is (a right-to-left block is mirrored, and its view mirrors the text back).
		return new PaintVisual(block.Visual.Compositor, (in Visual.PaintingSession session) =>
		{
			block.LayoutView.PushContentTransform(session.Session);
			block.DrawText(session, 0, int.MaxValue, TextDrawLayers.All);
			session.Session.Restore();
		})
		{
			TransformMatrix = block.Visual.TransformMatrix,
		};
	}

	private static async Task<byte[]> Render(Visual inTree, Visual visual, Windows.Foundation.Rect window)
	{
		if (visual is PaintVisual)
		{
			visual.Compositor.InvalidateRender(visual);
		}
		var renderer = inTree.CompositionTarget!.Renderer!;
		var (width, height) = ((int)Math.Ceiling(window.Width), (int)Math.Ceiling(window.Height));
		using var texture = renderer.RenderOffscreen(width, height, session =>
		{
			session.Clear(Colors.Transparent);
			session.Translate(-(float)window.X, -(float)window.Y);
			visual.RenderRootVisual(session, offsetOverride: Vector2.Zero);
		});
		var image = await renderer.SnapshotAsync(texture);
		var pixels = new byte[width * height * 4];
		image.CopyPixels(pixels);
		(image as IDisposable)?.Dispose();
		return pixels;
	}

	private static int CountDifferences(byte[] actual, byte[] expected)
	{
		Assert.AreEqual(expected.Length, actual.Length);
		// WebGPU with its batching of same-colour glyphs across atlas pages can put two overlapping glyphs one level apart
		// between two recordings that batch differently.
		var tolerance = RuntimeTestsBackendHelper.CurrentBackend == RuntimeTestBackends.WebGpu ? 1 : 0;
		var differences = 0;
		for (var i = 0; i < actual.Length; i += 4)
		{
			if (Math.Abs(actual[i] - expected[i]) > tolerance
				|| Math.Abs(actual[i + 1] - expected[i + 1]) > tolerance
				|| Math.Abs(actual[i + 2] - expected[i + 2]) > tolerance
				|| Math.Abs(actual[i + 3] - expected[i + 3]) > tolerance)
			{
				differences++;
			}
		}
		return differences;
	}

	// The banded block against one recording of its layout, in windows around the given page lines, after the live frames
	// have recorded what is in view: the pixels that differ.
	internal static async Task<int> Compare(TextBlock block, Visual oneRecording, double width, params int[] aroundLines)
	{
		// The bands are rendered offscreen where the block sits in the window. While a scroll still runs (an edit scrolls
		// the caret into view, animated), they come out placed about 1e-5 px off, enough to move a glyph whose phase lies
		// on the edge between two of WebGPU's snapped phases into the other one; the one recording has no parent to move
		// with. Compared once the scroll has ended.
		if (block.FindFirstAncestor<ScrollContentPresenter>() is { } presenter)
		{
			await WindowHelper.WaitFor(() => !presenter.IsScrollAnimationInProgress, timeoutMS: 3000, message: "the scroll after the edit ends");
		}
		await UITestHelper.WaitForRender(3);
		var differences = 0;
		foreach (var line in aroundLines)
		{
			var text = block.ParsedText;
			var y = text.GetVisualLine(Math.Min(line, text.VisualLineCount - 1)).Bounds.Top + block.Padding.Top;
			var window = new Windows.Foundation.Rect(0, Math.Max(0, y - 60), width, 120);
			oneRecording.Size = new Vector2((float)block.ActualWidth, (float)block.ActualHeight);
			oneRecording.TransformMatrix = block.Visual.TransformMatrix;
			var banded = await Render(block.Visual, block.Visual, window);
			var expected = await Render(block.Visual, oneRecording, window);
			Assert.IsGreaterThan(expected.Length / 4 / 50, CountDifferences(expected, new byte[expected.Length]),
				$"The text is drawn: window {window}, banded {CountDifferences(banded, new byte[banded.Length])} px drawn, line {line} at {text.GetVisualLine(Math.Min(line, text.VisualLineCount - 1)).Bounds}, transform {block.Visual.TransformMatrix}, offset {block.Visual.Offset}.");
			differences += CountDifferences(banded, expected);
		}
		return differences;
	}

	// The Enter key as a keyboard delivers it, with its character.
	private static async Task TypeEnter(TextBox box)
	{
		var length = box.Text.Length;
		box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, VirtualKey.Enter, VirtualKeyModifiers.None, unicodeKey: '\r'));
		box.SafeRaiseEvent(UIElement.KeyUpEvent, new KeyRoutedEventArgs(box, VirtualKey.Enter, VirtualKeyModifiers.None, unicodeKey: '\r'));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(length + 1, box.Text.Length, "Enter typed a line break.");
	}

	// Pastes the text as a user does: from the clipboard, with Ctrl+V.
	private static async Task Paste(TextBox box, string text)
	{
		var package = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
		package.SetText(text);
		global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
		await WindowHelper.WaitForIdle();
		await KeyboardHelper.PressKeySequence("$d$_ctrl#$d$_v#$u$_v#$u$_ctrl", box);
		await WindowHelper.WaitForIdle();
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(TextWrapping.Wrap, FlowDirection.LeftToRight)]
	[DataRow(TextWrapping.NoWrap, FlowDirection.LeftToRight)]
	[DataRow(TextWrapping.Wrap, FlowDirection.RightToLeft)]
	public async Task When_Edited_Then_Bands_Draw_As_One_Recording(TextWrapping wrapping, FlowDirection flow)
	{
		// Blocks of 64 characters, so that many block edges fall inside bands. After each edit the bands in view draw what
		// one recording of the new layout draws, around the band edges at lines 32, 64 and 96; a band that kept a recording
		// it should have dropped shows its old lines there.
		using var blocks = Given_TextBox.BlockLength(64);
		try
		{
			var (box, block) = await LoadBanded(Lines(12000), wrapping, flow);
			var one = OneRecording(block);
			var probes = new[] { 32, 64, 96 };
			var failures = new List<string>();
			async Task Step(string what)
			{
				await WindowHelper.WaitForIdle();
				var differences = await Compare(block, one, box.ActualWidth, probes);
				if (differences != 0)
				{
					failures.Add($"{what}: {differences} px");
				}
			}

			int LineStart(int line) => block.ParsedText.GetVisualLine(line).Start;

			box.Focus(FocusState.Programmatic);
			box.Select(LineStart(30) + 2, LineStart(34) + 3 - (LineStart(30) + 2));
			await Step("a selection across the band edge at line 32");
			box.Select(LineStart(40) + 3, 0);
			await Step("the caret on line 40");
			await KeyboardHelper.InputText("x", box);
			await Step("a character typed on line 40");
			await TypeEnter(box);
			await Step("a line break typed on line 40");
			await KeyboardHelper.Backspace(box);
			await Step("the line break deleted");
			box.Select(LineStart(60), 0);
			await Paste(box, string.Join("\r", Lines(4000).Split('\r').Take(100)));
			await Step("100 lines pasted on line 60");
			var from = LineStart(50);
			box.Select(from, LineStart(70) - from);
			await KeyboardHelper.Delete(box);
			await Step("lines 50 to 70 deleted, across blocks");
			await KeyboardHelper.PressKeySequence("$d$_ctrl#$d$_z#$u$_z#$u$_ctrl", box);
			await Step("the delete undone");

			// Scrolled away (the bands in view now are others), an edit at the top, and back: the bands that were culled when
			// the edit moved them record when they come back into view.
			var scroller = box.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement")!;
			scroller.ChangeView(null, scroller.ScrollableHeight, null, disableAnimation: true);
			await UITestHelper.WaitForRender(3);
			box.Select(LineStart(2), 0);
			await TypeEnter(box);
			await TypeEnter(box);
			await UITestHelper.WaitForRender(3);
			scroller.ChangeView(null, 0, null, disableAnimation: true);
			await Step("two lines added at the top while scrolled away, then scrolled back");

			// Cut below the threshold, the text goes back to one recording, which has to draw what is left of it.
			from = LineStart(60);
			box.Select(from, box.Text.Length - from);
			await KeyboardHelper.Delete(box);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, block.BandCountForTesting, "A text cut to 60 lines isn't banded.");
			if (await Compare(block, one, box.ActualWidth, 32) is > 0 and var unbanded)
			{
				failures.Add($"cut to 60 lines: {unbanded} px");
			}

			Assert.AreEqual(0, failures.Count, string.Join("; ", failures));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A band gets its ink when it first draws, not in the first layout: the bands out of view wait. A band drawn for the
	// first time draws what one recording does, in the frame where it still has its pending box and after it has its ink's.
	[TestMethod]
	[PlatformSensitive]
	public async Task When_Loaded_Then_Only_The_Bands_That_Drew_Have_Their_Ink()
	{
		try
		{
			var (box, block) = await LoadBanded(Lines(40000));
			var host = TextBandHost.Find(block.Visual)!;
			// The load can end before the first frame, which gives the bands in view their ink.
			await UITestHelper.WaitFor(() => host.ExactBandsForTesting > 0, timeoutMS: 5000);
			var count = block.BandCountForTesting;
			var exact = host.ExactBandsForTesting;
			Assert.IsTrue(exact >= 4 && exact <= 8 && count > 20, $"{exact} bands of {count} have their ink after the first layout");

			var one = OneRecording(block);
			var far = (count - 3) * 32 + 16;
			Assert.AreEqual(0, await Compare(block, one, box.ActualWidth, far), "a band drawn for the first time, at its pending box");
			Assert.IsTrue(host.ExactBandsForTesting > exact, "the band that drew has its ink");
			Assert.AreEqual(0, await Compare(block, one, box.ActualWidth, far), "the same band at its ink's box");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A caret moved into a band that hasn't drawn yet still shows after that band's first frame, when the band's box and
	// layers become those of its ink. Each move lands in bands the view hasn't shown.
	[TestMethod]
	[PlatformSensitive]
	public async Task When_Caret_Moves_Into_A_Band_That_Has_Not_Drawn_Then_It_Stays()
	{
		try
		{
			var (box, block) = await LoadBanded(Lines(40000));
			var one = OneRecording(block);
			box.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			var failures = new List<string>();
			foreach (var (name, keys) in new[]
			{
				("Ctrl+End", "$d$_ctrl#$d$_end#$u$_end#$u$_ctrl"),
				("PageUp", "$d$_pageup#$u$_pageup"),
				("PageUp again", "$d$_pageup#$u$_pageup"),
			})
			{
				for (var attempt = 0; ; attempt++)
				{
					await KeyboardHelper.PressKeySequence(keys, box);
					// Compare waits until the scroll the move starts has ended, by when the caret, blinking every half
					// second, may be off: waited for together.
					var presenter = block.FindFirstAncestor<ScrollContentPresenter>();
					await WindowHelper.WaitFor(() => presenter?.IsScrollAnimationInProgress != true && block.RenderCaret is not null, timeoutMS: 4000, message: $"{name}: the scroll ends with the caret showing");
					var line = block.ParsedText.GetLineAt(box.SelectionStart).lineIndex;
					var differences = await Compare(block, one, box.ActualWidth, line);
					// A comparison while the caret blinks off can't see it: move again.
					if (block.RenderCaret is not null)
					{
						if (differences > 0)
						{
							failures.Add($"{name} (line {line}): {differences} px");
						}
						break;
					}
					Assert.IsLessThan(3, attempt, $"{name}: the caret was off at every comparison");
				}
			}
			Assert.AreEqual(0, failures.Count, string.Join("; ", failures));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// An IME composition's underline goes when the composition ends or moves without changing the text (a commit of what
	// was composed, an update that only resolves part of it), in a band that keeps its layout. The caret is hidden so
	// that its blink doesn't record the band again.
	[TestMethod]
	[PlatformSensitive]
	public async Task When_Composition_Changes_Without_The_Text_Then_Its_Underline_Follows()
	{
		var fake = new Given_TextBox.FakeImeTextBoxExtension();
		using var ime = TextBox.SetImeExtensionForTesting(fake);
		var hideCaret = Uno.UI.FeatureConfiguration.TextBox.HideCaret;
		Uno.UI.FeatureConfiguration.TextBox.HideCaret = true;
		try
		{
			var (box, block) = await LoadBanded(Lines(12000));
			var one = OneRecording(block);
			box.Focus(FocusState.Programmatic);
			box.Select(block.ParsedText.GetVisualLine(40).Start + 3, 0);
			await WindowHelper.WaitForIdle();
			var failures = new List<string>();
			async Task Step(string name, Action action)
			{
				action();
				await WindowHelper.WaitForIdle();
				if (await Compare(block, one, box.ActualWidth, 40) is > 0 and var differences)
				{
					failures.Add($"{name}: {differences} px");
				}
			}

			await Step("composing", () => { fake.SimulateCompositionStart(); fake.SimulateCompositionUpdate("nihon"); });
			Assert.IsTrue(box.IsComposing, "composing");
			await Step("part of it resolved, the same text", () => fake.SimulateCompositionUpdate("nihon", resolvedLength: 2));
			await Step("committed as composed", () => fake.SimulateCompositionComplete("nihon"));
			Assert.IsFalse(box.IsComposing, "committed");
			await Step("composing again", () => { fake.SimulateCompositionStart(); fake.SimulateCompositionUpdate("go"); });
			await Step("canceled", () => fake.SimulateCompositionCancel());
			Assert.AreEqual(0, failures.Count, string.Join("; ", failures));
		}
		finally
		{
			Uno.UI.FeatureConfiguration.TextBox.HideCaret = hideCaret;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Spell_Checked_Then_Squiggles_Record_In_Bands()
	{
		// The squiggles record in bands of 32 lines too: a keystroke records the squiggles of the bands in view only, and
		// the bands together draw every squiggle of the text once, those across a band edge included.
		var previous = UnicodeText.SpellCheckingServiceOverrideForTesting;
		UnicodeText.SpellCheckingServiceOverrideForTesting = new Given_TextBox.LetterLSpellChecker();
		using var blocks = Given_TextBox.BlockLength(64);
		try
		{
			var box = new TextBox { Width = 420, Height = 700, FontSize = 4, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, IsSpellCheckEnabled = true, Text = Lines(40000) };
			await UITestHelper.Load(box);
			var view = box.TextBoxView!;
			var text = view.DisplayBlock.ParsedText;
			Assert.IsGreaterThan(10, view.SquiggleBandCountForTesting, "The squiggles are banded.");
			var all = new List<SpellCheckSquiggle>();
			text.AddSpellCheckSquiggles(all, 0, int.MaxValue);
			Assert.IsGreaterThan(100, all.Count, "The text has squiggles.");

			var recorded = new Dictionary<int, int>();
			using var observer = TextBoxView.ObserveSquiggleBandRecordsForTesting((v, firstLine, count) =>
			{
				if (ReferenceEquals(v, view))
				{
					recorded[firstLine] = count;
				}
			});

			box.Focus(FocusState.Programmatic);
			box.Select(text.GetVisualLine(40).Start + 3, 0);
			await UITestHelper.WaitForRender(3);
			recorded.Clear();
			await KeyboardHelper.InputText("x", box);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(3);
			var keystroke = recorded.Values.Sum();
			Assert.IsTrue(recorded.Count is >= 1 and <= 6, $"A keystroke records the squiggle bands in view: lines {string.Join(", ", recorded.Keys.OrderBy(k => k))}.");
			Assert.IsLessThan(all.Count / 4, keystroke, $"A keystroke records {keystroke} of the text's {all.Count} squiggles.");

			// Scrolled through from top to bottom, every band the keystroke left stale records as it comes into view: with the
			// bands in view, each band once, and together they draw each squiggle of the new text once.
			text = view.DisplayBlock.ParsedText;
			all.Clear();
			text.AddSpellCheckSquiggles(all, 0, int.MaxValue);
			var scroller = box.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement")!;
			for (var y = 0d; y <= scroller.ScrollableHeight + scroller.ViewportHeight; y += scroller.ViewportHeight / 2)
			{
				scroller.ChangeView(null, y, null, disableAnimation: true);
				await UITestHelper.WaitForRender(2);
			}
			Assert.AreEqual(view.SquiggleBandCountForTesting, recorded.Count, "Every squiggle band recorded.");
			Assert.AreEqual(all.Count, recorded.Values.Sum(), "The bands draw the text's squiggles once each.");
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = previous;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Edited_Then_Only_The_Bands_It_Changed_Record()
	{
		// What an edit, a caret move and a selection step record in the next frames, with bands 0 to 3 in view.
		using var blocks = Given_TextBox.BlockLength(64);
		try
		{
			var (box, block) = await LoadBanded(Lines(40000));
			var bands = TextBandHost.Find(block.Visual)!;
			var records = new List<(int band, TextDrawLayers layer)>();
			bands.RecordsForTesting = records;
			int LineStart(int line) => block.ParsedText.GetVisualLine(line).Start;
			box.Focus(FocusState.Programmatic);
			var at = LineStart(40) + 3;
			box.Select(at, 0);
			await UITestHelper.WaitForRender(3);

			var last = "";
			async Task<int[]> Recorded(Func<Task> change)
			{
				records.Clear();
				await change();
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender(3);
				last = $"records {string.Join(" ", records.Select(r => $"{r.band}:{r.layer}"))}; last update {bands.LastUpdateForTesting}";
				return records.Select(r => r.band).Distinct().OrderBy(b => b).ToArray();
			}

			var typed = await Recorded(() => KeyboardHelper.InputText("x", box));
			CollectionAssert.AreEqual(new[] { 1 }, typed, $"A character typed on line 40 records its band: {last}.");
			Assert.AreEqual(1, bands.LastUpdateForTesting.computed, "Bands whose content was computed again.");

			var lineBreak = await Recorded(() => TypeEnter(box));
			Assert.AreEqual((1, block.BandCountForTesting - 1), (bands.LastUpdateForTesting.firstStale, bands.LastUpdateForTesting.lastStale), $"A line break makes every band from its own on stale: {last}.");
			Assert.IsTrue(lineBreak.All(b => b >= 1 && b <= 4), $"A line break records only bands in view, from its own on: {last}.");

			var caret = await Recorded(() => KeyboardHelper.Down(box));
			Assert.IsTrue(caret.Length is >= 1 and <= 2, $"A caret move records one or two bands: {last}.");

			var selection = await Recorded(() => KeyboardHelper.PressKeySequence("$d$_shift#$d$_right#$u$_right#$u$_shift", box));
			Assert.IsTrue(selection.Length is >= 1 and <= 2, $"A selection step records one or two bands: {last}.");

			// Scrolling within bands that have recordings records nothing.
			var scroller = box.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement")!;
			await Recorded(() =>
			{
				scroller.ChangeView(null, 20, null, disableAnimation: true);
				return Task.CompletedTask;
			});
			var back = await Recorded(() =>
			{
				scroller.ChangeView(null, 0, null, disableAnimation: true);
				return Task.CompletedTask;
			});
			Assert.AreEqual(0, back.Length, $"Scrolling back over recorded bands records nothing: {last}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
