// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference RichTextBlockOverflow.cpp, RichTextBlockOverflow.h, tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Windows.Foundation;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Documents.RichTextServices;
using Microsoft.UI.Xaml.Media;
using Uno.Extensions;
using Uno.UI.Xaml.Core.Scaling;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace Microsoft.UI.Xaml.Controls;

partial class RichTextBlockOverflow : ILinkedTextContainer
{
	// Fields unique to RichTextBlockOverflow.
	private RichTextBlock? _pMaster;
	private ILinkedTextContainer? _pPreviousLink;

	// Fields common to RichTextBlock and RichTextBlockOverflow.
	private RichTextBlockBreak? _pBreak;
	private bool _isBreakValid;

	// Block layout state.
	private PageNode? _pPageNode;
	private RichTextBlockView? _pTextView;

	internal RichTextBlock? GetMaster() => _pMaster;

	internal PageNode? GetPageNode() => _pPageNode;

	// Mirrors CRichTextBlockOverflow::GetActualWidth/GetActualHeight: the size reported is the
	// one the block layout engine measured for the slice this element hosts, not the arrange slot.
	private protected override double GetActualWidthCore() => (_pPageNode?.GetDesiredSize() ?? DesiredSize).Width;

	private protected override double GetActualHeightCore() => (_pPageNode?.GetDesiredSize() ?? DesiredSize).Height;

	// Returns the per-element TextView for just this element (no knowledge of linked layout).
	internal RichTextBlockView? GetSingleElementTextView() => _pTextView;

	private protected override ContainerVisual CreateElementVisual() => new RichTextBlockOverflowVisual(Compositor.GetSharedCompositor(), this);

	#region ILinkedTextContainer

	ILinkedTextContainer? ILinkedTextContainer.GetPrevious() => _pPreviousLink;

	ILinkedTextContainer? ILinkedTextContainer.GetNext() => OverflowContentTarget;

	internal RichTextBlockOverflow? GetNext() => OverflowContentTarget;

	TextBreak? ILinkedTextContainer.GetBreak()
	{
		// Another container should only request the break if it is valid.
		MUX_ASSERT(_isBreakValid);
		return _pBreak;
	}

	bool ILinkedTextContainer.IsBreakValid() => _isBreakValid;

	Result ILinkedTextContainer.PreviousBreakUpdated(ILinkedTextContainer pPrevious)
	{
		MUX_ASSERT(_pPreviousLink is not null && ReferenceEquals(_pPreviousLink, pPrevious));
		InvalidateMeasure();
		return Result.Success;
	}

	Result ILinkedTextContainer.PreviousLinkAttached(ILinkedTextContainer pPrevious)
	{
		// If there's already a previous link, notify it that this element is detaching itself.
		if (_pPreviousLink is not null)
		{
			_pPreviousLink.NextLinkDetached(this);
		}

		// Set this and all subsequent masters to null, they'll be re-evaluated when measured.
		ResetAllOverflowMasters(this);

		_pPreviousLink = pPrevious;

		InvalidateMeasure();
		return Result.Success;
	}

	Result ILinkedTextContainer.NextLinkDetached(ILinkedTextContainer pNext)
	{
		MUX_ASSERT(ReferenceEquals(OverflowContentTarget, pNext));
		OverflowContentTarget = null!;
		return Result.Success;
	}

	Result ILinkedTextContainer.PreviousLinkDetached(ILinkedTextContainer pPrevious)
	{
		MUX_ASSERT(_pPreviousLink is not null && ReferenceEquals(_pPreviousLink, pPrevious));

		// Set this and all subsequent masters to null, they'll be re-evaluated when measured.
		ResetAllOverflowMasters(this);

		_pPreviousLink = null;

		InvalidateMeasure();
		return Result.Success;
	}

	bool ILinkedTextContainer.IsMaster() => false;

	#endregion

