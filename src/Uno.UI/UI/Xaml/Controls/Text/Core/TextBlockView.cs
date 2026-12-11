// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference TextBlockView.h, TextBlockView.cpp, tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls.Text.Core;

//---------------------------------------------------------------------------
//
//  TextBlockView
//
//  Implements ITextView querying methods for TextBlock.
//
//---------------------------------------------------------------------------
// Uno adaptation: WinUI's view picks a branch by CTextBlock::GetTextMode(), a page node or a DirectWrite layout. Uno's
// TextBlock lays its text out with one engine, so the view has one branch, over its TextLayoutView. Positions are those
// of the inline collection, as WinUI's page node numbers them (the collection and each inline open and close on a
// reserved position; each character of a Run, and a LineBreak's separator, has one), whether the block was filled through
// Text or Inlines. Every coordinate goes through the TextLayoutView, so padding and mirroring apply.
internal sealed class TextBlockView : ITextView
{
	private readonly TextBlock m_pTextBlock;

	// One (position of the first character, its index in the text, character count) triple per inline with characters, in
	// order. Built on first use after a content change, so a mapping is a binary search that allocates nothing.
	private int[]? _leaves;
	private int _leafCount;
	private int _characterCount;
	private uint _contentLength;

	// Where an empty content's caret sits: just inside its first leaf, as WinUI's AdjustPositionByCharacterCount puts it.
	private int _emptyCaretPosition;

	public TextBlockView(TextBlock textBlock)
	{
		Debug.Assert(textBlock.OwningTextBox is null, "An editor's display block maps its own positions.");
		m_pTextBlock = textBlock;
	}

	/// <summary>Called when the TextBlock's inlines or text change: positions map to other characters.</summary>
	internal void OnContentChanged() => _leaves = null;

	// Mirrored across the width the text was last arranged and drawn at. The layout slot keeps it while the block is
	// collapsed, where RenderSize is zeroed, as WinUI's page node keeps its arrange.
	private TextLayoutView LayoutView
		=> new(m_pTextBlock.ParsedText, m_pTextBlock.Padding, m_pTextBlock.LayoutSlotWithMarginsAndAlignments.Width, m_pTextBlock.IsTextMirrored);

	// As the page node's IsMeasureDirty/IsArrangeDirty checks: no position has a place before the text is laid out, nor
	// between a change and the next layout, even where the block's own layout flags are clean (collapsed, detached).
	private bool HasLayout
		=> m_pTextBlock.HasTextLayout
		&& !m_pTextBlock.IsTextLayoutStale
		&& !m_pTextBlock.IsMeasureDirty
		&& !m_pTextBlock.IsArrangeDirty;

	// Gets the physical bounds for a character range within the element.
	public Rect[] TextRangeToTextBounds(uint startOffset, uint endOffset)
	{
		if (!HasLayout || endOffset <= startOffset)
		{
			return Array.Empty<Rect>();
		}

		var view = LayoutView;
		var start = GetCharacterIndexAt((int)startOffset);
		var end = Math.Min(GetCharacterIndexAt((int)endOffset), GetLaidOutEnd(view));
		if (end <= start)
		{
			return Array.Empty<Rect>();
		}

		// One rect per direction run of each line the range touches, in logical order, as WinUI gives them: a run's characters
		// sit side by side, and its rect is their union, taken in the engine's coordinates and mapped once (the mapping keeps
		// unions).
		var bounds = new List<Rect>();
		var index = start;
		while (index < end)
		{
			var line = view.GetLineAt(index);
			var lineEnd = Math.Min(end, Math.Max(index + 1, line.start + line.length));
			var union = Rect.Empty;
			var unionIsRightToLeft = false;
			for (var i = index; i < lineEnd; i++)
			{
				var position = view.Engine.GetGeometryPosition(i);
				var rect = position.CharacterRect;
				var isRightToLeft = (position.Kind & TextGeometryPositionKind.RightToLeft) != 0;
				if (!union.IsEmpty && isRightToLeft != unionIsRightToLeft)
				{
					bounds.Add(view.FromEngine(union));
					union = Rect.Empty;
				}

				union.Union(rect);
				unionIsRightToLeft = isRightToLeft;
			}

			if (!union.IsEmpty)
			{
				bounds.Add(view.FromEngine(union));
			}

			index = lineEnd;
		}

		return bounds.ToArray();
	}

