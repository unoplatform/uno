// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference RichTextBlockView.h, RichTextBlockView.cpp, tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using System;
using System.Collections.Generic;
using Windows.Foundation;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Documents.RichTextServices;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace Microsoft.UI.Xaml.Controls.Text.Core;

//---------------------------------------------------------------------------
//
//  RichTextBlockView
//
//  Implements ITextView querying methods for RichTextBlock.
//
//---------------------------------------------------------------------------
internal sealed class RichTextBlockView : ITextView
{
	// The offset adjustment to use for the start of each inline.  Offsets provided to TextRangeToTextBounds
	// should be adjusted by this amount to get the appropriate rects.  Offsets output from other methods should
	// already account for this adjustment.
	private const int PlaceHolderPositionsForInlines = 2;

	// Uno-specific: RichTextBlock's flat char-index space (Selection / GetPlainText / TextHighlighter
	// ranges) inserts a "\r\n" between paragraphs, unlike WinUI's char-index space, which GetCharacterIndex
	// and GetAdjustedPosition keep: the word breaker matches them against the text without separators.
	internal const int InterParagraphSeparatorLength = 2;

	// The position walks the views have made, for tests.
	internal static long Walks { get; private set; }

	// Uno adaptation: the view is constructed directly with the PageNode (and owning
	// element). WinUI reaches the owner via m_pPageNode->GetPageOwner(); the Uno
	// PageNode exposes the same accessor, so GetUIScopeForPosition delegates to it.
	private readonly PageNode m_pPageNode;
	private readonly FrameworkElement m_owner;

	public RichTextBlockView(BlockNode pPageNode, FrameworkElement owner)
	{
		m_pPageNode = (PageNode)pPageNode;
		m_owner = owner;
	}

	public Rect[] TextRangeToTextBounds(uint startOffset, uint endOffset)
	{
		uint length;
		var bounds = new List<TextBounds>();

		MUX_ASSERT(endOffset >= startOffset);

		// Uno bridge: callers pass container offsets; the page node measures flat positions.
		startOffset = ContainerToNodePosition(startOffset);
		endOffset = ContainerToNodePosition(endOffset);
		length = endOffset - startOffset;

		if (!m_pPageNode.IsMeasureDirty() &&
			!m_pPageNode.IsArrangeDirty() &&
			length > 0)
		{
			// Snap the position to page bounds.
			uint startInPage = 0;
			uint pageStart = m_pPageNode.GetStartPosition();
			uint pageLength = m_pPageNode.GetContentLength();

			// Eliminate no-overlap cases.
			// Start offset is inclusive for bounds calculation, so <= check is correct here.
			if ((startOffset + length) <= pageStart ||
				startOffset >= (pageStart + pageLength))
			{
				length = 0;
			}
			else
			{
				if (startOffset < pageStart)
				{
					startInPage = 0;
					length -= (pageStart - startOffset);
				}
				else
				{
					startInPage = startOffset - pageStart;
				}
				length = Math.Min(length, pageLength - startInPage);
			}

			if (length > 0)
			{
				m_pPageNode.GetTextBounds(
					startInPage,
					length,
					bounds);

				if (bounds.Count > 0)
				{
					var pBounds = new Rect[bounds.Count];

					for (int i = 0; i < bounds.Count; i++)
					{
						pBounds[i] = bounds[i].Rect;
					}

					return pBounds;
				}
			}
		}

		return Array.Empty<Rect>();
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
		var mapping = default(NodeMapping);
		return IsAtInsertionPosition(iTextPosition, ref mapping);
	}

	// Uno: with a mapping of the position to the node space that the caller shares.
	internal bool IsAtInsertionPosition(uint iTextPosition, ref NodeMapping mapping)
	{
		// Other RichTextBlockView APIs adjust for gravity to match the page node. IsAtInsertionPosition does not because
		// if it's not within the page's content it's OK to return false and also because there's no concept of Insertion
		// for RichTextBlock.
		if (!m_pPageNode.IsMeasureDirty() &&
			!m_pPageNode.IsArrangeDirty() &&
			TransformPositionToPage(iTextPosition, out var pageLocalPosition, ref mapping))
		{
			return m_pPageNode.IsAtInsertionPosition(pageLocalPosition);
		}

		return false;
	}