	// CRichTextBlockOverflow::GetContentStart
	internal TextPointer? GetContentStart()
	{
		// With no PageNode this element was either not laid out yet or has no content overflowed from
		// its master, and overflow elements have no content of their own.
		// If the master has no TextContainer it would not overflow here, so returning null is enough.
		if (_pPageNode is null || _pMaster?.Blocks.GetTextContainer() is not { } container)
		{
			return null;
		}

		// ContentStart always has forward gravity; backward gravity would belong in the previous link.
		var textPosition = new PlainTextPosition(container, GetContentStartPosition(), TextGravity.LineForwardCharacterForward);
		return TextPointer.CreateInstanceWithInternalPointer(textPosition);
	}

	// CRichTextBlockOverflow::GetContentEnd
	internal TextPointer? GetContentEnd()
	{
		if (_pPageNode is null || _pMaster?.Blocks.GetTextContainer() is not { } container)
		{
			return null;
		}

		// ContentEnd is the position just after the end of content. With a break the gravity is backward
		// (the forward-gravity position lives in the next link); without one it is forward.
		var contentEndPosition = GetContentEndPosition();
		var gravity = _pBreak is null ? TextGravity.LineForwardCharacterForward : TextGravity.LineForwardCharacterBackward;

		var textPosition = new PlainTextPosition(container, contentEndPosition, gravity);
		return TextPointer.CreateInstanceWithInternalPointer(textPosition);
	}

	internal uint GetContentStartPosition()
	{
		if (_pPageNode is not null &&
			!_pPageNode.IsMeasureDirty() &&
			!_pPageNode.IsArrangeDirty())
		{
			MUX_ASSERT(_pMaster is not null);
			return _pTextView!.GetContentStartPosition();
		}
		return 0;
	}

	// Uno: GetContentStartPosition() + GetContentLength(), without mapping the start a second time.
	internal uint GetContentEndPosition()
	{
		if (_pPageNode is not null &&
			!_pPageNode.IsMeasureDirty() &&
			!_pPageNode.IsArrangeDirty())
		{
			if (OverflowContentTarget is null)
			{
				if (_pMaster!.Blocks.GetTextContainer() is { } container)
				{
					container.GetPositionCount(out var containerLength);
					return containerLength;
				}

				return GetContentStartPosition();
			}

			return _pTextView!.GetContentEndPosition();
		}

		return 0;
	}

