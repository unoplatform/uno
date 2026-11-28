#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Uno.UI.Tests.Text
{
	[UITestClass]
	public class Given_BlockStack
	{
		private const double LineHeight = 10;

		// A feed over a string whose paragraphs end after '\r'; each block's layout is a stand-in with a line per paragraph.
		private sealed class StringFeed : IBlockFeed
		{
			public string Text = "";
			public Func<int, int, IParsedText>? OnLayOut;
			public Func<int, int>? OnNextParagraphEnd;
			public readonly List<(int start, int length)> LaidOut = new();

			public int NextParagraphEnd(int index)
			{
				if (OnNextParagraphEnd is { } next)
				{
					return next(index);
				}

				if (index >= Text.Length)
				{
					return Text.Length;
				}

				var found = Text.IndexOf('\r', Math.Max(0, index));
				return found < 0 ? Text.Length : found + 1;
			}

			public IParsedText LayOutBlock(int start, int length, in BlockLayoutRequest request, out Size size)
			{
				LaidOut.Add((start, length));
				var layout = OnLayOut?.Invoke(start, length) ?? new FakeLayout(Text.Substring(start, length));
				size = new Size(100, layout.VisualLineCount * LineHeight);
				return layout;
			}
		}

		private sealed class FakeLayout : IParsedText
		{
			private readonly string _text;

			public FakeLayout(string text) => _text = text;

			public string Text => _text;

			public int VisualLineCount => Math.Max(1, _text.Count(c => c == '\r') + (_text.EndsWith('\r') ? 0 : 1));

			public bool IsBaseDirectionRightToLeft => false;

			public float FirstLineBaseline => 8;

			public bool HasSpellCheckSquiggles => false;

			public void AddSpellCheckSquiggles(List<SpellCheckSquiggle> squiggles, int firstLine, int lineCount) { }

			public void Draw(UIElement owner, in Visual.PaintingSession session, (int index, CompositionBrush brush, float thickness)? caret, IEnumerable<TextHighlighter> highlighters, (int startIndex, int length)? compositionRange, int firstLine = 0, int lineCount = int.MaxValue) { }

			public Rect GetRectForIndex(int adjustedIndex) => new(adjustedIndex, LineOf(adjustedIndex) * LineHeight, 1, LineHeight);

			public TextGeometryPositionInfo GetGeometryPosition(int adjustedIndex) => new(GetRectForIndex(adjustedIndex), GetRectForIndex(adjustedIndex), default);

			public double GetBaselineForIndex(int adjustedIndex) => LineOf(adjustedIndex) * LineHeight + 8;

			public TextVisualLineInfo GetVisualLine(int lineIndex) => new(0, 0, lineIndex, new Rect(0, lineIndex * LineHeight, 100, LineHeight), lineIndex * LineHeight + 8, lineIndex == 0, lineIndex == VisualLineCount - 1);

			public int GetIndexAt(Point p, bool ignoreEndingNewLine, bool extendedSelection) => 0;

			public Hyperlink GetHyperlinkAt(Point point) => null!;

			public (int start, int length) GetWordAt(int index, bool right) => (index, 0);

			public (int start, int length, bool firstLine, bool lastLine, int lineIndex) GetLineAt(int index) => (0, 0, true, true, LineOf(index));

			private int LineOf(int index) => _text.AsSpan(0, Math.Min(index, _text.Length)).Count('\r');
		}

		private sealed class NullListener : UnicodeText.IFontCacheUpdateListener
		{
			public void Invalidate() { }
		}

		private static readonly NullListener _listener = new();

		private static string Paragraphs(int count, int length) => string.Concat(Enumerable.Range(0, count).Select(i => new string((char)('a' + i % 26), length - 1) + "\r"));

		private static IDisposable MinBlock(int length)
		{
			var previous = BlockStack.MinBlockLength;
			BlockStack.MinBlockLength = length;
			return Uno.Disposables.Disposable.Create(() => BlockStack.MinBlockLength = previous);
		}

		private static (BlockStack stack, StringFeed feed) Create(string text)
		{
			var feed = new StringFeed { Text = text };
			var stack = new BlockStack(feed);
			stack.Reset(text.Length);
			stack.Layout(100, "key", null, _listener, out _);
			return (stack, feed);
		}

		private static void Edit(BlockStack stack, StringFeed feed, int start, int oldEnd, string inserted)
		{
			feed.Text = feed.Text[..start] + inserted + feed.Text[oldEnd..];
			stack.Replace(start, oldEnd, start + inserted.Length);
		}

		// The table's blocks: whole paragraphs, laid out, starting where the one before ends, tops summed.
		private static void AssertConsistent(BlockStack stack, string text)
		{
			var table = stack.Table;
			Assert.AreEqual(text.Length, table.TextLength);
			var start = 0;
			double top = 0;
			for (var i = 0; i < table.Count; i++)
			{
				var entry = table.Entries[i];
				Assert.AreEqual(start, entry.Start, $"block {i}'s start");
				Assert.IsNotNull(entry.Block, $"block {i} laid out");
				Assert.AreEqual(top, entry.Top, $"block {i}'s top");
				Assert.IsTrue(entry.End == text.Length || text[entry.End - 1] == '\r', $"block {i} ends at a paragraph end");
				start = entry.End;
				top += entry.Block!.Size.Height;
			}

			Assert.AreEqual(text.Length, start);
		}

		[TestMethod]
		public void When_Text_Split_Then_Blocks_Are_Whole_Paragraphs_Of_At_Least_The_Minimum()
		{
			using var minBlock = MinBlock(64);
			var text = Paragraphs(40, 20);
			var (stack, _) = Create(text);

			AssertConsistent(stack, text);
			for (var i = 0; i < stack.Table.Count - 1; i++)
			{
				Assert.IsTrue(stack.Table.Entries[i].Length >= 64, $"block {i} is {stack.Table.Entries[i].Length} characters");
			}
		}

		[TestMethod]
		public void When_Character_Typed_Then_Only_Its_Block_Is_Laid_Out()
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(40, 20));
			var count = stack.Table.Count;
			feed.LaidOut.Clear();

			Edit(stack, feed, 300, 300, "x");
			stack.Layout(100, "key", null, _listener, out _);

			Assert.AreEqual(1, feed.LaidOut.Count);
			Assert.AreEqual(count, stack.Table.Count);
			AssertConsistent(stack, feed.Text);
		}

		[TestMethod]
		public void When_Line_Break_Removed_At_Block_End_Then_Next_Block_Joins()
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(40, 20));
			var edge = stack.Table.Entries[1].End;

			Edit(stack, feed, edge - 1, edge, "");
			stack.Layout(100, "key", null, _listener, out _);

			AssertConsistent(stack, feed.Text);
		}

		[TestMethod]
		public void When_Two_Edits_Before_A_Layout_Then_Table_Equals_A_Fresh_One()
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(40, 20));

			Edit(stack, feed, 500, 500, "first\r");
			Edit(stack, feed, 100, 130, "second");
			stack.Layout(100, "key", null, _listener, out _);

			AssertConsistent(stack, feed.Text);
			var (fresh, _) = Create(feed.Text);
			Assert.AreEqual(fresh.Table.TextLength, stack.Table.TextLength);
		}

		// Edits that overlap: the second ends inside the text the first inserted, or starts inside what the first deleted.
		[TestMethod]
		[DataRow(1, 1, "XYZ", 2, 3, "Q")]
		[DataRow(0, 0, "XX", 1, 1, "Q")]
		[DataRow(100, 140, "", 90, 110, "inserted\r")]
		[DataRow(100, 100, "abc\rdef\r", 103, 108, "")]
		[DataRow(100, 120, "x\r", 50, 102, "")]
		public void When_Overlapping_Edits_Before_A_Layout_Then_Table_Equals_The_Text(int start1, int oldEnd1, string inserted1, int start2, int oldEnd2, string inserted2)
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(40, 20));

			Edit(stack, feed, start1, oldEnd1, inserted1);
			Edit(stack, feed, start2, oldEnd2, inserted2);
			stack.Layout(100, "key", null, _listener, out _);

			AssertConsistent(stack, feed.Text);
			AssertBlocksHold(stack, feed.Text);
		}

		// A layout that throws leaves its edit queued, so the next edits compose onto it.
		[TestMethod]
		public void When_Feed_Throws_Then_Overlapping_Edits_Still_Give_The_Text()
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(40, 20));

			Edit(stack, feed, 300, 300, "XYZ\r");
			feed.OnLayOut = (_, _) => throw new InvalidOperationException("feed failure");
			Assert.ThrowsExactly<InvalidOperationException>(() => stack.Layout(100, "key", null, _listener, out _));
			feed.OnLayOut = null;
			Edit(stack, feed, 301, 302, "QQ");
			Edit(stack, feed, 298, 303, "");
			stack.Layout(100, "key", null, _listener, out _);

			AssertConsistent(stack, feed.Text);
			AssertBlocksHold(stack, feed.Text);
		}

		// Seeded: random edits queued without a layout in between compose into one range that turns the text laid out last
		// into the current one.
		[TestMethod]
		public void When_Random_Edits_Queued_Then_Queued_Range_Turns_Old_Text_Into_New()
		{
			var random = new Random(26782);
			const string Alphabet = "ab\r";
			for (var round = 0; round < 4000; round++)
			{
				var old = new string(Enumerable.Range(0, random.Next(0, 12)).Select(_ => Alphabet[random.Next(Alphabet.Length)]).ToArray());
				var (stack, feed) = Create(old);
				var edits = random.Next(2, 5);
				var log = new List<string>();
				for (var e = 0; e < edits; e++)
				{
					var start = random.Next(0, feed.Text.Length + 1);
					var oldEnd = random.Next(start, feed.Text.Length + 1);
					var inserted = new string(Enumerable.Range(0, random.Next(0, 4)).Select(_ => Alphabet[random.Next(Alphabet.Length)]).ToArray());
					log.Add($"({start},{oldEnd},\"{inserted}\")");
					Edit(stack, feed, start, oldEnd, inserted);
				}

				var (qStart, qOldEnd, qNewEnd) = stack.QueuedEditForTesting!.Value;
				var text = feed.Text;
				var ok = qStart >= 0 && qStart <= qOldEnd && qOldEnd <= old.Length && qStart <= qNewEnd && qNewEnd <= text.Length
					&& old.Length - qOldEnd == text.Length - qNewEnd
					&& old[..qStart] == text[..qStart]
					&& old[qOldEnd..] == text[qNewEnd..];
				Assert.IsTrue(ok, $"round {round}: \"{old}\" through {string.Join(" ", log)} is \"{text}\", queued ({qStart},{qOldEnd},{qNewEnd})");
			}
		}

		// Each block's layout holds the block's own text.
		private static void AssertBlocksHold(BlockStack stack, string text)
		{
			var table = stack.Table;
			for (var i = 0; i < table.Count; i++)
			{
				var entry = table.Entries[i];
				Assert.AreEqual(text.Substring(entry.Start, entry.Length), ((FakeLayout)entry.Block!.Layout).Text, $"block {i}'s text");
			}
		}

		[TestMethod]
		public void When_Region_Small_After_Deletion_Then_It_Joins_A_Neighbour()
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(40, 20));
			var block = stack.Table.Entries[2];

			// Leave the block a single short paragraph.
			Edit(stack, feed, block.Start, block.End - 5, "");
			stack.Layout(100, "key", null, _listener, out _);

			AssertConsistent(stack, feed.Text);
			for (var i = 0; i < stack.Table.Count - 1; i++)
			{
				Assert.IsTrue(stack.Table.Entries[i].Length >= 32, $"block {i} is {stack.Table.Entries[i].Length} characters");
			}
		}

		[TestMethod]
		public void When_Text_Emptied_Then_One_Empty_Block()
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(10, 20));

			Edit(stack, feed, 0, feed.Text.Length, "");
			stack.Layout(100, "key", null, _listener, out _);

			Assert.AreEqual(1, stack.Table.Count);
			Assert.AreEqual(0, stack.Table.Entries[0].Length);
		}

		[TestMethod]
		public void When_Key_Changes_Then_Every_Block_Is_Laid_Out_Again()
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(40, 20));
			feed.LaidOut.Clear();

			stack.Layout(100, "other key", null, _listener, out _);

			Assert.AreEqual(stack.Table.Count, feed.LaidOut.Count);
		}

		// The reader rule: a published view never changes, so a reader holding one keeps its geometry whatever happens next.
		[TestMethod]
		public void When_Feed_Throws_Then_Previous_View_Still_Answers()
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(40, 20));
			var view = stack.Layout(100, "key", null, _listener, out _);
			var table = stack.Table;
			var rect = view.GetRectForIndex(700);

			Edit(stack, feed, 300, 300, "x\r");
			feed.OnLayOut = (_, _) => throw new InvalidOperationException("feed failure");
			Assert.ThrowsExactly<InvalidOperationException>(() => stack.Layout(100, "key", null, _listener, out _));

			Assert.AreSame(table, stack.Table, "the published table is untouched");
			Assert.AreEqual(rect, view.GetRectForIndex(700));

			// The edit stays reported: the next layout applies it.
			feed.OnLayOut = null;
			stack.Layout(100, "key", null, _listener, out _);
			AssertConsistent(stack, feed.Text);
		}

		[TestMethod]
		public void When_Font_Loads_Then_Previous_View_Still_Answers()
		{
			using var minBlock = MinBlock(64);
			var (stack, feed) = Create(Paragraphs(40, 20));
			var view = stack.Layout(100, "key", null, _listener, out _);
			var rect = view.GetRectForIndex(700);
			var generation = stack.FontGeneration;

			stack.Invalidate();

			Assert.AreEqual(generation + 1, stack.FontGeneration);
			Assert.AreEqual(rect, view.GetRectForIndex(700));
			Assert.AreEqual(20, view.GetVisualLine(20).LineIndex);
		}

		[TestMethod]
		public void When_Layout_Reentered_From_Feed_Then_Throws()
		{
			using var minBlock = MinBlock(64);
			var feed = new StringFeed { Text = Paragraphs(10, 20) };
			var stack = new BlockStack(feed);
			feed.OnLayOut = (start, length) =>
			{
				stack.Layout(100, "key", null, _listener, out _);
				return new FakeLayout(feed.Text.Substring(start, length));
			};
			stack.Reset(feed.Text.Length);

			Assert.ThrowsExactly<InvalidOperationException>(() => stack.Layout(100, "key", null, _listener, out _));
		}

		[TestMethod]
		public void When_Feed_Paragraph_End_Does_Not_Advance_Then_Throws()
		{
			var feed = new StringFeed { Text = Paragraphs(10, 20), OnNextParagraphEnd = index => index };
			var stack = new BlockStack(feed);
			stack.Reset(feed.Text.Length);

			Assert.ThrowsExactly<InvalidOperationException>(() => stack.Layout(100, "key", null, _listener, out _));
		}

		[TestMethod]
		[DataRow(0, 0, 1)]
		[DataRow(255, 255, 1)]
		[DataRow(256, 256, 1)]
		[DataRow(257, 260, 0)]
		[DataRow(511, 513, 3)]
		[DataRow(767, 767, 1)]
		[DataRow(1000, 1023, 5)]
		public void When_Edit_Found_At_Chunk_Edges_Then_Range_Is_Exact(int start, int oldEnd, int inserted)
		{
			var old = new string('a', 512) + new string('b', 512);
			var newText = old[..start] + new string('z', inserted) + old[oldEnd..];
			var (s, o, n) = TextBoxBlockFeed.FindEdit(old, newText);

			Assert.AreEqual(newText, old[..s] + newText[s..n] + old[o..], "the range reproduces the edit");
			// Inside a run of equal characters the position is ambiguous; the size never is.
			Assert.AreEqual((oldEnd - start, inserted), (o - s, n - s), $"({s}, {o}, {n})");
		}
	}
}