	public uint PixelPositionToTextPosition(Point pixelCoordinate, bool bIncludeNewline, out TextGravity gravity)
	{
		gravity = TextGravity.LineForwardCharacterForward;

		if (!m_pPageNode.IsMeasureDirty() &&
			!m_pPageNode.IsArrangeDirty())
		{
			var pageLocalPosition = m_pPageNode.PixelPositionToTextPosition(pixelCoordinate, out gravity);
			return NodeToContainerPosition(
				TransformPositionFromPage(pageLocalPosition),
				isPageBoundary: false,
				trailing: gravity.HasFlag(TextGravity.CharacterBackward));
		}

		return 0;
	}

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
		uint startOffset;
		uint length = 1;
		var bounds = new List<TextBounds>();
		uint pageLocalPosition;
		TextGravity gravity = eGravity;
		var mapping = default(NodeMapping);

		pixelOffset = 0;
		characterTop = 0;
		characterHeight = 0;
		lineTop = 0;
		lineHeight = 0;
		lineBaseline = 0;
		lineOffset = 0;

		// If the page has no break and the position is the last position on the page, it corresponds to the end of
		// the text container. In this case the view is considered to contain it. For pixel position, treat it as though it
		// has backward gravity, i.e. is the trailing edge of the last position on the page.
		if (IsUnbrokenContentEnd(iTextPosition, gravity, ref mapping))
		{
			gravity = TextGravity.LineForwardCharacterBackward;
		}

		if (gravity.HasFlag(TextGravity.CharacterBackward) &&
			iTextPosition > 0)
		{
			startOffset = iTextPosition - 1;
		}
		else
		{
			startOffset = iTextPosition;
		}

