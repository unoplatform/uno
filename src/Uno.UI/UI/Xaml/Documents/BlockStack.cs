#nullable enable

using System;
using System.Collections.Generic;
using Uno.Disposables;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Documents;

/// <summary>
/// What a <see cref="BlockStack"/> needs from the control it lays out for: where its paragraphs end, and one block's layout.
/// </summary>
/// <remarks>
/// The contract: <see cref="NextParagraphEnd"/> returns a position greater than its argument and no greater than the text's
/// length for every position below that length, and the feed answers from the text after every edit it has reported
/// (<see cref="BlockStack.Reset"/>, <see cref="BlockStack.Replace"/>) whenever the stack calls it, which it does only from
/// <see cref="BlockStack.Layout"/>.
/// </remarks>
internal interface IBlockFeed
{
	/// <summary>The end of the paragraph holding <paramref name="index"/>: past its line break, or the text's length.</summary>
	int NextParagraphEnd(int index);

	/// <summary>Lays out the text [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>) as one block.</summary>
	IParsedText LayOutBlock(int start, int length, in BlockLayoutRequest request, out Size size);
}

/// <summary>
/// The inputs of a block's layout that the stack decides. Block 0 resolves the alignment (when it is detected from the
/// content) and the base direction, and every later block takes both, as one layout of the whole text would; only the
/// last block shows the line after a final line break.
/// </summary>
internal readonly record struct BlockLayoutRequest(
	double Width,
	TextAlignment? Alignment,
	bool? BaseRightToLeft,
	bool IsLast,
	UnicodeText.IFontCacheUpdateListener FontListener);

/// <summary>
/// A text laid out as an ordered table of blocks: one or more whole paragraphs each, of at least
/// <see cref="MinBlockLength"/> characters where the text allows, each with its own layout, and with running sums of their
/// starts, tops and first lines. An edit lays out again only the blocks it touched; the others move.
/// </summary>
/// <remarks>
/// A view of the layout (<see cref="BlockStackParsedText"/>) is a snapshot of one published table, so it answers with the
/// geometry it was made from until it is dropped: an edit is applied, and blocks are laid out, into a new table that
/// <see cref="Layout"/> publishes when it is complete, and an invalidation only advances a generation that the next
/// layout's key carries.
/// </remarks>
internal sealed class BlockStack : UnicodeText.IFontCacheUpdateListener
{
	/// <summary>The smallest block, in characters, where the text's paragraphs allow it (an internal knob for tests).</summary>
	internal static int MinBlockLength { get; set; } = 1024;

	private static Action<BlockStack, LayoutReportForTesting>? _layoutObserverForTesting;

	/// <summary>What a layout did: the blocks it laid out, and the bytes it allocated (tests).</summary>
	internal readonly record struct LayoutReportForTesting(int BlocksLaidOut, long AllocatedBytes);

	/// <summary>Calls <paramref name="onLayout"/> after every layout of any stack, until the returned disposable restores the previous observer.</summary>
	internal static IDisposable ObserveLayoutsForTesting(Action<BlockStack, LayoutReportForTesting> onLayout)
	{
		var previous = _layoutObserverForTesting;
		_layoutObserverForTesting = onLayout;
		return Disposable.Create(() => _layoutObserverForTesting = previous);
	}

	private readonly IBlockFeed _feed;
	private BlockTable _table = BlockTable.Empty;
	private BlockStackParsedText? _view;
	private UnicodeText.IFontCacheUpdateListener? _outerListener;
	private object? _key;
	private int _fontGeneration;
	private bool _inLayout;

	// The edit reported since the last layout, in the old text's coordinates [Start, OldEnd) and the new text's
	// [Start, NewEnd); a reset replaces everything.
	private bool _hasEdit;
	private bool _reset;
	private int _editStart, _editOldEnd, _editNewEnd;

	internal BlockStack(IBlockFeed feed) => _feed = feed;

	/// <summary>Advances with every fallback font that loads; a feed puts it in its key.</summary>
	internal int FontGeneration => _fontGeneration;

	/// <summary>The published table (tests).</summary>
	internal BlockTable Table => _table;

	/// <summary>Called when a fallback font loads: the next layout lays out every block again, through the key.</summary>
	public void Invalidate()
	{
		_fontGeneration++;
		_outerListener?.Invalidate();
	}

	/// <summary>The whole text is new, <paramref name="length"/> characters long.</summary>
	internal void Reset(int length)
	{
		_reset = true;
		_hasEdit = true;
		(_editStart, _editOldEnd, _editNewEnd) = (0, _table.TextLength, length);
	}

