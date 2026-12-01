#nullable enable
using System;
using Windows.Foundation;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Xaml.Controls.Extensions;

namespace Microsoft.UI.Xaml.Controls;

internal sealed partial class TextBoxCore : IImeSessionHost
{
	private bool _isComposing;
	private bool _platformTextApplyInProgress;
	// True when the current composition session has the platform applying text directly
	// (e.g., Android's InputConnection). In this mode, key events arrive independently
	// from composition events and should NOT be swallowed by the IsComposing check.
	private bool _compositionAppliedByPlatform;
	private int _compositionStartIndex;
	private int _compositionLength;
	private int _compositionResolvedLength;

	internal bool ShouldSwallowKeyDuringComposition => _isComposing && !_compositionAppliedByPlatform;


	internal bool IsComposing => _isComposing;
	internal int CompositionStartIndex => _compositionStartIndex;
	internal int CompositionLength => _compositionLength;

	/// <summary>
	/// The underline range within the composition, starting after any already-resolved characters.
	/// Used by the renderer to only underline the active (unresolved) portion of the preedit.
	/// </summary>
	internal int CompositionUnderlineStart => _compositionStartIndex + _compositionResolvedLength;
	internal int CompositionUnderlineLength => Math.Max(0, _compositionLength - _compositionResolvedLength);

	// --- IImeSessionHost positioning surface (read by the platform IME extensions) ---

	XamlRoot? IImeSessionHost.XamlRoot => Owner.XamlRoot;

	TextBoxView? IImeSessionHost.TextBoxView => TextBoxView;

	int IImeSessionHost.SelectionStart => SelectionStart;

	int IImeSessionHost.SelectionLength => SelectionLength;

	bool IImeSessionHost.IsBackwardSelection => IsBackwardSelection;

	InputScope IImeSessionHost.InputScope => InputScope;

	bool IImeSessionHost.IsTextPredictionEnabled => IsTextPredictionEnabled;

	CandidateWindowAlignment IImeSessionHost.DesiredCandidateWindowAlignment => CandidateWindowAlignment.Default;

	string IImeSessionHost.Text => Text;

	bool IImeSessionHost.AcceptsReturn => AcceptsReturn;

	bool IImeSessionHost.IsSpellCheckEnabled => IsSpellCheckEnabled;

	bool IImeSessionHost.CanAcceptTextInput => !IsReadOnly && Owner.IsTabStop;

	int IImeSessionHost.MaxLength => MaxLength;

	bool IImeSessionHost.IsComposing => _isComposing;

	CharacterCasing IImeSessionHost.CharacterCasing => CharacterCasing;

	void IImeSessionHost.UpdateTextFromNative(string text, int selectionStart, int selectionLength)
	{
		if (IsNativeEchoOfCurrentSelection(selectionStart, selectionLength)
			&& IsNativeEchoOfCurrentText(text))
		{
			// ProcessTextInput is skipped, so clear what its finally would have.
			if (!_isInputModifyingText)
			{
				_platformTextApplyInProgress = false;
			}

			return;
		}

		// Pending so the text change itself lands the caret here instead of passing through 0.
		SetPendingSelection(selectionStart, selectionLength);
		ProcessTextInput(text);
		Select(selectionStart, selectionLength);
	}

	void IImeSessionHost.SelectFromNative(int selectionStart, int selectionLength)
	{
		if (!IsNativeEchoOfCurrentSelection(selectionStart, selectionLength))
		{
			Select(selectionStart, selectionLength);
		}
	}

	// Native selections are normalized and can't tell which end the caret is on, so re-applying an echo
	// of the current range would flip a backward selection forward.
	private bool IsNativeEchoOfCurrentSelection(int selectionStart, int selectionLength)
		=> selectionStart == _selection.start && selectionLength == _selection.length;

	// Native text reports line breaks as '\n'; compares without allocating a normalized copy per keystroke.
	private bool IsNativeEchoOfCurrentText(string text)
	{
		var current = Text;
		if (text.Length != current.Length)
		{
			return false;
		}

		for (var i = 0; i < current.Length; i++)
		{
			var c = current[i] == '\r' ? '\n' : current[i];
			if (c != text[i])
			{
				return false;
			}
		}

		return true;
	}