	// Gets the physical bounds for the range occupied by a TextSelection.
	public Rect[] TextSelectionToTextBounds(IJupiterTextSelection selection)
	{
		// Obtain selection start and end offset, and get range bounds from the PageNode.
		selection.GetStartTextPosition(out var startPosition);
		selection.GetEndTextPosition(out var endPosition);

		startPosition.GetOffset(out var startOffset);
		endPosition.GetOffset(out var endOffset);

		return TextRangeToTextBounds(startOffset, endOffset);
	}

	public bool IsAtInsertionPosition(uint iTextPosition)
	{
		if (!HasLayout || iTextPosition > GetContentLength())
		{
			return false;
		}

		var position = (int)iTextPosition;
		if (!TryGetCharacterAt(position, out var index))
		{
			// A reserved position: only the caret after the last character, or the caret of empty content, is one.
			return position == GetPositionOfIndex(_characterCount);
		}

		// Inside a cluster (a surrogate pair, a combining sequence, CRLF) is no place for a caret.
		return (LayoutView.Engine.GetGeometryPosition(index).Kind & TextGeometryPositionKind.LeadingEdge) != 0;
	}

	public uint PixelPositionToTextPosition(Point pixelCoordinate, bool bIncludeNewline, out TextGravity gravity)
	{
		gravity = TextGravity.LineForwardCharacterForward;
		if (!HasLayout)
		{
			return 0;
		}

		EnsureLeaves();
		var view = LayoutView;

		// The page node hit-tests the nearest line: a point above or below the text is on the first or the last one, as on
		// a trimmed single line. Below the last line of a block that drops lines (MaxLines, or wrapped text trimmed to its
		// height), not just below that line's middle, the point is on the dropped text, which WinUI lays out: here it is the
		// text's end, so a drag there selects to the end. The trimmed test also matches wrapped text that drops no line but
		// trims a word too long for the width (WrapWholeWords).
		var clampedY = view.ClampYToLines(pixelCoordinate.Y);
		var lastLine = view.GetLineAt(m_pTextBlock.Text.Length);
		var dropsLines = lastLine.start + lastLine.length < m_pTextBlock.Text.Length
			|| (m_pTextBlock.IsTextTrimmed && m_pTextBlock.TextWrapping != TextWrapping.NoWrap);
		if (dropsLines && pixelCoordinate.Y > view.GetVisualLine(view.VisualLineCount - 1).Bounds.Bottom)
		{
			return (uint)GetPositionOfIndex(_characterCount);
		}

		pixelCoordinate.Y = clampedY;
		var index = Math.Max(0, view.GetIndexAt(pixelCoordinate, ignoreEndingNewLine: !bIncludeNewline, extendedSelection: true));

		// Uno: a hit on the far half of a CRLF's CR lands between the CR and the LF, where no caret stops: it is the CR's start,
		// the line's end. A CR and an LF of two inlines are two breaks on two lines, with a caret stop between them.
		var text = m_pTextBlock.Text;
		if (index > 0 && index < text.Length && text[index - 1] == '\r' && text[index] == '\n'
			&& view.GetLineAt(index - 1).lineIndex == view.GetLineAt(index).lineIndex)
		{
			index--;
		}

		// TextBlockView::PixelPositionToTextPosition: a trailing hit on a line's last character (the point is past the
		// line's end, or on that character's trailing half) is the position after it, with backward gravity. A tap there
		// doesn't select a word (TextSelectionManager::OnTapped).
		if (index > 0 && IsEndOfLineAt(view, index, pixelCoordinate.Y))
		{
			gravity = TextGravity.LineBackwardCharacterBackward;
			return (uint)(GetPositionOfIndex(index - 1) + 1);
		}

		return (uint)GetPositionOfIndex(index);
	}

	// Whether the character index is the end of the line holding the character before it, the line's ending newline left
	// out, and the point is on that line: a soft wrap's end is also the next line's start.
	private bool IsEndOfLineAt(TextLayoutView view, int index, double y)
	{
		var line = view.GetLineAt(index - 1);
		var text = m_pTextBlock.Text;
		var end = Math.Min(line.start + line.length, text.Length);
		while (end > line.start && text[end - 1] is '\n' or '\r')
		{
			end--;
		}

		if (index != end || index == line.start)
		{
			return false;
		}

		return index >= _characterCount
			|| view.GetLineAt(index) is var next && (next.lineIndex == line.lineIndex || y < view.GetVisualLine(next.lineIndex).Bounds.Top);
	}

