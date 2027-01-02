// Portions of this files are Copyright 2013 The Flutter Authors. All rights reserved.
// Use of these portions of source code is governed by a BSD-style license that can be
// found in the THIRD-PARTY-NOTICES.md file.

// Ported to C# from https://github.com/flutter/flutter/blob/ea4cdcf39e935bb643b1294abe52c45063597caf/engine/src/flutter/shell/platform/android/io/flutter/plugin/editing/InputConnectionAdaptor.java

using System;
using Android.Content;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Uno.Foundation.Logging;

namespace Uno.UI.Runtime.Android;

/// <summary>
/// This implementation of <see cref="BaseInputConnection"/> is used
/// to bridge the Android <see cref="IInputConnection"/> in order to handle 
/// all keyboard interactions properly. Specifically, some devices handle the
/// backspace key differently and the Activity KeyDown does not report it properly.
/// 
/// Note that this implementation does not handle space bar long press yet.
/// </summary>
class TextInputConnection : BaseInputConnection
{
	private readonly View _target;
	private readonly InputMethodManager _imm;
	private readonly ObservableEditingState _editable;
	private readonly KeyboardEventHandler _keyboardHandler;
	private readonly DynamicLayout _layout;
	private readonly EditorInfo _editorInfo;

	private IImeSessionHost? _activeHost;
	private bool _endingBatch;
	private bool _duringHostStateUpdate;
	private CursorAnchorInfo.Builder? _cursorAnchorInfoBuilder;
	private bool _monitorCursorUpdate;
	private ExtractedText _extractedText = new ExtractedText();
	private ExtractedTextRequest? _extractRequest;
	private int _batchEditNestDepth;

	public delegate bool KeyboardEventHandler(KeyEvent? keyEvent);

	/// <summary>
	/// Callback invoked when the composing region changes.
	/// Parameters: composingStart, composingEnd, composingText (nullable), fullText, textChanged.
	/// Used by <see cref="AndroidImeTextBoxExtension"/> to detect composition state transitions.
	/// </summary>
	internal Action<int, int, string?, string, bool>? CompositionStateChanged { get; set; }

	public TextInputConnection(View target, EditorInfo editorInfo, KeyboardEventHandler keyboardHandler) : base(target, true)
	{
		_target = target;
		_editorInfo = editorInfo;
		_imm = (InputMethodManager?)target.Context!.GetSystemService(Context.InputMethodService)!;
		_editable = new ObservableEditingState(null, _target);
		_keyboardHandler = keyboardHandler;

		_editable.AddEditingStateListener(DidChangeEditingState);

		// We create a dummy Layout with max width so that the selection
		// shifting acts as if all text were in one line.
#pragma warning disable CA1422 // Validate platform compatibility
		_layout =
			new DynamicLayout(
				_editable,
				new TextPaint(),
				int.MaxValue,
				global::Android.Text.Layout.Alignment.AlignNormal!,
				1.0f,
				0.0f,
				false);
#pragma warning restore CA1422 // Validate platform compatibility
	}

	public override IEditable? Editable
		=> _editable;

	internal IImeSessionHost? ActiveHost
	{
		get => _activeHost;
		set
		{
			_activeHost = value;

			// The editable's change listeners call InputMethodManager.UpdateSelection, which can re-enter
			// EndBatchEdit before the selection is restored. The host is the source here, so don't echo back.
			_duringHostStateUpdate = true;
			try
			{
				_editable?.Clear();

				if (_activeHost is not null)
				{
					_editable?.Append(_activeHost.Text.Replace('\r', '\n'));
					Selection.SetSelection(
						_editable,
						_activeHost.SelectionStart,
						_activeHost.SelectionStart + _activeHost.SelectionLength);
				}
			}
			finally
			{
				_duringHostStateUpdate = false;
			}

			if (_activeHost is not null)
			{
				// Proactively send cursor position so the IME candidate window
				// is correctly positioned on the very first composition.
				SendCursorAnchorInfo();
			}
		}
	}