	bool IImeSessionHost.RaisePaste()
	{
		var args = new TextControlPasteEventArgs();
		RaisePaste(args);
		return args.Handled;
	}

	private static void InitializeIme() => ImeSessionCoordinator.Initialize();

	private void StartImeSession(FocusState focusState)
	{
		// Don't route IME composition events to PasswordBox — password text
		// must not be processed as composition text, even if the extension
		// no-ops for PasswordBox (any later global composition event would
		// otherwise be forwarded to this PasswordBox via the coordinator's active host).
		if (_host.IsPassword)
		{
			return;
		}

		ImeSessionCoordinator.StartSession(this, new ImeSessionActivation(focusState, IsSoftwareKeyboardSuppressed));

		// Geometry tracking costs a LayoutUpdated subscription, so only the TextBox with a live session pays it.
		_imeGeometryTrackingRequested = true;
		_lastImeSelection = null;
		_lastImeLayoutState = null;
		AttachImeGeometryTracking();
	}

	private void EndImeSession()
	{
		// Symmetric with StartImeSession — PasswordBoxes never activate the
		// IME session, so don't tear it down (which would clobber the active host).
		if (_host.IsPassword)
		{
			return;
		}

		ImeSessionCoordinator.EndSession(this);
		_imeGeometryTrackingRequested = false;
		DetachImeGeometryTracking();

		// Defensively reset composition state in case the extension's CompositionEnded
		// event didn't fire (e.g., extension's _isComposing already false but TextBox's
		// _isComposing still true from a stale CompositionStarted). Without this, all
		// subsequent key events would be swallowed at the IsComposing check in OnKeyDown.
		_compositionAppliedByPlatform = false;
		if (_isComposing)
		{
			var startIndex = _compositionStartIndex;
			var length = _compositionLength;
			_isComposing = false;
			_compositionLength = 0;
			_compositionStartIndex = 0;
			_compositionResolvedLength = 0;

			_host.RaiseTextCompositionEnded(new TextCompositionEndedEventArgs(startIndex, length));
			InvalidateTextBoxRender();
		}
	}

	void IImeSessionHost.OnImeCompositionStarted()
	{
		if (IsReadOnly)
		{
			return;
		}

		_isComposing = true;
		_compositionAppliedByPlatform = false;
		_platformTextApplyInProgress = false;
		_compositionStartIndex = SelectionStart;
		// Initialize from SelectionLength so the first ReplaceCompositionText
		// replaces the selected range, matching normal typing behavior.
		_compositionLength = SelectionLength;
		_compositionResolvedLength = 0;

		_host.RaiseTextCompositionStarted(new TextCompositionStartedEventArgs(_compositionStartIndex, _compositionLength));
	}

	void IImeSessionHost.OnImeCompositionUpdated(string compositionText, int cursorPosition, int resolvedLength, bool textAlreadyApplied, int compositionStart)
	{
		if (IsReadOnly)
		{
			return;
		}

		if (textAlreadyApplied)
		{
			// The platform (e.g., Android InputConnection) already applied the text.
			// Suppress CancelCompositionOnExternalChange for the ProcessTextInput call
			// that will follow from the platform's text sync (EndBatchEdit).
			_platformTextApplyInProgress = true;
			// Mark the session so key events aren't swallowed by the IsComposing check
			// (Android key events are independent of composition events).
			_compositionAppliedByPlatform = true;
			if (compositionStart >= 0)
			{
				// An IME re-composing an existing word starts the composition before the caret.
				_compositionStartIndex = compositionStart;
			}

			_compositionLength = compositionText.Length;
		}
		else
		{
			_compositionLength = ReplaceCompositionText(compositionText, cursorPosition);
		}

		var resolvedText = compositionText.AsSpan(0, Math.Clamp(resolvedLength, 0, compositionText.Length));
		_compositionResolvedLength = Math.Clamp(GetStoredLength(resolvedText), 0, _compositionLength);

		_host.RaiseTextCompositionChanged(new TextCompositionChangedEventArgs(_compositionStartIndex, _compositionLength));
		InvalidateTextBoxRender();
	}