	public uint GetContentStartPosition() => 0;

	public uint GetContentLength()
	{
		EnsureLeaves();
		return _contentLength;
	}

	public int GetAdjustedPosition(int charIndex)
	{
		var adjusted = charIndex < 0
			? TextBlockViewHelpers.PlaceHolderPositionsForInlines
			: GetPositionOfIndex(Math.Min(charIndex, CharacterCount));

		return Math.Clamp(adjusted, 0, (int)GetContentLength());
	}

	public int GetCharacterIndex(int position) => GetCharacterIndexAt(position);

	public void TextPositionToPixelPosition(
		uint iTextPosition,
		TextGravity eGravity,
		out float pixelOffset,
		out float characterTop,
		out float characterHeight,
		out float lineTop,
		out float lineHeight,
		out float lineBaseline,
		out float lineOffset)
	{
		// WinUI sets only the pixel offset, the line top and the line height.
		pixelOffset = 0;
		characterTop = 0;
		characterHeight = 0;
		lineTop = 0;
		lineHeight = 0;
		lineBaseline = 0;
		lineOffset = 0;

		var gravity = eGravity;
		if (!TryGetLaidOutPosition(iTextPosition, ref gravity, out var position))
		{
			// If the position is not on the page, don't return anything. Callers should check Contains.
			return;
		}

		var view = LayoutView;
		Rect rect;
		if (gravity.HasFlag(TextGravity.CharacterBackward) && TryGetCharacterAt(position, out var character))
		{
			// The trailing edge of the character before the original position: within a cluster, the caret after it.
			var engine = view.Engine;
			var current = engine.GetGeometryPosition(character);
			var next = character + 1 < _characterCount ? engine.GetGeometryPosition(character + 1) : default;
			if (next.CharacterRect == current.CharacterRect && (next.Kind & TextGeometryPositionKind.LeadingEdge) == 0)
			{
				rect = next.CaretRect;
			}
			else
			{
				var isRightToLeft = (current.Kind & TextGeometryPositionKind.RightToLeft) != 0;
				rect = current.CharacterRect with { X = isRightToLeft ? current.CharacterRect.Left : current.CharacterRect.Right, Width = 0 };
			}
		}
		else
		{
			// A character's leading edge; a reserved position takes the caret of the character that follows it.
			rect = view.Engine.GetGeometryPosition(GetCharacterIndexAt(position)).CaretRect;
		}

		rect = view.FromEngine(rect with { Width = 0 });
		pixelOffset = (float)rect.X;
		lineTop = (float)rect.Y;
		lineHeight = (float)rect.Height;
	}

	public FrameworkElement? GetUIScopeForPosition(uint iTextPosition, TextGravity eGravity)
	{
		// For TextBlock, it's OK to always return the TextBlock as the UIScope. Even if the
		// position is not part of formatted content, its character rect, etc. will be empty/nonexistent
		// but the TextBlock can be considered its visual parent always.
		return m_pTextBlock;
	}

	public bool ContainsPosition(uint iTextPosition, TextGravity gravity)
		=> TryGetLaidOutPosition(iTextPosition, ref gravity, out _);

	// CPageNode's rule for a TextBlock: the end of content counts as the trailing edge of the position before it, and a
	// backward position is measured on the one before it. The position must then be on the laid-out text: not past the end,
	// and not on a character MaxLines or the available height dropped.
	private bool TryGetLaidOutPosition(uint iTextPosition, ref TextGravity gravity, out int position)
	{
		position = 0;
		if (!HasLayout)
		{
			return false;
		}

		var contentLength = GetContentLength();
		if (iTextPosition == contentLength && !gravity.HasFlag(TextGravity.CharacterBackward))
		{
			gravity = TextGravity.LineForwardCharacterBackward;
		}

		position = gravity.HasFlag(TextGravity.CharacterBackward) && iTextPosition > 0
			? (int)iTextPosition - 1
			: (int)iTextPosition;

		if (position >= contentLength)
		{
			return false;
		}

		var laidOutEnd = GetLaidOutEnd(LayoutView);
		return laidOutEnd >= _characterCount || GetCharacterIndexAt(position) < laidOutEnd;
	}

