// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// MUX Reference TextBlock.cpp (EnsureTextSelectionManager, OnSelectionChanged, OnSelectionVisibilityChanged, Select,
// SelectAll), tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Xaml.Media;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

partial class TextBlock : ITextSelectionManagerOwner, ITextSelectionFlyoutOwner
{
	/// <summary>
	/// Occurs when the text selection has changed.
	/// </summary>
	public event RoutedEventHandler? SelectionChanged;

	private TextSelectionManager? SelectionManager => _selectionState?.Manager;

	internal TextSelectionManager? SelectionManagerForTesting => SelectionManager;

	// CTextBlock::GetSelectionManager: a selectable block has one; Uno creates it on first use.
	internal TextSelectionManager? GetSelectionManager() => EnsureSelectionManager();

	private TextSelectionFlyoutController FlyoutController
	{
		get
		{
			var state = EnsureSelectionState();
			return state.FlyoutController ??= new(this, this);
		}
	}

	// CTextBlock::EnsureTextSelectionManager: created for a selectable block, on its first selection input or query. An
	// editor's display block has no view, so it never gets one: its editor owns its selection.
	private TextSelectionManager? EnsureSelectionManager()
	{
		if (!IsTextSelectionEnabled || EnsureTextView() is not { } view)
		{
			return null;
		}

		var state = EnsureSelectionState();
		if (state.Manager is null)
		{
			state.Manager = TextSelectionManager.Create(this, Inlines, this);
			state.Manager.TextViewChanged(null, view);
		}

		return state.Manager;
	}

	// SetTextToInlineCollection: the whole content is replaced, so the selection and any gesture in progress go with it.
	private void DestroySelectionManager()
	{
		if (_selectionState is { Manager: not null } state)
		{
			TextSelectionManager.Destroy(ref state.Manager);
		}
	}

	// CTextBlock::OnContentChanged: an inline's text or the inline structure changed, so the selection's positions may no
	// longer exist. The selection collapses without a SelectionChanged.
	private void ClearSelectionOnContentChanged()
	{
		if (SelectionManager?.GetTextSelection() is { } selection)
		{
			selection.Select(0, 0, TextGravity.LineForwardCharacterBackward);
		}
	}

	#region ITextSelectionManagerOwner

	ITextView? ITextSelectionManagerOwner.GetTextView() => EnsureTextView();

	void ITextSelectionManagerOwner.OnSelectionChanged(
		uint previousSelectionStartOffset,
		uint previousSelectionEndOffset,
		uint newSelectionStartOffset,
		uint newSelectionEndOffset)
	{
		// The manager reports text container offsets; the selection the block draws is in characters.
		if (EnsureTextView() is { } view)
		{
			Selection = new Range(view.GetCharacterIndex((int)newSelectionStartOffset), view.GetCharacterIndex((int)newSelectionEndOffset));
		}

		// CTextBlock::OnSelectionChanged -> RaiseSelectionChangedEvent queues the event: native WinUI raises it after
		// the call that changed the selection returns.
		if (SelectionChanged is not null)
		{
			_ = DispatcherQueue.TryEnqueue(() => SelectionChanged?.Invoke(this, new RoutedEventArgs(this)));
		}

		if (AutomationPeer.ListenerExistsHelper(AutomationEvents.TextPatternOnTextSelectionChanged) && GetOrCreateAutomationPeer() is { } peer)
		{
			peer.RaiseAutomationEvent(AutomationEvents.TextPatternOnTextSelectionChanged);
		}
	}

	void ITextSelectionManagerOwner.OnSelectionVisibilityChanged(uint selectionStartOffset, uint selectionEndOffset)
		=> UpdateSelectionRendering();

	bool ITextSelectionManagerOwner.IsFocused => IsFocused;

	bool ITextSelectionManagerOwner.Focus(FocusState focusState) => Focus(focusState);

	bool ITextSelectionManagerOwner.CanSelectText => IsTextSelectionEnabled;

	void ITextSelectionManagerOwner.InvalidateRender() => InvalidateSelection();

	// One text control at a time keeps a selection in WinUI's core; that bookkeeping isn't ported, as on RichTextBlock.
	void ITextSelectionManagerOwner.SetLastSelectedTextElement() { }
	void ITextSelectionManagerOwner.ClearLastSelectedTextElement() { }

	bool ITextSelectionManagerOwner.IsHighContrast => false;

	SolidColorBrush ITextSelectionManagerOwner.GetSystemTextSelectionBackgroundBrush()
		=> SelectionHighlightColor ?? DefaultBrushes.SelectionHighlightColor;

	SolidColorBrush ITextSelectionManagerOwner.GetSystemTextSelectionForegroundBrush()
		=> DefaultBrushes.SelectedTextForegroundColor;

	SolidColorBrush ITextSelectionManagerOwner.GetSystemColorWindowBrush()
		=> DefaultBrushes.SelectedTextForegroundColor;

	void ITextSelectionManagerOwner.RaiseContextMenuOpening(Point worldPoint, bool isSelectionEmpty)
		=> ContextMenuOpening?.Invoke(this, new ContextMenuEventArgs(worldPoint.X, worldPoint.Y));

	void ITextSelectionManagerOwner.QueueUpdateSelectionFlyoutVisibility()
		=> FlyoutController.OnManagerQueued(SelectionManager?.LastInputDeviceType);

	void ITextSelectionManagerOwner.CloseSelectionFlyoutIfOpen() => SelectionFlyout?.Hide();

	bool ITextSelectionManagerOwner.ShouldForceFocusedVisualState() => ShouldForceFocusedVisualState();

	bool ITextSelectionManagerOwner.TryGetLastPointerPosition(out Point worldPosition)
	{
		worldPosition = TransformToVisual(null).TransformPoint(_selectionState?.FlyoutController?.LastPointerPosition ?? default);
		return true;
	}

	void ITextSelectionManagerOwner.ShowGrippers(bool animate) => ShowGrippers();

	// A handle the finger holds stays up: the drag that holds it ends with its own release.
	void ITextSelectionManagerOwner.HideGrippers(bool animate)
	{
		if (!AreGrippersBeingManipulated)
		{
			HideGrippers();
		}
	}

	void ITextSelectionManagerOwner.EnsureGrippers() { }

	void ITextSelectionManagerOwner.ReleaseGrippers() => HideGrippers();

	void ITextSelectionManagerOwner.UpdateGripperPositions()
	{
		if (_grippersShown)
		{
			_gripperPresenter?.Update();
		}
	}

	bool ITextSelectionManagerOwner.AreGrippersBeingManipulated => AreGrippersBeingManipulated;

	private bool AreGrippersBeingManipulated => _gripperPresenter?.IsManipulated ?? false;

	#endregion

	#region ITextSelectionFlyoutOwner

	FlyoutBase? ITextSelectionFlyoutOwner.SelectionFlyout => SelectionFlyout;

	(int Start, int End) ITextSelectionFlyoutOwner.FlyoutSelection
		=> (global::System.Math.Min(Selection.start, Selection.end), global::System.Math.Max(Selection.start, Selection.end));

	TextSelectionManager? ITextSelectionFlyoutOwner.FlyoutSelectionManager => SelectionManager;

	#endregion
}