	internal void OnTextInputHostChanged()
	{
		if (_activeHost is not null && _editable is not null && !_endingBatch)
		{
			this.LogDebug()?.Debug($"OnActiveTextInputHostChanged: length={_activeHost.Text?.Length ?? 0}");

			UpdateEditableStateFromHost();
		}
	}

	internal (int Start, int End)? GetComposingRange()
		=> _editable.ComposingStart >= 0 && _editable.ComposingEnd > _editable.ComposingStart
			? (_editable.ComposingStart, _editable.ComposingEnd)
			: null;

	internal void RestoreComposingRange(int start, int end)
	{
		var textLength = _editable.Length();
		start = Math.Clamp(start, 0, textLength);
		end = Math.Clamp(end, start, textLength);
		if (end > start)
		{
			base.SetComposingRegion(start, end);
			SendCursorAnchorInfo();
		}
	}

	/// <summary>
	/// Sends the current cursor anchor info to the IME immediately.
	/// Called when ActiveHost is set to ensure the candidate window
	/// is positioned correctly before any editing occurs.
	/// </summary>
	internal void SendCursorAnchorInfo()
	{
		var info = GetCursorAnchorInfo();
		if (info is not null)
		{
			_imm.UpdateCursorAnchorInfo(_target, info);
		}
	}

	private void UpdateEditableStateFromHost()
	{
		// A local: the editable's listeners, notified by Clear, may change the active host.
		if (_activeHost is not { } host)
		{
			return;
		}

		// In managed, we only use \r and convert all \n's to \r's to
		// match WinUI, so when copying from managed to native, we convert
		// \r to \n so that in the case of typing two newlines in a row,
		// we get \n\n from native and not \r\n (the first converted by
		// managed, the second was just typed
		// before conversion) which looks like a single newline.
		// cf. https://github.com/unoplatform/uno-private/issues/965
		var text = host.Text.Replace('\r', '\n');

		_duringHostStateUpdate = true;
		try
		{
			if (!string.Equals(text, _editable.ToString(), StringComparison.Ordinal))
			{
				_editable.Clear();
				_editable.Append(text);
			}

			var length = _editable.Length() + 1;

			SetSelection(
				Math.Min(length, host.SelectionStart),
				Math.Min(length, host.SelectionStart + host.SelectionLength));
		}
		finally
		{
			_duringHostStateUpdate = false;
		}
	}

	public override bool EndBatchEdit()
	{
		_batchEditNestDepth -= 1;
		_editable.EndBatchEdit();

		if (_batchEditNestDepth == 0)
		{
			_endingBatch = true;

			var selectionStart = Selection.GetSelectionStart(_editable);
			var selectionEnd = Selection.GetSelectionEnd(_editable);

			this.LogDebug()?.Debug($"EndBatchEdit: length={_editable.Length()} ({selectionStart}->{selectionEnd})");

			if (ActiveHost is { } host && !_duringHostStateUpdate)
			{
				var nativeText = _editable.ToString();
				var nativeTextBefore = _editable.TextWhenBeginBatchEdit;
				var imeChangedText = nativeTextBefore is not null && !string.Equals(nativeTextBefore, nativeText, StringComparison.Ordinal);
				var compositionStart = GetComposingRange()?.Start ?? -1;
				// A difference the host kept during the composition (MaxLength) goes back once it ends.
				var compositionEnded = compositionStart < 0 && _editable.ComposingStartWhenBeginBatchEdit >= 0;

				var refused = !host.UpdateTextFromNative(nativeText, selectionStart, selectionEnd - selectionStart);
				_endingBatch = false;

				// The host refused the IME's edit, cut its text before the composition, or kept other text outside one: the
				// editable takes the host's text at once and any composition ends, so the keyboard builds its next keystrokes
				// and suggestions on the text the host kept. The handlers that ran may have moved focus to another host, or
				// cleared it.
				if ((imeChangedText || compositionEnded)
					&& ReferenceEquals(ActiveHost, host)
					&& ImeSessionCoordinator.MustReturnTextToNative(host, nativeText, refused, compositionStart))
				{
					// One change for the listeners, with the final text: a TextCompositionEnded handler setting the text
					// again is written afterwards (OnTextInputHostChanged).
					_editable.BeginBatchEdit();
					try
					{
						_editable.SetComposingRange(-1, -1);
						UpdateEditableStateFromHost();
					}
					finally
					{
						_editable.EndBatchEdit();
					}
				}
			}

			_endingBatch = false;
		}

		return false;
	}