	// The characters the layout holds: all of them, unless MaxLines or the available height ended it early.
	private static int GetLaidOutEnd(TextLayoutView view)
	{
		var lastLine = view.GetVisualLine(view.VisualLineCount - 1);
		return lastLine.Start + lastLine.Length;
	}

	private int CharacterCount
	{
		get
		{
			EnsureLeaves();
			return _characterCount;
		}
	}

	// The index of the character a caret at this position stands before: the number of characters at earlier positions.
	private int GetCharacterIndexAt(int position)
	{
		var leaf = FindLeafAtOrBefore(position);
		if (leaf < 0)
		{
			return 0;
		}

		var leaves = _leaves!;
		var first = leaves[leaf * 3];
		return leaves[leaf * 3 + 1] + Math.Clamp(position - first, 0, leaves[leaf * 3 + 2]);
	}

	private bool TryGetCharacterAt(int position, out int index)
	{
		var leaf = FindLeafAtOrBefore(position);
		if (leaf >= 0)
		{
			var leaves = _leaves!;
			var offset = position - leaves[leaf * 3];
			if (offset < leaves[leaf * 3 + 2])
			{
				index = leaves[leaf * 3 + 1] + offset;
				return true;
			}
		}

		index = 0;
		return false;
	}

	// The position of a character, or for the character count, the position right after the last character.
	private int GetPositionOfIndex(int index)
	{
		EnsureLeaves();
		if (_leafCount == 0)
		{
			return _emptyCaretPosition;
		}

		var leaves = _leaves!;
		var isEnd = index >= _characterCount;
		if (isEnd)
		{
			index = _characterCount - 1;
		}

		var (low, high) = (0, _leafCount - 1);
		while (low < high)
		{
			var middle = (low + high + 1) / 2;
			if (leaves[middle * 3 + 1] <= index)
			{
				low = middle;
			}
			else
			{
				high = middle - 1;
			}
		}

		var position = leaves[low * 3] + (index - leaves[low * 3 + 1]);
		return isEnd ? position + 1 : position;
	}

	// The last leaf whose first character is at or before the position, or -1.
	private int FindLeafAtOrBefore(int position)
	{
		EnsureLeaves();
		var leaves = _leaves!;
		var (low, high) = (0, _leafCount - 1);
		var found = -1;
		while (low <= high)
		{
			var middle = (low + high) / 2;
			if (leaves[middle * 3] <= position)
			{
				found = middle;
				low = middle + 1;
			}
			else
			{
				high = middle - 1;
			}
		}

		return found;
	}

	private void EnsureLeaves()
	{
		if (_leaves is not null)
		{
			return;
		}

		// One pass counts the leaves, the second fills them.
		var inlines = m_pTextBlock.Inlines;
		var leafCount = 0;
		var position = 1; // the collection's opening position
		var character = 0;
		_emptyCaretPosition = -1;
		AddLeaves(inlines, null, ref leafCount, ref position, ref character);

		var leaves = leafCount == 0 ? Array.Empty<int>() : new int[leafCount * 3];
		(leafCount, position, character) = (0, 1, 0);
		AddLeaves(inlines, leaves, ref leafCount, ref position, ref character);

		if (_emptyCaretPosition < 0)
		{
			_emptyCaretPosition = 0;
		}

		_leaves = leaves;
		_leafCount = leafCount;
		_characterCount = character;
		_contentLength = (uint)position + 1; // and the collection's closing position
	}

	private void AddLeaves(InlineCollection inlines, int[]? leaves, ref int leafCount, ref int position, ref int character)
	{
		for (var i = 0; i < inlines.Count; i++)
		{
			var inline = inlines[i];
			if (inline is Span span)
			{
				position++;
				AddLeaves(span.Inlines, leaves, ref leafCount, ref position, ref character);
				position++;
				continue;
			}

			inline.GetPositionCount(out var count);
			if (inline is Run or LineBreak)
			{
				if (_emptyCaretPosition < 0)
				{
					_emptyCaretPosition = position + 1;
				}

				// A Run's characters, or the LineBreak's one separator, follow the inline's opening position.
				var length = inline is LineBreak ? 1 : (int)count - 2;
				if (length > 0)
				{
					if (leaves is not null)
					{
						leaves[leafCount * 3] = position + 1;
						leaves[leafCount * 3 + 1] = character;
						leaves[leafCount * 3 + 2] = length;
					}

					leafCount++;
				}

				character += length;
			}

			position += (int)count;
		}
	}
}