	void IImeSessionHost.OnImeCompositionPartiallyCommitted(
		string committedText,
		string compositionText,
		int cursorPosition,
		int resolvedLength,
		bool textAlreadyApplied)
	{
		if (IsReadOnly || !_isComposing)
		{
			return;
		}

		if (textAlreadyApplied)
		{
			_platformTextApplyInProgress = true;
			_compositionAppliedByPlatform = true;
			_compositionStartIndex = Math.Min(_compositionStartIndex + committedText.Length, Text.Length);
			_compositionLength = Math.Min(compositionText.Length, Text.Length - _compositionStartIndex);
		}
		else
		{
			var combinedText = committedText + compositionText;
			var combinedCursorPosition = cursorPosition >= 0
				? committedText.Length + Math.Min(cursorPosition, compositionText.Length)
				: -1;
			var storedLength = ReplaceCompositionText(combinedText, combinedCursorPosition);

			// The still-composing part is the tail of what was stored; a CR LF split across the parts belongs to the committed one.
			_compositionLength = Math.Clamp(storedLength - GetStoredLength(committedText), 0, storedLength);
			_compositionStartIndex = Math.Min(_compositionStartIndex + storedLength - _compositionLength, Text.Length);
		}

		_compositionResolvedLength = Math.Clamp(resolvedLength, 0, _compositionLength);

		_host.RaiseTextCompositionChanged(new TextCompositionChangedEventArgs(_compositionStartIndex, _compositionLength));
		InvalidateTextBoxRender();
	}

	void IImeSessionHost.OnImeCompositionCompleted(string committedText, bool textAlreadyApplied)
	{
		if (IsReadOnly)
		{
			return;
		}

		TrySetCurrentlyTyping(true);
		var committedLength = textAlreadyApplied
			? committedText.Length
			: ReplaceCompositionText(committedText);

		var startIndex = _compositionStartIndex;
		_isComposing = false;
		_compositionAppliedByPlatform = false;
		_compositionLength = 0;
		_compositionStartIndex = 0;
		_compositionResolvedLength = 0;

		_host.RaiseTextCompositionEnded(new TextCompositionEndedEventArgs(startIndex, committedLength));
		InvalidateTextBoxRender();
	}

	void IImeSessionHost.OnImeCompositionCanceled(bool textAlreadyApplied)
	{
		if (!_isComposing)
		{
			_compositionAppliedByPlatform = false;
			_platformTextApplyInProgress = false;
			return;
		}

		var startIndex = _compositionStartIndex;
		if (!textAlreadyApplied)
		{
			ReplaceCompositionText(string.Empty);
		}

		_isComposing = false;
		_compositionAppliedByPlatform = false;
		_platformTextApplyInProgress = false;
		_compositionLength = 0;
		_compositionStartIndex = 0;
		_compositionResolvedLength = 0;

		_host.RaiseTextCompositionEnded(new TextCompositionEndedEventArgs(startIndex, 0));
		InvalidateTextBoxRender();
	}

	void IImeSessionHost.OnImeCompositionEnded()
	{
		if (!_isComposing)
		{
			_compositionAppliedByPlatform = false;
			return;
		}

		// Composition ended without explicit commit — keep text as-is (matches WinUI behavior).
		// The composition text was already inserted via ProcessTextInput during OnImeCompositionUpdated.
		var startIndex = _compositionStartIndex;
		var length = _compositionLength;
		_isComposing = false;
		_compositionAppliedByPlatform = false;
		_compositionLength = 0;
		_compositionStartIndex = 0;
		_compositionResolvedLength = 0;

		_host.RaiseTextCompositionEnded(new TextCompositionEndedEventArgs(startIndex, length));
		InvalidateTextBoxRender();
	}

	void IImeSessionHost.OnCandidateWindowBoundsChanged(Rect bounds)
	{
	}