	/// <summary>The edit queued for the next layout, as one range of the text laid out last: null if none is.</summary>
	internal (int start, int oldEnd, int newEnd)? QueuedEditForTesting => _hasEdit ? (_editStart, _editOldEnd, _editNewEnd) : null;

	/// <summary>The text [<paramref name="start"/>, <paramref name="oldEnd"/>) is now [<paramref name="start"/>, <paramref name="newEnd"/>).</summary>
	internal void Replace(int start, int oldEnd, int newEnd)
	{
		if (!_hasEdit)
		{
			(_hasEdit, _editStart, _editOldEnd, _editNewEnd) = (true, start, oldEnd, newEnd);
			return;
		}

		// Two edits before a layout: one range covering both, in the coordinates of the text before the first and after the
		// second. The second edit's old end, a position of the intermediate text, maps back past the first edit, or to the
		// first edit's old end if it falls inside that edit's new text; the first edit's new end maps forward past the
		// second edit, or to the second edit's new end if it falls inside that edit's old text.
		var oldEnd1 = _editOldEnd;
		var newEnd1 = _editNewEnd;
		var toOld = oldEnd >= newEnd1 ? oldEnd - (newEnd1 - oldEnd1) : oldEnd1;
		var toNew = newEnd1 >= oldEnd ? newEnd1 + (newEnd - oldEnd) : newEnd;
		_editStart = Math.Min(_editStart, start);
		_editOldEnd = Math.Max(oldEnd1, toOld);
		_editNewEnd = Math.Max(newEnd, toNew);
	}

	/// <summary>
	/// Lays out what isn't laid out for <paramref name="key"/> (every input of a block's layout other than its text and the
	/// values the stack decides, with <see cref="FontGeneration"/>) and returns a view of the text.
	/// </summary>
	internal IParsedText Layout(double width, object key, TextAlignment? alignment, UnicodeText.IFontCacheUpdateListener outerListener, out Size size)
	{
		if (_inLayout)
		{
			throw new InvalidOperationException("A block stack was laid out from inside its own layout.");
		}

		_inLayout = true;
		// An alignment detected from the content is detected once, from block 0, as one layout of the whole text detects
		// it: every later block takes block 0's.
		if (alignment is TextAlignment.DetectFromContent)
		{
			alignment = null;
		}

		var observer = _layoutObserverForTesting;
		var bytesBefore = observer is null ? 0 : GC.GetAllocatedBytesForCurrentThread();
		var blocksLaidOut = 0;
		try
		{
			_outerListener = outerListener;
			// Replaced only when not equal, which lets NeedsLayout compare keys by reference rather than with Equals per block.
			if (!Equals(key, _key))
			{
				_key = key;
			}

			var old = _table;
			var (entries, count, firstChanged) = _hasEdit ? Splice(old) : (old.Entries, old.Count, int.MaxValue);
			if (count == 0)
			{
				(entries, count, firstChanged) = (new[] { new BlockEntry(0, 0) }, 1, 0);
			}

			// Block 0 decides the alignment and the base direction; every later block laid out under other values, for
			// another key or in another last-block role is laid out again.
			var copied = !ReferenceEquals(entries, old.Entries);
			if (NeedsLayout(entries[0].Block, isLast: count == 1, alignment, blockBaseRightToLeft: null))
			{
				EnsureCopied(ref entries, count, ref copied);
				entries[0].Block = LayOutBlock(entries[0], width, alignment, null, isLast: count == 1);
				firstChanged = 0;
			}
			else if (entries[0].Block!.Width != width && entries[0].Block!.PlaceAt(width) is var placed0 && !ReferenceEquals(placed0, entries[0].Block))
			{
				EnsureCopied(ref entries, count, ref copied);
				entries[0].Block = placed0 ?? LayOutBlock(entries[0], width, alignment, null, isLast: count == 1);
				firstChanged = 0;
			}

			var resolvedAlignment = alignment ?? (entries[0].Block!.Layout as ITextLayoutReader)?.TextAlignment;
			var baseRightToLeft = entries[0].Block!.Layout.IsBaseDirectionRightToLeft;
			for (var i = 1; i < count; i++)
			{
				if (NeedsLayout(entries[i].Block, isLast: i == count - 1, resolvedAlignment, baseRightToLeft))
				{
					EnsureCopied(ref entries, count, ref copied);
					entries[i].Block = LayOutBlock(entries[i], width, resolvedAlignment, baseRightToLeft, isLast: i == count - 1);
					firstChanged = Math.Min(firstChanged, i);
				}
				else if (entries[i].Block!.Width != width && entries[i].Block!.PlaceAt(width) is var placed && !ReferenceEquals(placed, entries[i].Block))
				{
					// A width that breaks the block's lines the same way only places them again.
					EnsureCopied(ref entries, count, ref copied);
					entries[i].Block = placed ?? LayOutBlock(entries[i], width, resolvedAlignment, baseRightToLeft, isLast: i == count - 1);
					firstChanged = Math.Min(firstChanged, i);
				}
			}

			if (firstChanged < count || _view is null || width != old.Width)
			{
				EnsureCopied(ref entries, count, ref copied);
				_table = BlockTable.Create(entries, count, Math.Min(firstChanged, count), width, resolvedAlignment, baseRightToLeft, old);
				_view = new BlockStackParsedText(_table);
			}

			_hasEdit = _reset = false;
			size = _table.Size;
			observer?.Invoke(this, new LayoutReportForTesting(blocksLaidOut, GC.GetAllocatedBytesForCurrentThread() - bytesBefore));
			return _view;
		}
		finally
		{
			_inLayout = false;
		}

		bool NeedsLayout(StackBlock? block, bool isLast, TextAlignment? blockAlignment, bool? blockBaseRightToLeft)
			=> block is null
				|| !ReferenceEquals(block.Key, _key)
				|| block.IsLast != isLast
				|| block.Alignment != blockAlignment
				|| block.BaseRightToLeft != blockBaseRightToLeft;

		StackBlock LayOutBlock(in BlockEntry entry, double width, TextAlignment? blockAlignment, bool? blockBaseRightToLeft, bool isLast)
		{
			blocksLaidOut++;
			var request = new BlockLayoutRequest(width, blockAlignment, blockBaseRightToLeft, isLast, this);
			var layout = _feed.LayOutBlock(entry.Start, entry.Length, request, out var blockSize);
			return new StackBlock(layout, blockSize, _key!, blockAlignment, blockBaseRightToLeft, isLast, width);
		}
	}

