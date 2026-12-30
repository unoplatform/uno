// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ParagraphTextSource.h, ParagraphTextSource.cpp, tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents.RichTextServices;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI.Dispatching;
using Windows.UI.Text;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace Microsoft.UI.Xaml.Documents.BlockLayout;

//---------------------------------------------------------------------------
//
//  ParagraphTextSource
//
//  TextSource for Paragraph element. Can also be used for TextBlock since
//  both Paragraph and TextBlock are based on InlineCollection content model.
//
//---------------------------------------------------------------------------
// NOTE (Uno): ParagraphTextSource must implement BOTH the WinUI TextSource contract
// AND the Uno-specific IUnicodeParagraphSource bridge that feeds the UnicodeText
// engine (UnicodeTextFormatter lays the paragraph out from its leaf inlines).
internal sealed class ParagraphTextSource : TextSource, IUnicodeParagraphSource
{
#pragma warning disable IDE0051 // Unused here as well, kept for 1:1 parity with ParagraphTextSource.cpp
	private const char UNICODE_CARRIAGE_RETURN = '\u000D';
	private const char UNICODE_LINE_FEED = '\u000A';
	private const char UNICODE_CHARACTER_TABULATION = '\u0009';
	private const char UNICODE_PARAGRAPH_SEPARATOR = '\u2029';
	private static bool IS_TRAILING_SURROGATE(char c) => char.IsLowSurrogate(c);
#pragma warning restore IDE0051

	private readonly Paragraph? m_pParagraph;
	private readonly FrameworkElement m_pContentOwner;
	private ParagraphNode? m_pParagraphNode;
	private Task? m_pendingDefaultFontLoad;

	// Creates an instance of this ParagraphTextSource. If the owning control is
	// a TextBlock, pContent may be null since the TextBlock acts as a paragraph in this case.
	public ParagraphTextSource(
		Paragraph? pParagraph,
		FrameworkElement pContentOwner)
	{
		m_pParagraph = pParagraph;
		m_pContentOwner = pContentOwner;
		m_pParagraphNode = null;
	}

	//---------------------------------------------------------------------------
	//
	//  Member:
	//      ParagraphTextSource::GetTextRun
	//
	//  Synopsis:
	//      Fetches one run of text.
	//
	//---------------------------------------------------------------------------
	public override TextRun GetTextRun(uint characterIndex)
		// TODO Uno (Stage 4): WinUI backing-store run model. The UnicodeText formatter lays out
		// the whole paragraph from IUnicodeParagraphSource.GetLeafInlines, so GetTextRun is not
		// exercised yet; the faithful port lands with the element model (ITextContainer/GetRun).
		=> throw new NotSupportedException("ParagraphTextSource.GetTextRun is not yet ported; the formatter uses IUnicodeParagraphSource.");

	//---------------------------------------------------------------------------
	//
	//  Member:
	//      ParagraphTextSource::GetEmbeddedElementHost
	//
	//  Synopsis:
	//      Get the embedded element host for TextSource in the current
	//      formatting context.
	//
	//---------------------------------------------------------------------------
	public override IEmbeddedElementHost? GetEmbeddedElementHost() => m_pParagraphNode!.GetEmbeddedElementHost();

	//---------------------------------------------------------------------------
	//
	//  Member:
	//      ParagraphTextSource::SetParagraphNode
	//
	//  Synopsis:
	//      Sets the embedded element host for TextSource in the current
	//      formatting context.
	//
	//---------------------------------------------------------------------------
	public void SetParagraphNode(ParagraphNode pNode) => m_pParagraphNode = pNode;