	/// <returns>
	/// The length the new text has in <see cref="Text"/>, which can differ from <paramref name="newText"/>'s:
	/// line endings are normalized, MaxLength or a handler can refuse the edit, and a single-line box drops
	/// everything from a line break on.
	/// </returns>
	private int ReplaceCompositionText(string newText, int cursorPosition = -1)
	{
		var text = Text;
		// Clamp indices to text bounds in case the platform modified the text
		// out-of-band (e.g., Android IME autocorrect during a composition session)
		// leaving _compositionStartIndex/_compositionLength stale.
		var startIndex = Math.Min(_compositionStartIndex, text.Length);
		var endIndex = Math.Min(_compositionStartIndex + _compositionLength, text.Length);
		var replaced = text[..startIndex] + newText + text[endIndex..];

		// Place the caret at the IME-reported cursor position within the composition,
		// or at the end of the new text if not available. Clamp to valid range
		// since some IMEs may report offsets beyond the current preedit length.
		var caretOffset = cursorPosition >= 0
			? Math.Min(cursorPosition, newText.Length)
			: newText.Length;

		_suppressCurrentlyTyping = true;
		_clearHistoryOnTextChanged = false;
		try
		{
			_pendingSelection = (startIndex + caretOffset, 0);
			ProcessTextInput(replaced);
		}
		finally
		{
			_clearHistoryOnTextChanged = true;
			_suppressCurrentlyTyping = false;
		}

		// What follows the composition is kept as is, so the composition is what lies between it and the start.
		// A single-line box drops everything after a line break, so a suffix that still matches would match by chance.
		var stored = Text;
		var suffixLength = text.Length - endIndex;
		var storedLength = stored.Length - startIndex - suffixLength;
		var suffixDropped = !AcceptsReturn && newText.AsSpan().IndexOfAny('\r', '\n') >= 0;
		if (!suffixDropped && storedLength >= 0 && stored.AsSpan(stored.Length - suffixLength).SequenceEqual(text.AsSpan(endIndex)))
		{
			return storedLength;
		}

		// The text after the composition was dropped (a single-line box) or rewritten by a handler.
		return Math.Clamp(GetStoredLength(newText), 0, Math.Max(0, stored.Length - startIndex));
	}

	// The length text takes once stored: a multi-line box turns each CR LF into a single CR, and a single-line box
	// keeps the first line.
	private int GetStoredLength(ReadOnlySpan<char> text)
	{
		if (!AcceptsReturn)
		{
			var lineBreak = text.IndexOfAny('\r', '\n');
			return lineBreak >= 0 ? lineBreak : text.Length;
		}

		var length = text.Length;
		for (var i = 0; i + 1 < text.Length; i++)
		{
			if (text[i] == '\r' && text[i + 1] == '\n')
			{
				length--;
				i++;
			}
		}

		return length;
	}

	/// <summary>
	/// Called from OnTextChangedPartial. If the text was changed externally
	/// (not by the IME composition path), cancel the active composition.
	/// </summary>
	private void CancelCompositionOnExternalChange()
	{
		if (!_isComposing || _suppressCurrentlyTyping)
		{
			// Not composing, or the change came from ReplaceCompositionText — nothing to do.
			return;
		}

		if (_platformTextApplyInProgress)
		{
			// The platform already applied the text (e.g., Android EndBatchEdit), so don't cancel the composition.
			// While its text is processed, edits by TextChanging handlers belong to it too: ProcessTextInput clears the flag.
			if (!_isInputModifyingText)
			{
				_platformTextApplyInProgress = false;
			}
			return;
		}

		var startIndex = _compositionStartIndex;
		var length = _compositionLength;
		_isComposing = false;
		_compositionAppliedByPlatform = false;
		_compositionLength = 0;
		_compositionStartIndex = 0;
		_compositionResolvedLength = 0;

		// End and restart the session so that further IME input still works
		// while the active host reference stays in sync.
		ImeSessionCoordinator.RestartSession(this);
		_host.RaiseTextCompositionEnded(new TextCompositionEndedEventArgs(startIndex, length));
		InvalidateTextBoxRender();
	}

	private void InvalidateTextBoxRender() => TextBoxView?.DisplayBlock.InvalidateInlines(false);

	/// <summary>
	/// Installs a fake IME extension for testing. The extension's events are
	/// forwarded to the active host. Returns a disposable that restores the original.
	/// </summary>
	internal static IDisposable SetImeExtensionForTesting(IImeTextBoxExtension extension)
		=> ImeSessionCoordinator.SetExtensionForTesting(extension);
}