	private static void EnsureCopied(ref BlockEntry[] entries, int count, ref bool copied)
	{
		if (!copied)
		{
			entries = entries.AsSpan(0, count).ToArray();
			copied = true;
		}
	}

	// The reported edit applied to a copy of the table: the blocks it touched (grown to whole paragraphs of the new text,
	// and to a neighbour when small) are split again and left to lay out, the blocks after them move. Every start is final
	// here, before any block is laid out.
	private (BlockEntry[] entries, int count, int firstChanged) Splice(BlockTable old)
	{
		var newLength = old.TextLength + (_editNewEnd - _editOldEnd);
		if (_reset || old.Count == 0)
		{
			var all = new List<BlockEntry>();
			Split(0, newLength, all);
			return (all.ToArray(), all.Count, 0);
		}

		var entries = old.Entries;
		var count = old.Count;
		var delta = _editNewEnd - _editOldEnd;
		var first = _editStart >= old.TextLength ? count - 1 : old.Find(_editStart);
		var last = _editOldEnd > _editStart ? old.Find(Math.Min(_editOldEnd, old.TextLength) - 1) : first;
		last = Math.Max(last, first);
		var regionStart = entries[first].Start;

		// The region starts at a paragraph start of the new text: a '\n' typed after a '\r' joins the block before.
		while (first > 0 && regionStart > 0 && _feed.NextParagraphEnd(regionStart - 1) != regionStart)
		{
			first--;
			regionStart = entries[first].Start;
		}

		// ... and ends at a paragraph end of the new text: a line break removed joins the next block.
		var regionEnd = entries[last].End + delta;
		while (last + 1 < count && regionEnd > 0 && regionEnd < newLength && _feed.NextParagraphEnd(regionEnd - 1) != regionEnd)
		{
			last++;
			regionEnd = entries[last].End + delta;
		}

		if (last == count - 1)
		{
			regionEnd = newLength;
		}

		// A region under half the minimum joins a neighbour, so deletions don't leave small blocks for good.
		if (MinBlockLength > 1 && regionEnd - regionStart < MinBlockLength / 2)
		{
			if (last + 1 < count)
			{
				last++;
				regionEnd = entries[last].End + delta;
			}
			else if (first > 0)
			{
				first--;
				regionStart = entries[first].Start;
			}
		}

		var added = new List<BlockEntry>();
		Split(regionStart, regionEnd, added);
		if (added.Count == 0 && first == 0 && last == count - 1)
		{
			added.Add(new BlockEntry(0, 0));
		}

		var result = new BlockEntry[first + added.Count + (count - last - 1)];
		Array.Copy(entries, result, first);
		added.CopyTo(result, first);
		for (var i = last + 1; i < count; i++)
		{
			var moved = entries[i];
			moved.Start += delta;
			result[first + added.Count + i - (last + 1)] = moved;
		}

		return (result, result.Length, first);
	}