	// Checks if a position is within a surrogate pair or CRLF sequence.
	public static bool IsInSurrogateCRLF(
		InlineCollection inlines,
		uint characterIndex)
	{
		uint length = 0;
		ReadOnlyMemory<char> pCharacters = default;
		uint runLength = 0;
		bool isInSurrogateCRLF = false;

		// TODO Uno (integrate): CInlineCollection::GetPositionCount / GetRun.
		inlines.GetPositionCount(out length);
		MUX_ASSERT(characterIndex <= length);

		inlines.GetRun(characterIndex, out _, out _, out _, out _, out pCharacters, out runLength);
		if (!pCharacters.IsEmpty &&
			runLength > 0)
		{
			if (IS_TRAILING_SURROGATE(pCharacters.Span[0]))
			{
				isInSurrogateCRLF = true;
			}
			else if (pCharacters.Span[0] == UNICODE_LINE_FEED && characterIndex > 0)
			{
				// There's a LF here.  Go back one character and look for CR.
				ReadOnlyMemory<char> pLookForCR = default;
				uint cLookForCR = 0;

				inlines.GetRun(characterIndex - 1, out _, out _, out _, out _, out pLookForCR, out cLookForCR);
				if (cLookForCR > 0
					&& !pLookForCR.IsEmpty
					&& pLookForCR.Span[0] == UNICODE_CARRIAGE_RETURN)
				{
					// We are in the middle of a CR+LF sequence.
					isInSurrogateCRLF = true;
				}
			}
		}
		return isInSurrogateCRLF;
	}

	//---------------------------------------------------------------------------
	//
	//  Member:
	//      ParagraphTextSource::IsInSurrogateCRLF
	//
	//  Synopsis:
	//      Checks if a position is within a surrogate pair or CRLF sequence.
	//
	//---------------------------------------------------------------------------
	public bool IsInSurrogateCRLF(uint characterIndex)
	{
		InlineCollection? pInlines = null;

		// m_pParagraph can be NULL for a content-free RichTextBlock or for a TextBlock.
		// For the TextBlock case, use the TextBlock's InlineCollection. For empty RichTextBlock, inlines should be considered NULL for this logic.
		if (m_pParagraph != null)
		{
			pInlines = m_pParagraph.Inlines;
		}
		else if (m_pContentOwner is TextBlock pTextBlock)
		{
			pInlines = pTextBlock.Inlines;
		}

		if (pInlines != null)
		{
			return IsInSurrogateCRLF(pInlines, characterIndex);
		}
		return false;
	}

	//---------------------------------------------------------------------------
	//
	//  Member:
	//      ParagraphTextSource::SplitAtFormatControlCharacter
	//
	//  Synopsis:
	//      Checks for formatting control characters requiring special runs:
	//      CR/LF/Tab and splits the content, creating a run for the control
	//      character.
	//
	//---------------------------------------------------------------------------
	// (removed) run-model helper — Stage 4


	// (removed) run-model helper — Stage 4


	//---------------------------------------------------------------------------
	//
	//  Member:
	//      ParagraphTextSource::GetDirectionalControl
	//
	//  Synopsis:
	//      Gets DirectionalControl change caused by a TextElement if it has a flow direction different than
	//      its parent TextElement.
	//
	//---------------------------------------------------------------------------
	// (removed) run-model helper — Stage 4


	//---------------------------------------------------------------------------
	//
	//  Member:
	//      ParagraphTextSource::GetFontContext
	//
	//---------------------------------------------------------------------------
	// TODO Uno (integrate): BlockLayoutHelpers::GetFontContext — returns the CFontContext for the owner.
	// (removed) GetFontContext — run-model helper, Stage 4

	#region IUnicodeParagraphSource (Uno bridge to the UnicodeText engine)

	// NOTE (Uno): IUnicodeParagraphSource feeds the UnicodeText formatter. These members project
	// the same paragraph/inline content GetTextRun walks above into the whole-paragraph input
	// UnicodeText expects. Line stacking stays with ParagraphNode, as in WinUI.

	Inline[] IUnicodeParagraphSource.GetLeafInlines()
		=> m_pParagraph?.Inlines.TraversedTree.leafTree ?? Array.Empty<Inline>();