	public override bool SetSelection(int start, int end)
	{
		if (_editable.SelectionStart != start || _editable.SelectionEnd != end)
		{
			BeginBatchEdit();
			bool ret = base.SetSelection(start, end);
			EndBatchEdit();

			if (ActiveHost is not null
				&& !_duringHostStateUpdate)
			{
				this.LogDebug()?.Debug($"SetSelection: length={_editable?.Length() ?? 0} ({start}->{end})");

				var selectionStart = Selection.GetSelectionStart(_editable);
				var selectionEnd = Selection.GetSelectionEnd(_editable);

				ActiveHost.SelectFromNative(selectionStart, selectionEnd - selectionStart);
			}
			return ret;
		}
		else
		{
			this.LogDebug()?.Debug($"SetSelection: Skipping for unchanged selection ({start}->{end})");
			return true;
		}
	}

	public override bool SendKeyEvent(KeyEvent? e)
	{
		this.LogDebug()?.Debug($"SendKeyEvent {e?.Action} {e?.KeyCode}");

		return _keyboardHandler(e);
	}

	public override bool RequestCursorUpdates(int cursorUpdateMode)
	{
		if (_imm is null)
		{
			return false;
		}

		this.LogDebug()?.Debug($"RequestCursorUpdates {cursorUpdateMode}");

		if (((CursorUpdate)cursorUpdateMode & CursorUpdate.Immediate) != 0)
		{
			_imm.UpdateCursorAnchorInfo(_target, GetCursorAnchorInfo());
		}

		bool updated = ((CursorUpdate)cursorUpdateMode & CursorUpdate.Monitor) != 0;
		if (updated != _monitorCursorUpdate)
		{
			this.LogDebug()?.Debug($"The input method toggled cursor monitoring " + (updated ? "on" : "off"));
		}

		// Enables cursor monitoring. See InputConnectionAdaptor#didChangeEditingState.
		_monitorCursorUpdate = updated;
		return true;
	}

	private ExtractedText? GetExtractedText(ExtractedTextRequest? request)
	{
		if (request is not null)
		{
			_extractedText.StartOffset = 0;
			_extractedText.PartialStartOffset = -1;
			_extractedText.PartialEndOffset = -1;
			_extractedText.SelectionStart = _editable.SelectionStart;
			_extractedText.SelectionEnd = _editable.SelectionEnd;

			// convert _editable to an ICharSequence

			_extractedText.Text =
				request == null || (request.Flags & GetTextFlags.WithStyles) == 0
					? new Java.Lang.String(_editable.ToString())
					: _editable;
			return _extractedText;
		}

		return null;
	}