	// The blocks of the text [start, end): whole paragraphs, at least MinBlockLength characters where the paragraphs allow,
	// a short last one joined to the one before.
	private void Split(int start, int end, List<BlockEntry> blocks)
	{
		var firstAdded = blocks.Count;
		var p = start;
		while (p < end)
		{
			var e = p;
			do
			{
				var next = _feed.NextParagraphEnd(e);
				if (next <= e)
				{
					throw new InvalidOperationException($"The block feed's paragraph end after {e} ({next}) doesn't advance.");
				}

				e = Math.Min(next, end);
			}
			while (e < end && e - p < MinBlockLength);
			blocks.Add(new BlockEntry(p, e - p));
			p = e;
		}

		if (blocks.Count - firstAdded > 1 && blocks[^1].Length < MinBlockLength / 2)
		{
			var tail = blocks[^1];
			blocks.RemoveAt(blocks.Count - 1);
			blocks[^1] = new BlockEntry(blocks[^1].Start, blocks[^1].Length + tail.Length);
		}

		if (blocks.Count == firstAdded && start == 0 && end == 0)
		{
			blocks.Add(new BlockEntry(0, 0));
		}
	}
}

/// <summary>One block's layout, with what it was laid out for, and what is derived from it on demand.</summary>
internal sealed class StackBlock
{
	private TextDrawLayers _contentLayers;
	private List<SpellCheckSquiggle>? _squiggles;

	internal StackBlock(IParsedText layout, Size size, object key, TextAlignment? alignment, bool? baseRightToLeft, bool isLast, double width)
	{
		Width = width;
		Layout = layout;
		Size = size;
		LineCount = layout.VisualLineCount;
		Key = key;
		Alignment = alignment;
		BaseRightToLeft = baseRightToLeft;
		IsLast = isLast;
	}

	internal IParsedText Layout { get; }

	/// <summary>The width the block was laid out or placed at. A block kept at another width (see <see cref="PlaceAt"/>) is valid there too.</summary>
	internal double Width { get; }

	/// <summary>
	/// The block placed at another width, when its lines break the same way there; otherwise null. The block itself when
	/// nothing it draws or reports moves (start-aligned left-to-right text), so its squiggles and drawing are kept.
	/// </summary>
	internal StackBlock? PlaceAt(double width)
	{
		var size = new Size(width, double.PositiveInfinity);
		if (Layout is UnicodeText text && text.IsPlacedTheSameAt(size))
		{
			return this;
		}

		return Layout is UnicodeText layout && layout.TryReuseForSize(size, out var placed)
			? new StackBlock(placed, Size, Key, Alignment, BaseRightToLeft, IsLast, width)
			: null;
	}

	internal Size Size { get; }

	internal int LineCount { get; }

	internal object Key { get; }

	internal TextAlignment? Alignment { get; }

	internal bool? BaseRightToLeft { get; }

	internal bool IsLast { get; }

	/// <summary>The layers the block has something to draw in, apart from a selection and the caret.</summary>
	internal TextDrawLayers ContentLayers
		=> _contentLayers != 0 ? _contentLayers : _contentLayers = (Layout is UnicodeText text ? text.GetContentLayers() : TextDrawLayers.All) | TextDrawLayers.Glyphs;

	/// <summary>
	/// What the block's line <paramref name="line"/> paints, in the block's coordinates (see
	/// <see cref="UnicodeText.GetLinesContent"/>): computed once per layout, so the bands of an edited text read the lines of
	/// the blocks it didn't lay out again from here.
	/// </summary>
	internal (Rect bounds, TextDrawLayers layers) GetLineContent(int line)
	{
		var lines = _lineContent ??= new (Rect, TextDrawLayers)[LineCount];
		ref var content = ref lines[line];
		if (content.layers == 0)
		{
			content = Layout is UnicodeText text
				? text.GetLinesContent(line, line + 1)
				: (new Rect(0, 0, Size.Width, Size.Height), TextDrawLayers.All);
		}

		return content;
	}

	private (Rect bounds, TextDrawLayers layers)[]? _lineContent;