		if (!m_pPageNode.IsMeasureDirty() &&
			!m_pPageNode.IsArrangeDirty())
		{
			if (TransformPositionToPage(startOffset, out pageLocalPosition, ref mapping))
			{
				m_pPageNode.GetTextBounds(
					pageLocalPosition,
					length,
					bounds);

				if (bounds.Count > 0)
				{
					MUX_ASSERT(bounds.Count == 1);

					// Use values from first bounds rect.
					pixelOffset = (float)bounds[0].Rect.X;

					if ((gravity.HasFlag(TextGravity.CharacterBackward) && bounds[0].FlowDirection == m_pPageNode.GetFlowDirection())
						|| (!gravity.HasFlag(TextGravity.CharacterBackward) && bounds[0].FlowDirection != m_pPageNode.GetFlowDirection()))
					{
						pixelOffset += (float)bounds[0].Rect.Width;
					}

					lineTop = (float)bounds[0].Rect.Y;

					lineHeight = (float)bounds[0].Rect.Height;
				}
			} // Else: If the position is not on the page, don't return anything. Callers should check Contains.
		}
	}

	public FrameworkElement? GetUIScopeForPosition(uint iTextPosition, TextGravity eGravity)
	{
		uint pageLocalPosition;
		uint startOffset;
		TextGravity gravity = eGravity;
		var mapping = default(NodeMapping);

		// If the page has no break and the position is the last position on the page, it corresponds to the end of
		// the text container. In this case the view is considered to contain it. For GetUIScope, treat it as though it
		// has backward gravity, i.e. is the trailing edge of the last position on the page.
		if (IsUnbrokenContentEnd(iTextPosition, gravity, ref mapping))
		{
			gravity = TextGravity.LineForwardCharacterBackward;
		}

		if (gravity.HasFlag(TextGravity.CharacterBackward) &&
			iTextPosition > 0)
		{
			startOffset = iTextPosition - 1;
		}
		else
		{
			startOffset = iTextPosition;
		}

		if (!m_pPageNode.IsMeasureDirty() &&
			!m_pPageNode.IsArrangeDirty())
		{
			if (TransformPositionToPage(startOffset, out pageLocalPosition, ref mapping))
			{
				return m_pPageNode.GetPageOwner();
			}
			else
			{
				// This may be called for a position at the end of the block collection which would be just outside the page.
				return null;
			}
		}
		else
		{
			return null;
		}
	}

	public bool ContainsPosition(uint iTextPosition, TextGravity gravity)
	{
		var mapping = default(NodeMapping);
		return ContainsPosition(iTextPosition, gravity, ref mapping);
	}

	// Uno: ContainsPosition, then IsAtInsertionPosition if it does, mapping the position once.
	public bool IsContainedInsertionPosition(uint iTextPosition, TextGravity gravity)
	{
		var mapping = default(NodeMapping);
		return ContainsPosition(iTextPosition, gravity, ref mapping) && IsAtInsertionPosition(iTextPosition, ref mapping);
	}

	// Uno: with a mapping of the position to the node space that the caller shares.
	internal bool ContainsPosition(uint iTextPosition, TextGravity gravity, ref NodeMapping mapping)
	{
		uint pageLocalPosition;
		uint position;
		bool contains = false;

		// If the page has no break and the position is the last position on the page, it corresponds to the end of
		// the text container. In this case the view is considered to contain it. For Contains, treat it as though it
		// has backward gravity, i.e. is the trailing edge of the last position on the page.
		if (IsUnbrokenContentEnd(iTextPosition, gravity, ref mapping))
		{
			gravity = TextGravity.LineForwardCharacterBackward;
		}

		if (gravity.HasFlag(TextGravity.CharacterBackward) &&
			iTextPosition > 0)
		{
			position = iTextPosition - 1;
		}
		else
		{
			position = iTextPosition;
		}

		if (!m_pPageNode.IsMeasureDirty() &&
			!m_pPageNode.IsArrangeDirty())
		{
			contains = TransformPositionToPage(position, out pageLocalPosition, ref mapping);
		}

		return contains;
	}

	// Uno bridge: WinUI's page node reports these in container space; Uno's reports flat positions.
	public uint GetContentStartPosition() => NodeToContainerPosition(m_pPageNode.GetStartPosition(), isPageBoundary: true);

	public uint GetContentLength() => GetContentEndPosition() - GetContentStartPosition();

	// The content's end in container positions: one walk, where the start plus the length would take three.
	internal uint GetContentEndPosition()
		=> NodeToContainerPosition(m_pPageNode.GetStartPosition() + m_pPageNode.GetContentLength(), isPageBoundary: true);

	// Whether, on a page without a break, a position with forward gravity is the content's end. Uno: the end maps to
	// the page's end node, or to the node before it when the content ends in a line break, so only a position that
	// maps to one of those two needs the end mapped to compare.
	private bool IsUnbrokenContentEnd(uint iTextPosition, TextGravity gravity, ref NodeMapping mapping)
		=> m_pPageNode.GetBreak() == null
		&& !gravity.HasFlag(TextGravity.CharacterBackward)
		&& mapping.Map(this, iTextPosition) + 1 >= m_pPageNode.GetStartPosition() + m_pPageNode.GetContentLength()
		&& iTextPosition == GetContentEndPosition();

	public int GetAdjustedPosition(int charIndex) => GetAdjustedPosition(charIndex, separatorLength: 0);

	// Uno: GetAdjustedPosition from an index in the flat text, which has a "\r\n" between paragraphs.
	internal int GetFlatAdjustedPosition(int flatIndex) => GetAdjustedPosition(flatIndex, InterParagraphSeparatorLength);

	private int GetAdjustedPosition(int charIndex, int separatorLength)
	{
		Walks++;
		int charCount = charIndex;
		int adjustedPosition = 0;

		RichTextBlock? owningRichTextBlock = GetOwningRichTextBlock();

		// Save the starting and ending positions of the specific RTB or RTBO currently being highlighted.
		// NOTE (Uno R3): WinUI uses m_pPageNode->GetContentLength() here; Uno reads the view's
		// content end, which converts the page node's end to container positions.
		int blockStartPosition = (int)GetContentStartPosition();
		int blockEndPosition = (int)GetContentEndPosition();

		// Correct out of bound indexes to valid ones
		if (charIndex < 0)
		{
			adjustedPosition = PlaceHolderPositionsForInlines;
		}
		else if (owningRichTextBlock is not null)
		{
			bool previousBlock = false;
			var blocks = owningRichTextBlock.Blocks;
			for (var index = 0; index < blocks.Count; index++)
			{
				if (blocks[index] is not Paragraph paragraph)
				{
					continue;
				}

				// Account for the offset at the end of each paragraph before searching the next one
				if (previousBlock)
				{
					adjustedPosition += PlaceHolderPositionsForInlines;
					charCount -= separatorLength;
				}
				// Go through each inline to see if the position we're looking for is in it
				var inlines = paragraph.Inlines;
				bool adjustedPositionFound = TextBlockViewHelpers.AdjustPositionByCharacterCount(inlines, ref charCount, ref adjustedPosition);
				if (adjustedPositionFound)
				{
					// Don't need to search through any other paragraphs
					break;
				}
				previousBlock = true;
			}
		}

		// Since specified bounds may be outside of the RTB/RTBO that is
		// currently being rendered, snap to those limits.
		// If both bounds are outside of the RTB/RTBO, no highlight will
		// render since the endOffset is decremented after it is returned,
		// and will be smaller than the startOffset.
		if (adjustedPosition < blockStartPosition)
		{
			adjustedPosition = blockStartPosition;
		}
		if (adjustedPosition > blockEndPosition)
		{
			adjustedPosition = blockEndPosition;
		}

		return adjustedPosition;
	}

	public int GetCharacterIndex(int position) => GetCharacterIndex(position, separatorLength: 0);

	// Uno: the index in the flat text (Selection, SelectedText), which has a "\r\n" between paragraphs.
	internal int GetFlatCharacterIndex(int position) => GetCharacterIndex(position, InterParagraphSeparatorLength);

	private int GetCharacterIndex(int position, int separatorLength)
	{
		Walks++;
		int adjustedPosition = position;
		int charIndex = 0;

		RichTextBlock? owningRichTextBlock = GetOwningRichTextBlock();

		// Correct out of bound indexes to valid ones
		if (position < 0)
		{
			charIndex = 0;
		}
		else if (owningRichTextBlock is not null)
		{
			bool previousBlock = false;
			var blocks = owningRichTextBlock.Blocks;
			for (var index = 0; index < blocks.Count; index++)
			{
				if (blocks[index] is not Paragraph paragraph)
				{
					continue;
				}

				// Account for the offset at the end of each paragraph before searching the next one
				if (previousBlock)
				{
					adjustedPosition -= PlaceHolderPositionsForInlines;
					charIndex += separatorLength;
				}
				// Go through each inline to see if the position we're looking for is in it
				var inlines = paragraph.Inlines;
				bool charIndexFound = TextBlockViewHelpers.AdjustCharacterIndexByPosition(inlines, ref charIndex, ref adjustedPosition);
				if (charIndexFound)
				{
					// Don't need to search through any other paragraphs
					break;
				}
				previousBlock = true;
			}
		}

		return charIndex;
	}

	// WinUI down-casts m_pPageNode->GetPageOwner() to CRichTextBlock, or for an overflow to CRichTextBlockOverflow::GetMaster().
	private RichTextBlock? GetOwningRichTextBlock() => m_pPageNode.GetPageOwner() switch
	{
		RichTextBlock richTextBlock => richTextBlock,
		RichTextBlockOverflow overflow => overflow.GetMaster(),
		_ => null,
	};

	// Gets a page-relative offset from an external offset passed to the page and vice versa.
	// This is necessary because query methods can be called from a linked text view
	// with an arbitrary offset.
	// TransformToPage returns bool because the position may be on the page at all. TransformFromPage
	// is only called for a position on the page, so it will always succeed.
	// Uno bridge: WinUI's CPageNode measures in container space, so it offsets the incoming
	// position directly. Uno's node measures flat positions, so convert first.
	private bool TransformPositionToPage(uint position, out uint pPosition, ref NodeMapping mapping)
	{
		uint pageLocalPosition;
		uint flatPosition = mapping.Map(this, position);
		uint pageStart = m_pPageNode.GetStartPosition();

		if (flatPosition >= pageStart)
		{
			pageLocalPosition = flatPosition - pageStart;
			if (pageLocalPosition < m_pPageNode.GetContentLength())
			{
				pPosition = pageLocalPosition;
				return true;
			}
		}

		pPosition = 0;
		return false;
	}

	private uint TransformPositionFromPage(uint position)
	{
		uint pageStart = m_pPageNode.GetStartPosition();
		return (position + pageStart);
	}

	// Uno: a container position mapped to the node space, kept by a caller that would map it again. The mapping is the
	// owner's, the same through every view of a RichTextBlock and its overflows.
	internal struct NodeMapping
	{
		private uint _position;
		private uint _node;
		private bool _mapped;

		internal uint Map(RichTextBlockView view, uint position)
		{
			if (!_mapped || _position != position)
			{
				_node = view.ContainerToNodePosition(position);
				_position = position;
				_mapped = true;
			}

			return _node;
		}
	}

	// Uno bridge: container offset -> flat node position. GetCharacterIndex's walk, except that an empty paragraph still
	// formats one position.
	private uint ContainerToNodePosition(uint position)
	{
		Walks++;
		if (GetOwningRichTextBlock() is not { } owner)
		{
			return position;
		}

		int remaining = (int)position;
		int nodePosition = 0;
		bool previousBlock = false;
		var blocks = owner.Blocks;
		for (var index = 0; index < blocks.Count; index++)
		{
			if (blocks[index] is not Paragraph paragraph)
			{
				continue;
			}

			if (previousBlock)
			{
				remaining -= PlaceHolderPositionsForInlines;
			}

			int charCount = 0;
			if (TextBlockViewHelpers.AdjustCharacterIndexByPosition(paragraph.Inlines, ref charCount, ref remaining))
			{
				return (uint)(nodePosition + charCount);
			}

			nodePosition += Math.Max(charCount, 1);
			previousBlock = true;
		}

		return (uint)nodePosition;
	}

	// Uno bridge: flat node position -> container offset. Between two paragraphs the node space has a single
	// position: a page boundary maps to the next paragraph's start (where a break lands), a trailing hit to the
	// previous paragraph's end, and any other hit to the next paragraph's first character.
	private uint NodeToContainerPosition(uint nodePosition, bool isPageBoundary, bool trailing = false)
	{
		Walks++;
		if (GetOwningRichTextBlock() is not { } owner)
		{
			return nodePosition;
		}

		var blocks = owner.Blocks;
		int remaining = (int)nodePosition;
		int paragraphStart = 0;
		for (int i = 0; i < blocks.Count; i++)
		{
			if (blocks[i] is not Paragraph paragraph)
			{
				continue;
			}

			if (remaining == 0 && isPageBoundary)
			{
				return (uint)paragraphStart;
			}

			int textLength = RichTextBlock.GetParagraphTextLength(paragraph);
			int nodeLength = Math.Max(textLength, 1);
			if (remaining < nodeLength || (remaining == nodeLength && (trailing || i == blocks.Count - 1)))
			{
				int charCount = Math.Min(remaining, textLength);
				int position = 0;
				if (trailing && charCount > 0 && !EndsWithLineBreak(paragraph, charCount))
				{
					// A trailing hit is the position right after the character before it, inside that character's run,
					// as WinUI's backward-gravity position is; the end of a nested inline would otherwise map past its run.
					charCount--;
					TextBlockViewHelpers.AdjustPositionByCharacterCount(paragraph.Inlines, ref charCount, ref position);
					return (uint)(paragraphStart + position + 1);
				}

				TextBlockViewHelpers.AdjustPositionByCharacterCount(paragraph.Inlines, ref charCount, ref position);
				return (uint)(paragraphStart + position);
			}

			remaining -= nodeLength;
			paragraph.GetPositionCount(out var paragraphPositions);
			paragraphStart += (int)paragraphPositions;
		}

		return (uint)paragraphStart;
	}

	// Whether the character before a paragraph position is a LineBreak's.
	private static bool EndsWithLineBreak(Paragraph paragraph, int charCount)
	{
		foreach (var inline in paragraph.Inlines.TraversedTree.leafTree)
		{
			var length = inline.GetText().Length;
			if (charCount <= length)
			{
				return inline is LineBreak;
			}

			charCount -= length;
		}

		return false;
	}

	public static Rect[] GetBoundsCollectionForElement(
		ITextView textView,
		TextElement textElement)
	{
		// WinUI: get the element's content start/end TextPointerWrappers, read their
		// offsets, and call textView->TextRangeToTextBounds(startOffset, endOffset).
		//   IFC_RETURN(textElement->GetContentStart(...));
		//   IFC_RETURN(textElement->GetContentEnd(...));
		//   IFC_RETURN(contentStart->GetOffset(&contentStartOffset));
		//   IFC_RETURN(contentEnd->GetOffset(&contentEndOffset));
		//   IFC_RETURN(textView->TextRangeToTextBounds(contentStartOffset, contentEndOffset, ...));
		// TODO Uno (Stage 7): requires the text-pointer layer (CTextPointerWrapper.GetOffset).
		throw new NotSupportedException("TODO Uno (Stage 7): GetBoundsCollectionForElement (text-pointer offsets)");
	}
}