	public bool handleKeyEvent(KeyEvent evt)
	{
		if (evt.Action == KeyEventActions.Down)
		{
			if (evt.KeyCode == Keycode.DpadLeft)
			{
				return HandleHorizontalMovement(true, evt.IsShiftPressed);
			}
			else if (evt.KeyCode == Keycode.DpadRight)
			{
				return HandleHorizontalMovement(false, evt.IsShiftPressed);
			}
			else if (evt.KeyCode == Keycode.DpadUp)
			{
				return HandleVerticalMovement(true, evt.IsShiftPressed);
			}
			else if (evt.KeyCode == Keycode.DpadDown)
			{
				return HandleVerticalMovement(false, evt.IsShiftPressed);
				// When the enter key is pressed on a non-multiline field, consider it a
				// submit instead of a newline.
			}
			else if ((evt.KeyCode == Keycode.Enter
					|| evt.KeyCode == Keycode.NumpadEnter)
				// Uno Doc: Enter is handled in _keyboardHandler (TextInputPlugin) regardless of InputTypes.TextFlagMultiLine
				/* && (InputTypes.TextFlagMultiLine & _editorInfo.InputType) == 0 */)
			{
				// editor actions are not supported yet
				// PerformEditorAction((ImeAction)_editorInfo.ImeOptions & ImeAction.ImeMaskAction);
				return false;
			}
			else if (evt.KeyCode == Keycode.Del)
			{
				// For cases where the backspace key is not handled by the system, we need to
				// handle it ourselves. Also, useful for when using a hardware keyboard.
				// related to: https://github.com/unoplatform/uno-private/issues/1121
				int selStart = ClampIndexToEditable(Selection.GetSelectionStart(_editable));
				int selEnd = ClampIndexToEditable(Selection.GetSelectionEnd(_editable));
				if (selStart == selEnd && selStart > 0)
				{
					// Extend selection to left of the last character
					selStart = TextUtils.GetOffsetBefore(_editable, selStart);
				}

				if (selEnd > selStart)
				{
					// Delete the selection.
					BeginBatchEdit();
					_editable.Delete(selStart, selEnd);
					EndBatchEdit();
					return true;
				}

				return false;
			}
			// Handles the [DEL] key on virtual keyboards. Found on very few devices / keyboards.
			else if (evt.KeyCode == Keycode.ForwardDel)
			{
				int selStart = ClampIndexToEditable(Selection.GetSelectionStart(_editable));
				int selEnd = ClampIndexToEditable(Selection.GetSelectionEnd(_editable));

				if (selStart < selEnd)
				{
					BeginBatchEdit();
					_editable.Delete(selStart, selEnd);
					EndBatchEdit();
					return true;
				}

				if (selStart == selEnd && selStart < _editable.Length())
				{
					BeginBatchEdit();
					_editable.Delete(selStart, selStart + 1);
					EndBatchEdit();
					return true;
				}

				return false;
			}
			else
			{
				// Enter a character.
				int selStart = Selection.GetSelectionStart(_editable);
				int selEnd = Selection.GetSelectionEnd(_editable);
				int character = evt.GetUnicodeChar(evt.MetaState); // original code does not have a parameter here
				if (selStart < 0 || selEnd < 0 || character == 0)
				{
					return false;
				}

				int selMin = Math.Min(selStart, selEnd);
				int selMax = Math.Max(selStart, selEnd);
				BeginBatchEdit();
				if (selMin != selMax) { _editable.Delete(selMin, selMax); }
				_editable.Insert(selMin, new Java.Lang.String(((char)character).ToString()));
				SetSelection(selMin + 1, selMin + 1);
				EndBatchEdit();
				return true;
			}
		}
		return false;
	}

	private int ClampIndexToEditable(int index)
	{
		int clamped = Math.Max(0, Math.Min(_editable.Length(), index));
		return clamped;
	}

	private bool HandleHorizontalMovement(bool isLeft, bool isShiftPressed)
	{
		int selStart = Selection.GetSelectionStart(_editable);
		int selEnd = Selection.GetSelectionEnd(_editable);

		if (selStart < 0 || selEnd < 0)
		{
			return false;
		}

		int newSelectionEnd =
			isLeft
				? Math.Max(TextUtils.GetOffsetBefore(_editable, selEnd), 0)
				: Math.Min(TextUtils.GetOffsetAfter(_editable, selEnd), _editable.Length());

		bool shouldCollapse = selStart == selEnd && !isShiftPressed;

		if (shouldCollapse)
		{
			SetSelection(newSelectionEnd, newSelectionEnd);
		}
		else
		{
			SetSelection(selStart, newSelectionEnd);
		}

		return true;
	}