	internal uint GetContentLength()
	{
		if (_pPageNode is not null &&
			!_pPageNode.IsMeasureDirty() &&
			!_pPageNode.IsArrangeDirty())
		{
			// If there is no overflow target, content extends to the end of the master's TextContainer;
			// otherwise return only the content that fits on this page.
			MUX_ASSERT(_pMaster is not null);
			if (OverflowContentTarget is null)
			{
				if (_pMaster!.Blocks.GetTextContainer() is { } container)
				{
					uint contentStart = GetContentStartPosition();
					container.GetPositionCount(out var containerLength);
					MUX_ASSERT(containerLength >= contentStart);
					return containerLength - contentStart;
				}
			}
			else
			{
				return _pTextView!.GetContentLength();
			}
		}

		return 0;
	}

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::MeasureOverride
	//
	//------------------------------------------------------------------------
	protected override Size MeasureOverride(Size availableSize)
	{
		Size desiredSize = default;

		RichTextBlock.MeasureDirtyEmbeddedElements(this);

		SetupLinkedBlockLayout();

		// Always use the RichTextBlockBreak object to retrieve the old page break.
		BlockNodeBreak? oldPageBreak = _pBreak?.GetBlockBreak();

		if (_pPageNode is not null)
		{
			// We shouldn't be able to create a page node without a previous link.
			MUX_ASSERT(_pPreviousLink is not null);

			if (IsPreviousBreakValid())
			{
				RichTextBlockBreak? pPreviousBreak = GetPreviousBreak();
				if (pPreviousBreak is not null)
				{
					// No RichTextBlockBreak should exist without a block break from the BlockLayoutEngine.
					MUX_ASSERT(pPreviousBreak.GetBlockBreak() is not null);
					oldPageBreak = _pPageNode.GetBreak();
					_pPageNode.Measure(availableSize, (uint)MaxLines, 0.0f, false, false, true, pPreviousBreak.GetBlockBreak(), out _);
					desiredSize = _pPageNode.GetDesiredSize();

					// If PageNode bypasses Measure its break will be exactly the same and there's no need to notify
					// overflow elements. Otherwise update the container's break and set it, notifying overflows.
					if (_pPageNode.GetBreak() is not null)
					{
						if (!ReferenceEquals(_pPageNode.GetBreak(), oldPageBreak))
						{
							SetBreak(new RichTextBlockBreak(_pPageNode.GetBreak()));
						}
					}
					else
					{
						// NOTE (Uno): WinUI checks only the page's old break. A new page has none, while this element can
						// still hold the break of its previous page, or one that is no longer valid.
						if (_pBreak is not null || !_isBreakValid)
						{
							SetBreak(null);
						}
					}
				}
				else
				{
					// There's no content here - delete the page node.
					DeletePageNode();
					SetBreak(null);
				}
			}
		}

		if (GetUseLayoutRounding())
		{
			var plateauScale = RootScale.GetRasterizationScaleForElement(this);
			desiredSize.Width = ((int)Math.Ceiling(desiredSize.Width * plateauScale)) / plateauScale;
			desiredSize.Height = ((int)Math.Ceiling(desiredSize.Height * plateauScale)) / plateauScale;
		}

		BlockLayoutHelpers.OnBaselineElementMeasured(this);
		return desiredSize;
	}

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::ArrangeOverride
	//
	//------------------------------------------------------------------------
	protected override Size ArrangeOverride(Size finalSize)
	{
		Visual.Compositor.InvalidateRender(Visual);

		Size renderSize = default;
		var drawn = false;

		if (_pPageNode is not null && !_pPageNode.IsMeasureDirty())
		{
			_pPageNode.Arrange(finalSize);
			renderSize = _pPageNode.GetRenderSize();

			// The lines the page node records are painted by the visual.
			drawn = !_pPageNode.IsDrawBypassed();
			_pPageNode.Draw(false);
			UpdateIsTextTrimmed();
		}

		// If we lose the page node and text was previously trimmed, account for it not being trimmed anymore.
		if (_pPageNode is null && IsTextTrimmed)
		{
			SetIsTextTrimmed(false);
		}

		// Return the larger of render size and finalSize so content is positioned/clipped correctly.
		var newFinalSize = new Size(
			Math.Max(finalSize.Width, renderSize.Width),
			Math.Max(finalSize.Height, renderSize.Height));

		base.ArrangeOverride(finalSize);
		// A long page is recorded in bands, laid out here, outside the render walk.
		RichTextPageLines.UpdateBands(this, Visual, _pPageNode, _pMaster, drawn, newFinalSize.Width);
		return newFinalSize;
	}

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::SetupLinkedBlockLayout
	//
	//  Queries the master for the block layout engine necessary for layout.
	//
	//------------------------------------------------------------------------
	private void SetupLinkedBlockLayout()
	{
		// If there is no existing page node, use the master's block layout engine to create one.
		if (_pPageNode is null)
		{
			if (_pMaster is null &&
				_pPreviousLink is not null)
			{
				// The previous link either has or is a master. Don't ever look further than the previous link.
				if (_pPreviousLink.IsMaster())
				{
					_pMaster = (RichTextBlock)_pPreviousLink;
				}
				else
				{
					_pMaster = ((RichTextBlockOverflow)_pPreviousLink).GetMaster();
				}

				// CRichTextBlockOverflow::SetupLinkedBlockLayout takes the master's cursor.
				UpdateProtectedCursor();
			}

			// A selectable master's column recognizes holds for the master's manager (CRichTextBlockOverflow::OnHolding).
			if (_pMaster is { IsTextSelectionEnabled: true })
			{
				EnableHoldGesture();
			}

			if (_pMaster is not null &&
				_pMaster.GetBlockLayoutEngine() is { } engine &&
				_pMaster.Blocks is not null)
			{
				_pPageNode = (PageNode)engine.CreatePageNode(_pMaster.Blocks, this);
			}
		}

		// If there is a valid PageNode there is content that will be laid out. Create a TextView.
		if (_pPageNode is not null &&
			_pTextView is null)
		{
			_pTextView = new RichTextBlockView(_pPageNode, this);
		}
	}

