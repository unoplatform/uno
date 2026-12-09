// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// MUX Reference TextBlock.cpp (GetContentStart/End, GetSelectionStart/End, Select, EnsureTextBlockView),
// TextBlock_Partial.cpp (ContentStart/End, SelectionStart/End, Select), tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using System;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Documents.RichTextServices;

namespace Microsoft.UI.Xaml.Controls;

partial class TextBlock : ITextViewHost
{
	/// <summary>
	/// Gets a TextPointer that represents the start of content in the TextBlock.
	/// </summary>
	public TextPointer ContentStart => GetContentStart()!;

	/// <summary>
	/// Gets a TextPointer that represents the end of content in the TextBlock.
	/// </summary>
	public TextPointer ContentEnd => GetContentEnd()!;

	/// <summary>
	/// Gets a TextPointer that represents the start of the current selection, or null without a selection.
	/// </summary>
	public TextPointer? SelectionStart => GetSelectionEdge(isEnd: false);

	/// <summary>
	/// Gets a TextPointer that represents the end of the current selection, or null without a selection.
	/// </summary>
	public TextPointer? SelectionEnd => GetSelectionEdge(isEnd: true);

	/// <summary>
	/// Selects the content between two positions.
	/// </summary>
	public void Select(TextPointer start, TextPointer end)
	{
		// TextBlock::SelectImpl guards both pointers with IFCPTR (E_POINTER).
		ArgumentNullException.ThrowIfNull(start);
		ArgumentNullException.ThrowIfNull(end);

		// CTextBlock::Select
		if (start.IsValid() && end.IsValid() && IsTextSelectionEnabled && EnsureTextView() is { } view)
		{
			var anchorPosition = start.GetPlainTextPosition();
			var movingPosition = end.GetPlainTextPosition();
			anchorPosition.GetOffset(out var anchor);
			movingPosition.GetOffset(out var moving);

			// TextSelectionManager::Select fails with E_UNEXPECTED, as on RichTextBlock.
			var container = (ITextContainer)Inlines;
			if (!TextBoxHelpers.VerifyPositionPair(container, anchor, moving) ||
				anchorPosition.GetTextContainer() != container ||
				movingPosition.GetTextContainer() != container)
			{
				throw new InvalidOperationException("The positions must be ordered and belong to this element's text container.");
			}

			var selection = new Range(view.GetCharacterIndex((int)anchor), view.GetCharacterIndex((int)moving));
			Selection = selection;

			// WinUI's selection keeps the positions it was given, so SelectionStart and SelectionEnd return them.
			EnsureSelectionState().SelectedPositions = (anchor, moving, selection);
		}
	}

	ITextView? ITextViewHost.GetTextView() => EnsureTextView();

	// Laid-out text is the engine's; only the placeholder a block holds before its first measure is a ParsedText.
	internal bool HasTextLayout => ParsedText is not Microsoft.UI.Xaml.Documents.ParsedText;

	// CTextBlock::EnsureTextBlockView: the view exists once something asks for positions or rects. An editor's display
	// block maps its own positions and never has one.
	private TextBlockView? EnsureTextView()
	{
		if (OwningTextBox is not null)
		{
			return null;
		}

		var state = EnsureSelectionState();
		return state.View ??= new TextBlockView(this);
	}

	// CTextBlock::GetContentStart
	private TextPointer? GetContentStart()
	{
		// DeferredCreateInlineCollection: a block filled through Text gets the Run that holds its text.
		var container = Inlines;
		EnsureTextView();

		// TextBlock always starts at 0.
		var textPosition = new PlainTextPosition(container, 0, TextGravity.LineForwardCharacterBackward);
		return TextPointer.CreateInstanceWithInternalPointer(textPosition);
	}

	// CTextBlock::GetContentEnd
	private TextPointer? GetContentEnd()
	{
		var container = Inlines;
		EnsureTextView();

		container.GetPositionCount(out var contentEndPosition);
		var textPosition = new PlainTextPosition(container, contentEndPosition, TextGravity.LineForwardCharacterForward);
		return TextPointer.CreateInstanceWithInternalPointer(textPosition);
	}

	// CTextBlock::GetSelectionStart / GetSelectionEnd: null until the block has a selection manager. WinUI creates it when it
	// first draws a selectable block (RenderBackplateIfRequired), so a selectable block that is laid out has one.
	private TextPointer? GetSelectionEdge(bool isEnd)
	{
		if (!IsTextSelectionEnabled || !HasTextLayout || EnsureTextView() is not { } view)
		{
			return null;
		}

		int position;
		if (_selectionState?.SelectedPositions is { } selected && selected.Selection == Selection)
		{
			position = (int)(isEnd ? selected.End : selected.Start);
		}
		else
		{
			var (start, end) = (Math.Min(Selection.start, Selection.end), Math.Max(Selection.start, Selection.end));
			position = view.GetAdjustedPosition(isEnd ? end : start);
		}

		var gravity = isEnd ? TextGravity.LineBackwardCharacterBackward : TextGravity.LineForwardCharacterForward;
		return TextPointer.CreateInstanceWithInternalPointer(new PlainTextPosition(Inlines, (uint)position, gravity));
	}
}