	private bool HandleVerticalMovement(bool isUp, bool isShiftPressed)
	{
		int selStart = Selection.GetSelectionStart(_editable);
		int selEnd = Selection.GetSelectionEnd(_editable);

		if (selStart < 0 || selEnd < 0)
		{
			return false;
		}

		bool shouldCollapse = selStart == selEnd && !isShiftPressed;

		BeginBatchEdit();
		if (shouldCollapse)
		{
			if (isUp)
			{
				Selection.MoveUp(_editable, _layout);
			}
			else
			{
				Selection.MoveDown(_editable, _layout);
			}
			int newSelection = Selection.GetSelectionStart(_editable);
			SetSelection(newSelection, newSelection);
		}
		else
		{
			if (isUp)
			{
				Selection.ExtendUp(_editable, _layout);
			}
			else
			{
				Selection.ExtendDown(_editable, _layout);
			}
			SetSelection(Selection.GetSelectionStart(_editable), Selection.GetSelectionEnd(_editable));
		}
		EndBatchEdit();
		return true;
	}


	private CursorAnchorInfo? GetCursorAnchorInfo()
	{
		if (_editable is null || _imm is null)
		{
			return null;
		}

		_cursorAnchorInfoBuilder?.Reset();
		_cursorAnchorInfoBuilder ??= new CursorAnchorInfo.Builder();

		_cursorAnchorInfoBuilder.SetSelectionRange(
			Selection.GetSelectionStart(_editable),
			Selection.GetSelectionEnd(_editable));

		int composingStart = _editable.ComposingStart;
		int composingEnd = _editable.ComposingEnd;
		if (composingStart >= 0 && composingEnd > composingStart)
		{
			_cursorAnchorInfoBuilder.SetComposingText(
				composingStart, _editable.SubSequence(composingStart, composingEnd));
		}
		else
		{
			_cursorAnchorInfoBuilder.SetComposingText(-1, "");
		}

		// Set insertion marker location so the IME candidate window
		// appears near the caret rather than at a default position.
		if (_activeHost is { TextBoxView.DisplayBlock.ParsedText: { } parsedText, XamlRoot: { } xamlRoot })
		{
			var selEnd = _activeHost.SelectionStart + _activeHost.SelectionLength;
			var caretRect = parsedText.GetRectForIndex(selEnd);
			var transform = _activeHost.TextBoxView.DisplayBlock.TransformToVisual(null);
			var caretPoint = transform.TransformPoint(
				new Windows.Foundation.Point(caretRect.Left, caretRect.Top));
			var caretBottom = transform.TransformPoint(
				new Windows.Foundation.Point(caretRect.Left, caretRect.Top + caretRect.Height));
			var scale = xamlRoot.RasterizationScale;

			// Coordinates are in screen pixels. We use an identity matrix
			// since we already transform to absolute screen coordinates.
			_cursorAnchorInfoBuilder.SetMatrix(new global::Android.Graphics.Matrix());

			int[] viewOffset = new int[2];
			_target.GetLocationOnScreen(viewOffset);

			var markerX = (float)(caretPoint.X * scale) + viewOffset[0];
			var markerTop = (float)(caretPoint.Y * scale) + viewOffset[1];
			var markerBottom = (float)(caretBottom.Y * scale) + viewOffset[1];

			_cursorAnchorInfoBuilder.SetInsertionMarkerLocation(
				markerX, markerTop, markerBottom, markerBottom,
				CursorAnchorFlags.HasVisibleRegion);
		}

		return _cursorAnchorInfoBuilder.Build();
	}