	private bool IsPreviousBreakValid() => _pPreviousLink?.IsBreakValid() ?? false;

	private RichTextBlockBreak? GetPreviousBreak() => _pPreviousLink?.GetBreak() as RichTextBlockBreak;

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::SetBreak
	//
	//------------------------------------------------------------------------
	private void SetBreak(RichTextBlockBreak? pBreak)
	{
		bool hasBreak = _pBreak is not null;
		bool hasNewBreak = pBreak is not null;

		_pBreak = pBreak;
		_isBreakValid = true;

		if (hasBreak != hasNewBreak)
		{
			// HasOverflowContent returns (_pBreak != null); fire the change when it flips.
			SetHasOverflowContent(hasNewBreak);
		}

		// Notify the next link that the break has been updated.
		if (OverflowContentTarget is not null)
		{
			((ILinkedTextContainer)OverflowContentTarget).PreviousBreakUpdated(this);
		}
	}

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::UpdateIsTextTrimmed
	//
	//------------------------------------------------------------------------
	private void UpdateIsTextTrimmed()
	{
		bool isTrimmed = false;

		for (var blockChild = _pPageNode?.GetFirstChild(); blockChild is not null; blockChild = blockChild.GetNext())
		{
			if (blockChild is ParagraphNode paragraphNode && paragraphNode.GetHasTrimmedLine())
			{
				isTrimmed = true;
				break;
			}
		}

		SetIsTextTrimmed(isTrimmed);
	}

	private protected override void OnUnloaded()
	{
		base.OnUnloaded();
		TextBandHost.Find(Visual)?.DiscardRecordings();
	}

	// The column shows the master's content, so it paints the master's highlighters and selection over its own slice.
	internal void Draw(in Visual.PaintingSession session)
	{
		if (_pMaster is { } master && TextBandHost.Find(Visual) is null) // else its bands draw the page
		{
			RichTextPagePainter.Paint(this, _pPageNode, master, session);
		}
	}

	// the entire body of the overflow is considered hit-testable
	internal override bool HitTest(Point point)
	{
		var transform = GetTransform(this, (UIElement)this.GetParent());
		var success = Matrix3x2.Invert(transform, out var inverted);
		return success && inverted.Transform(LayoutSlotWithMarginsAndAlignments).Contains(point);
	}

	/// <summary>
	/// Skia Visual for RichTextBlockOverflow rendering.
	/// </summary>
	internal sealed class RichTextBlockOverflowVisual : ContainerVisual
	{
		private readonly WeakReference<RichTextBlockOverflow> _owner;

		public RichTextBlockOverflowVisual(Compositor compositor, RichTextBlockOverflow owner) : base(compositor)
		{
			_owner = new WeakReference<RichTextBlockOverflow>(owner);
		}

		internal override void Paint(in PaintingSession session)
		{
			if (_owner.TryGetTarget(out var owner))
			{
				owner.Draw(in session);
			}
		}

		internal override bool CanPaint() => true;
	}

	// Chain-walking invalidation / selection-notify helpers for the linked overflow chain. These mirror
	// the static CRichTextBlockOverflow helpers that propagate down the m_pOverflowTarget chain
	// non-recursively.