	/// <summary>The block's squiggles, in its own coordinates: collected once per layout, so an edit collects only the blocks it laid out.</summary>
	internal List<SpellCheckSquiggle> Squiggles
	{
		get
		{
			if (_squiggles is null)
			{
				var squiggles = new List<SpellCheckSquiggle>();
				Layout.AddSpellCheckSquiggles(squiggles, 0, LineCount);
				_squiggles = squiggles;
			}

			return _squiggles;
		}
	}
}

/// <summary>A block in a table: where it starts in the text, its length, and (once laid out) its layout and position.</summary>
internal struct BlockEntry
{
	internal BlockEntry(int start, int length)
	{
		Start = start;
		Length = length;
	}

	internal int Start;
	internal int Length;
	internal StackBlock? Block;
	internal double Top;
	internal int FirstLine;

	internal readonly int End => Start + Length;
}

/// <summary>A published block table. It never changes: an edit or a layout makes a new one.</summary>
internal sealed class BlockTable
{
	internal static readonly BlockTable Empty = new(Array.Empty<BlockEntry>(), 0, 0, 0, default, 0, null, false);

	private BlockTable(BlockEntry[] entries, int count, int textLength, int lineCount, Size size, double width, TextAlignment? alignment, bool baseRightToLeft)
	{
		Entries = entries;
		Count = count;
		TextLength = textLength;
		LineCount = lineCount;
		Size = size;
		Width = width;
		Alignment = alignment;
		BaseRightToLeft = baseRightToLeft;
	}

	internal BlockEntry[] Entries { get; }

	internal int Count { get; }

	internal int TextLength { get; }

	internal int LineCount { get; }

	internal Size Size { get; }

	internal double Width { get; }

	/// <summary>The text's alignment, as block 0 resolved it.</summary>
	internal TextAlignment? Alignment { get; }

	internal bool BaseRightToLeft { get; }

	// Tops and first lines are summed from the first changed block, in double: the blocks above it keep theirs. WinUI's
	// PageNode sums paragraph heights in float; double is more exact on purpose, like UnicodeText's line tops.
	internal static BlockTable Create(BlockEntry[] entries, int count, int firstChanged, double width, TextAlignment? alignment, bool baseRightToLeft, BlockTable previous)
	{
		var from = Math.Min(firstChanged, count);
		var top = from == 0 ? 0 : entries[from - 1].Top + entries[from - 1].Block!.Size.Height;
		var line = from == 0 ? 0 : entries[from - 1].FirstLine + entries[from - 1].Block!.LineCount;
		for (var i = from; i < count; i++)
		{
			ref var entry = ref entries[i];
			entry.Top = top;
			entry.FirstLine = line;
			top += entry.Block!.Size.Height;
			line += entry.Block.LineCount;
		}

		double widest = 0;
		for (var i = 0; i < count; i++)
		{
			widest = Math.Max(widest, entries[i].Block!.Size.Width);
		}

		var textLength = count == 0 ? 0 : entries[count - 1].End;
		return new BlockTable(entries, count, textLength, Math.Max(1, line), new Size(widest, top), width, alignment, baseRightToLeft);
	}

	/// <summary>The block holding <paramref name="index"/> (the last block for the text's end).</summary>
	internal int Find(int index)
	{
		var (low, high) = (0, Count);
		while (low < high)
		{
			var middle = low + ((high - low) / 2);
			if (Entries[middle].Start <= index)
			{
				low = middle + 1;
			}
			else
			{
				high = middle;
			}
		}

		return Math.Clamp(low - 1, 0, Count - 1);
	}

	/// <summary>The block holding the visual line <paramref name="line"/>.</summary>
	internal int FindLine(int line)
	{
		var (low, high) = (0, Count);
		while (low < high)
		{
			var middle = low + ((high - low) / 2);
			if (Entries[middle].FirstLine <= line)
			{
				low = middle + 1;
			}
			else
			{
				high = middle;
			}
		}

		return Math.Clamp(low - 1, 0, Count - 1);
	}

	/// <summary>The block at <paramref name="y"/>: the first whose bottom is below it, or the last.</summary>
	internal int FindY(double y)
	{
		var (low, high) = (0, Count);
		while (low < high)
		{
			var middle = low + ((high - low) / 2);
			if (Entries[middle].Top + Entries[middle].Block!.Size.Height <= y)
			{
				low = middle + 1;
			}
			else
			{
				high = middle;
			}
		}

		return Math.Clamp(low, 0, Count - 1);
	}
}