	public override bool BeginBatchEdit()
	{
		this.LogDebug()?.Debug($"BeginBatchEdit");

		_editable.BeginBatchEdit();
		_batchEditNestDepth += 1;

		return base.BeginBatchEdit();
	}

	public override bool ClearMetaKeyStates(MetaKeyStates states)
	{
		this.LogDebug()?.Debug($"ClearMetaKeyStates {states}");

		return base.ClearMetaKeyStates(states);
	}

	public override void CloseConnection()
	{
		this.LogDebug()?.Debug($"CloseConnection");

		// BaseInputConnection closes composition through our virtual batch-edit callbacks.
		// A retired connection must not replay its old buffer or end the replacement host's composition.
		_activeHost = null;
		_editable.RemoveEditingStateListener(DidChangeEditingState);
		base.CloseConnection();

		while (_batchEditNestDepth > 0)
		{
			EndBatchEdit();
		}
	}

	public override bool CommitCompletion(CompletionInfo? text)
	{
		this.LogDebug()?.Debug($"CommitCompletion {text?.Label}");

		return base.CommitCompletion(text);
	}

	public override bool CommitContent(InputContentInfo? inputContentInfo, InputContentFlags flags, Bundle? opts)
	{
		this.LogDebug()?.Debug($"CommitContent {flags}");

		return base.CommitContent(inputContentInfo, flags, opts);
	}

	public override bool CommitCorrection(CorrectionInfo? correctionInfo)
	{
		this.LogDebug()?.Debug($"CommitCorrection length={correctionInfo?.NewText?.Length ?? 0}");
		return base.CommitCorrection(correctionInfo);
	}

	public override bool CommitText(Java.Lang.ICharSequence? text, int newCursorPosition)
	{
		this.LogDebug()?.Debug($"CommitText length={text?.Length() ?? 0}");

		return base.CommitText(text, newCursorPosition);
	}

	public override bool DeleteSurroundingText(int beforeLength, int afterLength)
	{
		this.LogDebug()?.Debug($"DeleteSurroundingText {beforeLength}->{afterLength}");

		if (_editable.SelectionStart == -1)
		{
			return true;
		}

		return base.DeleteSurroundingText(beforeLength, afterLength);
	}

	public override bool DeleteSurroundingTextInCodePoints(int beforeLength, int afterLength)
	{
		this.LogDebug()?.Debug($"DeleteSurroundingTextInCodePoints {beforeLength}->{afterLength}");

		return base.DeleteSurroundingTextInCodePoints(beforeLength, afterLength);
	}

	public override bool FinishComposingText()
	{
		this.LogDebug()?.Debug($"FinishComposingText");

		return base.FinishComposingText();
	}

	public override CapitalizationMode GetCursorCapsMode(CapitalizationMode reqModes)
	{
		this.LogDebug()?.Debug($"GetCursorCapsMode {reqModes}");

		return base.GetCursorCapsMode(reqModes);
	}

	public override ExtractedText? GetExtractedText(ExtractedTextRequest? request, GetTextFlags flags)
	{
		this.LogDebug()?.Debug($"GetExtractedText [{request?.Token}], {flags}");

		bool textMonitor = ((int)flags & 1 /* GET_EXTRACTED_TEXT_MONITOR */) != 0;
		if (textMonitor == (_extractRequest == null))
		{
			this.LogDebug()?.Debug("The input method toggled text monitoring " + (textMonitor ? "on" : "off"));
		}
		// Enables text monitoring if the relevant flag is set. See
		// InputConnectionAdaptor#didChangeEditingState.
		_extractRequest = textMonitor ? request : null;

		return GetExtractedText(request);
	}