	// Mirrors the OverflowContentTarget special-case in CRichTextBlockOverflow::SetValue: detach the old next
	// link, set the new one, and re-resolve. Driven from the OverflowContentTarget changed callback.
	partial void OnOverflowContentTargetChangedPartial(RichTextBlockOverflow oldTarget, RichTextBlockOverflow newTarget)
	{
		// Notify the next link that the previous link (this) has been detached, then attach the new one.
		if (oldTarget is not null)
		{
			((ILinkedTextContainer)oldTarget).PreviousLinkDetached(this);
		}

		if (newTarget is not null)
		{
			((ILinkedTextContainer)newTarget).PreviousLinkAttached(this);
		}

		// Switching the target between null and non-null may affect paragraph-ellipsis (trimming) rendering;
		// invalidate arrange so it can be updated. Breaks are never affected.
		InvalidateContentArrange();
		InvalidateArrange();
	}

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::ValidateNextLink
	//
	//  Checks for cycles in linked overflow elements.
	//
	//------------------------------------------------------------------------
	private bool ValidateNextLink(ILinkedTextContainer pNewNext)
	{
		var cycleDetected = false;

		ILinkedTextContainer? pPrevious = this;
		while (pPrevious is not null)
		{
			if (ReferenceEquals(pPrevious, pNewNext))
			{
				cycleDetected = true;
				break;
			}

			pPrevious = pPrevious.GetPrevious();
		}

		return !cycleDetected;
	}

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::InvalidateContent
	//
	//------------------------------------------------------------------------
	private void InvalidateContent(bool clearCachedLinks)
	{
		// Invalidate content for the block layout engine, which invalidates all layout as well.
		_pPageNode?.InvalidateContent();

		// TODO Uno (Stage 9 overflow): clearCachedLinks resets the cached hyperlink hit-test state
		// (m_currentLink / m_pressedHyperlink) once overflow hyperlink hit-testing is wired.

		// NOTE (Uno): WinUI leaves the break valid here. It holds the layout of the old text, so a next element that is
		// measured before this one would format from it. It waits for the new break instead.
		_isBreakValid = false;

		InvalidateMeasure();
	}

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::InvalidateContentMeasure
	//
	//------------------------------------------------------------------------
	private void InvalidateContentMeasure()
	{
		// Invalidate measure for the block layout engine, which invalidates arrange as well.
		_pPageNode?.InvalidateMeasure();

		_isBreakValid = false;

		InvalidateMeasure();
	}

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::InvalidateContentArrange
	//
	//------------------------------------------------------------------------
	private void InvalidateContentArrange()
	{
		_pPageNode?.InvalidateArrange();

		InvalidateArrange();
	}

	// A hosted element's baseline moved while its size stayed (BlockLayoutHelpers.OnBaselineElementMeasured).
	internal void OnEmbeddedElementMeasured(UIElement child)
	{
		if (_pPageNode?.IsHostedBaselineStale(child) == true)
		{
			OnChildDesiredSizeChanged(child);
		}
	}

	//------------------------------------------------------------------------
	//
	//  RichTextBlockOverflow::ResetMaster
	//
	//  Resets master and deletes the existing page node, since it was created
	//  using the previous master's BLE.
	//
	//------------------------------------------------------------------------
	// CRichTextBlockOverflow::OnChildDesiredSizeChanged
	private protected override void OnChildDesiredSizeChanged(UIElement child)
	{
		_pPageNode?.OnChildDesiredSizeChanged(child);
		_isBreakValid = false;
		base.OnChildDesiredSizeChanged(child);
	}

	private void ResetMaster()
	{
		_pMaster = null;
		UpdateProtectedCursor();
		DeletePageNode();
	}

	// delete m_pPageNode; delete m_pTextView; - the render data built from the page goes with it, its bands too.
	private void DeletePageNode()
	{
		if (TextBandHost.Find(Visual) is { } bands)
		{
			bands.Release();
			Visual.Compositor.InvalidateRender(Visual);
		}
		_pPageNode?.Dispose();
		_pPageNode = null;
		_pTextView = null;
	}

	// Static helpers: propagate invalidation/reset/selection through the full chain of overflow links,
	// starting at pFirst, non-recursively.

	internal static void InvalidateAllOverflowContent(RichTextBlockOverflow? pFirst, bool clearCachedLinks)
	{
		for (var pOverflow = pFirst; pOverflow is not null; pOverflow = pOverflow.OverflowContentTarget)
		{
			pOverflow.InvalidateContent(clearCachedLinks);
		}
	}

	internal static void InvalidateAllOverflowContentMeasure(RichTextBlockOverflow? pFirst)
	{
		for (var pOverflow = pFirst; pOverflow is not null; pOverflow = pOverflow.OverflowContentTarget)
		{
			pOverflow.InvalidateContentMeasure();
		}
	}