	// Like WinUI's LsTextLine::CalculateLineMetrics, a line with no content is as tall as a line of the
	// paragraph's default font, not FontSize tall.
	// TODO Uno: WinUI also applies TextLineBounds to this height (CCompositeFontFamily::GetTextLineBoundsMetrics).
	FontDetails IUnicodeParagraphSource.DefaultFont
	{
		get
		{
			var (details, loadedTask) = BlockLayoutHelpers.GetDefaultFont(m_pParagraph, m_pContentOwner);
			if (loadedTask.IsCompletedSuccessfully)
			{
				return loadedTask.Result;
			}

			// Like Inline.FontInfo: lay out again once the font arrives, as an empty paragraph has no run to do it.
			if (m_pendingDefaultFontLoad != loadedTask)
			{
				m_pendingDefaultFontLoad = loadedTask;
				var owner = new WeakReference<FrameworkElement>(m_pContentOwner);
				loadedTask.ContinueWith(_ => NativeDispatcher.Main.Enqueue(() =>
				{
					switch (owner.TryGetTarget(out var target) ? target : null)
					{
						case RichTextBlock richTextBlock:
							richTextBlock.OnFontLoaded();
							break;
						case TextBlock textBlock:
							textBlock.OnFontLoaded();
							break;
					}
				}));
			}

			return details;
		}
	}

	// The content owner, also for an overflow's paragraph: it is the layout engine's owner.
	UnicodeText.IFontCacheUpdateListener IUnicodeParagraphSource.FontListener
		=> (UnicodeText.IFontCacheUpdateListener)m_pContentOwner;

	Microsoft.UI.Xaml.Media.Brush? IUnicodeParagraphSource.DefaultForeground
		=> (m_pContentOwner as Microsoft.UI.Xaml.Controls.RichTextBlock)?.Foreground;

	int IUnicodeParagraphSource.ForegroundVersion
		=> (m_pContentOwner as Microsoft.UI.Xaml.Controls.RichTextBlock)?.ForegroundVersion ?? 0;

	void IUnicodeParagraphSource.OnInlinesLaidOut(Inline[] leafInlines)
	{
		if (m_pContentOwner is Microsoft.UI.Xaml.Controls.RichTextBlock owner)
		{
			TextBrushes.OnInlinesChanged(owner, leafInlines);
		}
	}

	// ParagraphNode::CanAddElement: elements are hosted only while the paragraph measures.
	bool IUnicodeParagraphSource.CanHostElements => GetEmbeddedElementHost()?.CanAddElement() ?? false;

	// Mirrors the InlineUIContainer branch of ParagraphTextSource::GetTextRun: an open-nesting
	// InlineUIContainer yields a PageHostedObjectRun, whose Format measures the child against the
	// embedded element host and caches its size and baseline on the container.
	(ObjectRun Run, ObjectRunMetrics Metrics)? IUnicodeParagraphSource.FormatInlineObject(InlineUIContainer pUIContainer, float paragraphWidth)
	{
		uint characterIndex = 0;

		foreach (var inline in ((IUnicodeParagraphSource)this).GetLeafInlines())
		{
			if (ReferenceEquals(inline, pUIContainer))
			{
				TextRunProperties pTextProperties = new(
					pUIContainer.FontInfo,
					pUIContainer.FontSize,
					(pUIContainer.TextDecorations & TextDecorations.Underline) != 0,
					(pUIContainer.TextDecorations & TextDecorations.Strikethrough) != 0,
					pUIContainer.CharacterSpacing,
					new WeakReference<DependencyObject>(pUIContainer),
					CultureInfo.CurrentCulture,
					CultureInfo.CurrentCulture);

				PageHostedObjectRun pTextRun = new(pUIContainer, characterIndex, pTextProperties);
				pTextRun.Format(this, paragraphWidth, default, out var metrics);

				return (pTextRun, metrics);
			}

			// InlineUIContainer only has 2 positions - Open/Close.
			characterIndex += inline is InlineUIContainer ? 2u : (uint)inline.GetText().Length;
		}

		return null;
	}

	#endregion
}