	public override Java.Lang.ICharSequence? GetSelectedTextFormatted(GetTextFlags flags)
	{
		var ret = base.GetSelectedTextFormatted(flags);

		_endingBatch = true;

		var selectionStart = Selection.GetSelectionStart(Editable);
		var selectionEnd = Selection.GetSelectionEnd(Editable);

		this.LogDebug()?.Debug($"GetSelectedTextFormatted {flags} = {selectionStart}->{selectionEnd}");

		if (ActiveHost is not null)
		{
			ActiveHost.SelectFromNative(selectionStart, selectionEnd - selectionStart);
		}

		_endingBatch = false;

		return ret;
	}

	public override SurroundingText? GetSurroundingText(int beforeLength, int afterLength, int flags)
	{
		this.LogDebug()?.Debug($"GetSurroundingText {beforeLength}, {afterLength}, {flags}");

		return base.GetSurroundingText(beforeLength, afterLength, flags);
	}

	public override Java.Lang.ICharSequence? GetTextAfterCursorFormatted(int length, GetTextFlags flags)
	{
		this.LogDebug()?.Debug($"GetTextAfterCursorFormatted {length}, {flags}");

		return base.GetTextAfterCursorFormatted(length, flags);
	}

	public override Java.Lang.ICharSequence? GetTextBeforeCursorFormatted(int length, GetTextFlags flags)
	{
		this.LogDebug()?.Debug($"GetTextBeforeCursorFormatted {length}, {flags}");

		return base.GetTextBeforeCursorFormatted(length, flags);
	}

	public override bool PerformContextMenuAction(int id)
	{
		this.LogDebug()?.Debug($"PerformContextMenuAction {id}");

		BeginBatchEdit();
		bool result = DoPerformContextMenuAction(id);
		EndBatchEdit();

		return result;
	}

	private bool DoPerformContextMenuAction(int id)
	{
		if (id == global::Android.Resource.Id.SelectAll)
		{
			SetSelection(0, _editable.Length());
			return true;
		}
		else if (id == global::Android.Resource.Id.Cut)
		{
			int selStart = Selection.GetSelectionStart(_editable);
			int selEnd = Selection.GetSelectionEnd(_editable);
			if (selStart != selEnd)
			{
				int selMin = Math.Min(selStart, selEnd);
				int selMax = Math.Max(selStart, selEnd);
				var textToCut = _editable.SubSequence(selMin, selMax);
				var clipboard =
				(global::Android.Content.ClipboardManager)
					_target.Context!.GetSystemService(Context.ClipboardService)!;
				var clip = ClipData.NewPlainText("text label?", textToCut);
				clipboard.PrimaryClip = clip;
				_editable.Delete(selMin, selMax);
				SetSelection(selMin, selMin);
			}
			return true;
		}
		else if (id == global::Android.Resource.Id.Copy)
		{
			int selStart = Selection.GetSelectionStart(_editable);
			int selEnd = Selection.GetSelectionEnd(_editable);
			if (selStart != selEnd)
			{
				var textToCopy =
					_editable.SubSequence(Math.Min(selStart, selEnd), Math.Max(selStart, selEnd));
				var clipboard =
					(global::Android.Content.ClipboardManager)
					_target.Context!.GetSystemService(Context.ClipboardService)!;
				clipboard.PrimaryClip = ClipData.NewPlainText("text label?", textToCopy);
			}
			return true;
		}
		else if (id == global::Android.Resource.Id.Paste)
		{
			var clipboard =
				(global::Android.Content.ClipboardManager)
				_target.Context!.GetSystemService(Context.ClipboardService)!;

			var clip = clipboard.PrimaryClip;
			if (clip != null)
			{
				var textToPaste = clip.GetItemAt(0)?.CoerceToText(_target.Context);
				if (textToPaste is not null)
				{
					int selStart = Math.Max(0, Selection.GetSelectionStart(_editable));
					int selEnd = Math.Max(0, Selection.GetSelectionEnd(_editable));
					int selMin = Math.Min(selStart, selEnd);
					int selMax = Math.Max(selStart, selEnd);
					if (selMin != selMax) _editable.Delete(selMin, selMax);
					_editable.Insert(selMin, textToPaste);
					int newSelStart = selMin + textToPaste.Length;
					SetSelection(newSelStart, newSelStart);
				}
			}
			return true;
		}

		return false;
	}