	internal static void InvalidateAllOverflowContentArrange(RichTextBlockOverflow? pFirst)
	{
		for (var pOverflow = pFirst; pOverflow is not null; pOverflow = pOverflow.OverflowContentTarget)
		{
			pOverflow.InvalidateContentArrange();
		}
	}

	internal static void InvalidateAllOverflowRender(RichTextBlockOverflow? pFirst)
	{
		for (var pOverflow = pFirst; pOverflow is not null; pOverflow = pOverflow.OverflowContentTarget)
		{
			pOverflow.Visual.Compositor.InvalidateRender(pOverflow.Visual);
		}
	}

	private static void ResetAllOverflowMasters(RichTextBlockOverflow? pFirst)
	{
		for (var pOverflow = pFirst; pOverflow is not null; pOverflow = pOverflow.OverflowContentTarget)
		{
			pOverflow.ResetMaster();
		}
	}

	// CRichTextBlockOverflow::NotifyAllOverflowContentSelectionChanged
	internal static void NotifyAllOverflowContentSelectionChanged(
		RichTextBlockOverflow? pFirst,
		uint previousSelectionStartOffset,
		uint previousSelectionEndOffset,
		uint newSelectionStartOffset,
		uint newSelectionEndOffset)
	{
		// Uno: each element hands its content's end to the next, whose content starts there.
		(uint End, uint EndNode)? previous = null;
		for (var pOverflow = pFirst; pOverflow is not null; pOverflow = pOverflow.OverflowContentTarget)
		{
			previous = pOverflow.OnSelectionChanged(previousSelectionStartOffset, previousSelectionEndOffset, newSelectionStartOffset, newSelectionEndOffset, previous);
		}
	}

	// CRichTextBlockOverflow::NotifyAllOverflowContentSelectionVisibilityChanged
	internal static void NotifyAllOverflowContentSelectionVisibilityChanged(RichTextBlockOverflow? pFirst, uint selectionStartOffset, uint selectionEndOffset)
	{
		for (var pOverflow = pFirst; pOverflow is not null; pOverflow = pOverflow.OverflowContentTarget)
		{
			pOverflow.OnSelectionVisibilityChanged(selectionStartOffset, selectionEndOffset);
		}
	}

	// Selection changed notification from the master's TextSelectionManager. Determines whether this element
	// is affected by the change (newly/previously selected) and invalidates its render if so.
	// Uno: given the previous element's content end and the node position it maps from, returns this element's for the
	// next one; where this page starts at that node, that end is this content's start, which needn't be mapped again.
	internal (uint End, uint EndNode)? OnSelectionChanged(
		uint previousSelectionStartOffset,
		uint previousSelectionEndOffset,
		uint newSelectionStartOffset,
		uint newSelectionEndOffset,
		(uint End, uint EndNode)? previous = null)
	{
		var laidOut = _pPageNode is not null && !_pPageNode.IsMeasureDirty() && !_pPageNode.IsArrangeDirty();
		uint contentStart = previous is { } known && laidOut && _pPageNode!.GetStartPosition() == known.EndNode
			? known.End
			: GetContentStartPosition();
		uint contentEnd = GetContentEndPosition();

		bool selected = newSelectionStartOffset < contentEnd && newSelectionEndOffset >= contentStart;
		bool unSelected = previousSelectionStartOffset < contentEnd && previousSelectionEndOffset >= contentStart;

		if (selected || unSelected)
		{
			Visual.Compositor.InvalidateRender(Visual);
		}

		return laidOut && OverflowContentTarget is not null
			? (contentEnd, _pPageNode!.GetStartPosition() + _pPageNode.GetContentLength())
			: null;
	}

	internal void OnSelectionVisibilityChanged(uint selectionStartOffset, uint selectionEndOffset)
	{
		uint contentStart = GetContentStartPosition();
		uint contentEnd = GetContentEndPosition();

		if (selectionStartOffset < contentEnd && selectionEndOffset >= contentStart)
		{
			Visual.Compositor.InvalidateRender(Visual);
		}
	}
}