	private void DidChangeEditingState(bool textChanged, bool selectionChanged, bool composingRegionChanged)
	{
		if (_imm is null)
		{
			return;
		}

		// This method notifies the input method that the editing state has changed.
		// updateSelection is mandatory. updateExtractedText and updateCursorAnchorInfo
		// are on demand (if the input method set the corresponding monitoring
		// flags). See getExtractedText and requestCursorUpdates.

		// Always send selection update. InputMethodManager#updateSelection skips
		// sending the message if none of the parameters have changed since the last
		// time we called it.
		_imm.UpdateSelection(
			_target,
			_editable.SelectionStart,
			_editable.SelectionEnd,
			_editable.ComposingStart,
			_editable.ComposingEnd);

		if (_extractRequest != null)
		{
			_imm.UpdateExtractedText(
				_target, _extractRequest.Token, GetExtractedText(_extractRequest));
		}
		// Always send cursor anchor info so the IME candidate window
		// tracks the caret position, even if the IME didn't explicitly
		// request cursor monitoring via RequestCursorUpdates.
		{
			var info = GetCursorAnchorInfo();
			_imm.UpdateCursorAnchorInfo(_target, info);
		}

		// Notify IME extension of composition state changes
		if (composingRegionChanged || textChanged)
		{
			var composingStart = _editable.ComposingStart;
			var composingEnd = _editable.ComposingEnd;
			string? composingText = null;
			if (composingStart >= 0 && composingEnd > composingStart && composingEnd <= _editable.Length())
			{
				composingText = _editable.SubSequence(composingStart, composingEnd)?.ToString();
			}
			CompositionStateChanged?.Invoke(composingStart, composingEnd, composingText, _editable.ToString(), textChanged);
		}
	}

	public override bool PerformEditorAction(ImeAction actionCode)
	{
		this.LogDebug()?.Debug($"PerformEditorAction {actionCode}");

		return base.PerformEditorAction(actionCode);
	}

	public override bool PerformPrivateCommand(string? action, Bundle? data)
	{
		this.LogDebug()?.Debug($"PerformEditorAction {action}");

		return base.PerformPrivateCommand(action, data);
	}

	public override bool ReplaceText(int start, int end, Java.Lang.ICharSequence text, int newCursorPosition, TextAttribute? textAttribute)
	{
		this.LogDebug()?.Debug($"ReplaceText {start}->{end}, length={text.Length()}, {newCursorPosition}, {textAttribute}");

		return base.ReplaceText(start, end, text, newCursorPosition, textAttribute);
	}

	public override bool ReportFullscreenMode(bool enabled)
	{
		this.LogDebug()?.Debug($"ReportFullscreenMode {enabled}");

		return base.ReportFullscreenMode(enabled);
	}

	public override bool SetComposingRegion(int start, int end)
	{
		this.LogDebug()?.Debug($"SetComposingRegion {start}->{end}");

		return base.SetComposingRegion(start, end);
	}

	public override bool SetComposingText(Java.Lang.ICharSequence? text, int newCursorPosition)
	{
		this.LogDebug()?.Debug($"SetComposingText length={text?.Length() ?? 0}, {newCursorPosition}");

		bool result;

		BeginBatchEdit();

		if (text?.Length() == 0)
		{
			result = base.CommitText(text, newCursorPosition);
		}
		else
		{
			result = base.SetComposingText(text, newCursorPosition);
		}

		EndBatchEdit();
		return result;
	}

	public override TextSnapshot? TakeSnapshot()
	{
		this.LogDebug()?.Debug($"TakeSnapshot");

		return base.TakeSnapshot();
	}
}
