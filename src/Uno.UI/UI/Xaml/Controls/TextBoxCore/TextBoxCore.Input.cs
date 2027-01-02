using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Internal;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Uno.Extensions;
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.Dispatching;
using Uno.UI.Helpers;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Controls.Extensions;
using Uno.UI.Xaml.Media;
using System.Runtime.InteropServices.JavaScript;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI.Xaml.Controls;
using Uno.UI.Xaml.Core;
using Uno.Foundation;
using Windows.ApplicationModel.DataTransfer;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using Microsoft.UI.Xaml.Media.Media3D;
using System.Numerics;
using Uno.Disposables;

namespace Microsoft.UI.Xaml.Controls;

using SelectionDetails = (int start, int length, bool selectionEndsAtTheStart);

internal sealed partial class TextBoxCore : ITextSelectionGripperHost, ITextBoxViewHost, ITextViewEditorHost
{
	private TextSelectionGripperPresenter _gripperPresenter;

	// Test hook: the pair of touch-selection grippers when they are currently showing, otherwise null.
	internal (CaretWithStemAndThumb start, CaretWithStemAndThumb end)? VisibleGrippersForTesting => _gripperPresenter?.VisibleGrippersForTesting;

	private TextBoxView _textBoxView;
	private static ITextBoxNotificationsProviderSingleton _textBoxNotificationsSingleton;
	private SerialDisposable _clipboardChangeSubscription = new SerialDisposable();

	private SelectionDetails _selection;
	private float _caretXOffset; // this is not necessarily the visual offset of the caret, but where the caret is logically supposed to be when moving up and down with the keyboard, even if the caret is temporarily elsewhere
	private CaretDisplayMode _caretMode = CaretDisplayMode.ThumblessCaretHidden;

	private bool _inSelectInternal;

	private (int start, int length)? _pendingSelection;

	private bool _clearHistoryOnTextChanged = true;
	private CompositionBrush _cachedCaretBrush;
	private Color _cachedCaretColor;

	private static readonly VirtualKeyModifiers _platformCtrlKey;

	// We track what constitutes one typing "action" that can be undone/redone. The general gist is that
	// any sequence of characters (with backspace allowed) without any navigation moves (pointer click, arrow keys, etc.)
	// will be one "run"/"action". However, there are some arbitrary exceptions, so that is only a rule of thumb.
	private bool _currentlyTyping;
	private bool _suppressCurrentlyTyping;
	private bool _isApplyingNativeInput;
	private IReadOnlyList<NativeTextEdit> _nativeEdits;
	private SelectionDetails _selectionWhenTypingStarted;
	private string _textWhenTypingStarted;
	// Whether the open typing run has changed the text; a run whose keys were all refused or cancelled is no undo step.
	private bool _hasTypingRunChangedText;

	private int _historyIndex;
	private (int start, int length, bool isBackward) _lastNotifiedSelection = (-1, -1, false);
	private readonly List<HistoryRecord> _history = new(); // the selection of an action is what was selected right before it happened. Might turn out to be unnecessary.

	// The undo step of the deletion that OnKeyDownSkia is applying, recorded only once the deletion is applied.
	private HistoryRecord? _pendingHistoryRecord;

	private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(0.5) };
	private ScrollViewer _imeScrollViewer;
	private bool _isImeLayoutTrackingAttached;
	private bool _imeGeometryTrackingRequested;
	private (int start, int length, bool backward)? _lastImeSelection;
	private ImeLayoutState? _lastImeLayoutState;

	private MenuFlyout _proofingMenu;

	internal bool IsBackwardSelection => _selection.selectionEndsAtTheStart;

	internal TextBoxView TextBoxView => _textBoxView;

	internal ContentControl ContentElement => _contentElement;

	Control ITextBoxViewHost.Owner => Owner;

	string ITextBoxViewHost.Text => Text;

	bool ITextBoxViewHost.IsSpellCheckEnabled => IsSpellCheckEnabled;

	bool ITextBoxViewHost.IsColorFontEnabled => true;

	FontFamily ITextBoxViewHost.FontFamily => Owner.FontFamily;

	double ITextBoxViewHost.FontSize => Owner.FontSize;

	global::Windows.UI.Text.FontStyle ITextBoxViewHost.FontStyle => Owner.FontStyle;

	global::Windows.UI.Text.FontStretch ITextBoxViewHost.FontStretch => Owner.FontStretch;

	global::Windows.UI.Text.FontWeight ITextBoxViewHost.FontWeight => Owner.FontWeight;

	FlowDirection ITextBoxViewHost.FlowDirection => FlowDirection;

	TextWrapping ITextBoxViewHost.TextWrapping => TextWrapping;

	TextAlignment ITextBoxViewHost.TextAlignment => TextAlignment;

	TextReadingOrder ITextBoxViewHost.TextReadingOrder => TextReadingOrder.UseFlowDirection;

	void ITextBoxViewHost.UpdateLayout() => Owner.UpdateLayout();

	ContentControl ITextBoxViewHost.ContentElement => _contentElement;

	// An edit the platform's input field already applied, with the caret it left there. Like a key the TextBox handles,
	// it extends the current typing run: its own caret move doesn't end the run, so undo takes back the whole of it.
	// For edits, see IImeSessionHost.UpdateTextFromNative.
	internal void ApplyNativeInput(string text, int selectionStart, int selectionLength, IReadOnlyList<NativeTextEdit> edits = null)
	{
		_isApplyingNativeInput = true;
		_nativeEdits = edits;
		try
		{
			// Pending so the text change itself lands the caret here instead of passing through 0.
			SetPendingSelection(selectionStart, selectionLength);

			// The native caret belongs to the native text, so a refused edit keeps the TextBox's own selection.
			if (TextBoxView.UpdateTextFromNative(text))
			{
				SelectInternal(selectionStart, selectionLength);
			}
			else
			{
				// The next text change mustn't land on the refused edit's caret.
				_pendingSelection = null;
			}
		}
		finally
		{
			_isApplyingNativeInput = false;
			_nativeEdits = null;
		}
	}

	// The platform's input field already applied this edit. It is typing, undoable like a key the TextBox handles, and a
	// read-only TextBox refuses it (TextBoxView then puts its text back in the field).
	string ITextBoxViewHost.ProcessTextInput(string newText, int selectionStart, int selectionLength, out bool applied)
	{
		if (IsReadOnly)
		{
			applied = false;
			return Text;
		}

		var textBefore = Text;
		var startsTypingRun = !_currentlyTyping;
		TrySetCurrentlyTyping(true);
		var clearHistoryOnTextChanged = _clearHistoryOnTextChanged;
		_clearHistoryOnTextChanged = false;
		try
		{
			// The browser's input reports no caret here: ApplyNativeInput left the one it reported as the pending selection.
			var (start, length) = _isApplyingNativeInput && _pendingSelection is { } pending
				? pending
				: (selectionStart, selectionLength);
			var text = ProcessTextInput(ApplyCasingToNativeEdit(newText, start, length, _nativeEdits), out applied);
			if (startsTypingRun && text == textBefore)
			{
				// A refused edit (MaxLength, BeforeTextChanging) isn't typing: its run would record an undo step that
				// changes nothing.
				_currentlyTyping = false;
			}

			return text;
		}
		finally
		{
			_clearHistoryOnTextChanged = clearHistoryOnTextChanged;
		}
	}

	/// <summary>
	/// Applies <see cref="CharacterCasing"/> to what a platform's input field changed, and keeps the rest of <see cref="Text"/>
	/// as it is: the field's copy can still hold what the user entered with the case it was entered in. The caller then gives
	/// the field the cased text back.
	/// </summary>
	/// <param name="selectionStart">Where the field's selection starts. A collapsed one is the end of the inserted text.</param>
	/// <param name="selectionLength">The length of the field's selection.</param>
	/// <param name="edits">What the field changed, as <see cref="IImeSessionHost.UpdateTextFromNative"/> gets it.</param>
	private string ApplyCasingToNativeEdit(string newText, int selectionStart, int selectionLength, IReadOnlyList<NativeTextEdit> edits)
	{
		if (CharacterCasing == CharacterCasing.Normal)
		{
			return newText;
		}

		// A range the field selected after its edit doesn't tell where the inserted text ends.
		var caret = selectionLength == 0 ? selectionStart : -1;
		return edits is not null
			&& ReplayNativeEdits(edits, caret) is { } text
			&& CharacterCasingExtensions.EqualsIgnoringCase(newText, text)
				? text
				: ApplyCasingToUnknownEdit(newText, caret);
	}

	/// <summary>
	/// Makes the platform's edits in <see cref="Text"/>, with <see cref="CharacterCasing"/> applied to what the user entered.
	/// </summary>
	/// <returns>Null when an edit is outside the text: the platform's copy wasn't the TextBox's text.</returns>
	private string ReplayNativeEdits(IReadOnlyList<NativeTextEdit> edits, int caret)
	{
		var text = Text;
		for (var i = 0; i < edits.Count; i++)
		{
			var edit = edits[i];
			if (edit.Start < 0 || edit.Start + edit.RemovedText.Length > text.Length)
			{
				return null;
			}

			// The selection and the caret are the ones before the first edit and after the last.
			var replacesSelection = i == 0
				&& _selection.length > 0
				&& (_selection.start, _selection.length) == (edit.Start, edit.RemovedText.Length);
			var (start, removedLength, insertedLength) = edit.GetEnteredPart(
				i == edits.Count - 1 && caret >= 0 ? caret - edit.Start : -1,
				replacesSelection);
			text = string.Concat(
				text.AsSpan(0, edit.Start + start),
				edit.InsertedText.AsSpan(start, insertedLength),
				text.AsSpan(edit.Start + start + removedLength));
			text = CharacterCasing.Apply(text, edit.Start + start, insertedLength);
		}

		return text;
	}

	/// <summary>
	/// Applies <see cref="CharacterCasing"/> where <paramref name="newText"/> differs from <see cref="Text"/>.
	/// </summary>
	/// <param name="caret">The end of the inserted text, or -1 when it isn't known.</param>
	/// <remarks>
	/// The edit is read first as the field replacing the TextBox's selection with what ends at the caret, which is how typing
	/// arrives; when the texts don't fit that, it is the part where they differ, and the caret tells where a character went when
	/// the text around it repeats it (typing "b" into "Ab" after the "A" cases that "b").
	/// </remarks>
	private string ApplyCasingToUnknownEdit(string newText, int caret)
	{
		var oldText = Text;
		var maxPrefix = CharacterCasingExtensions.GetMatchingPrefixLength(newText, oldText, CharacterCasing);
		var maxSuffix = CharacterCasingExtensions.GetMatchingSuffixLength(newText, oldText, CharacterCasing);
		var (replacedStart, replacedEnd) = (_selection.start, _selection.start + _selection.length);
		if (replacedEnd <= oldText.Length
			&& caret >= replacedStart
			&& newText.Length - caret == oldText.Length - replacedEnd
			&& replacedStart <= maxPrefix
			&& oldText.Length - replacedEnd <= maxSuffix)
		{
			return ReplaceWithCasedInput(oldText, replacedStart, replacedEnd, newText, caret);
		}

		var (start, end) = NativeTextEdit.FindDifference(oldText.Length, newText.Length, maxPrefix, maxSuffix, caret);
		return ReplaceWithCasedInput(oldText, start, oldText.Length - (newText.Length - end), newText, end);
	}

	/// <summary>
	/// <paramref name="oldText"/> with its <paramref name="oldStart"/>..<paramref name="oldEnd"/> range replaced by the cased
	/// <paramref name="newText"/> range from <paramref name="oldStart"/> to <paramref name="newEnd"/>.
	/// </summary>
	/// <returns><paramref name="newText"/> itself when it is already that text.</returns>
	private string ReplaceWithCasedInput(string oldText, int oldStart, int oldEnd, string newText, int newEnd)
	{
		var cased = CharacterCasing.Apply(newText, oldStart, newEnd - oldStart);
		if (newText.AsSpan(0, oldStart).SequenceEqual(oldText.AsSpan(0, oldStart))
			&& newText.AsSpan(newEnd).SequenceEqual(oldText.AsSpan(oldEnd)))
		{
			return cased;
		}

		return string.Concat(oldText.AsSpan(0, oldStart), cased.AsSpan(oldStart, newEnd - oldStart), oldText.AsSpan(oldEnd));
	}

	bool ITextBoxViewHost.IsComposing => IsComposing;

	int ITextBoxViewHost.CompositionUnderlineStart => CompositionUnderlineStart;

	int ITextBoxViewHost.CompositionUnderlineLength => CompositionUnderlineLength;

	bool ITextBoxViewHost.IsTextAlignmentDetectedFromContent => TextAlignment is TextAlignment.DetectFromContent;

	private TextViewEditor _editorField;

	// The shared keyboard navigation/edit engine, also used by RichEditBox.
	private TextViewEditor _editor => _editorField ??= new TextViewEditor(this);

	TextBoxView ITextViewEditorHost.TextBoxView => _textBoxView;

	string ITextViewEditorHost.Text => Text;

	bool ITextViewEditorHost.HasPointerCapture => HasPointerCapture;

	float ITextViewEditorHost.CaretXOffset => _caretXOffset;

	bool ITextViewEditorHost.TryGetUpDownResult(
		int selectionStart,
		int selectionLength,
		bool shift,
		bool ctrl,
		bool up,
		out int result)
	{
		result = 0;
		return false;
	}

	void ITextViewEditorHost.TrySetCurrentlyTyping(bool value) => TrySetCurrentlyTyping(value);

	// The editor works out a deletion before OnKeyDownSkia applies it, so its undo step waits for the deletion to be applied.
	void ITextViewEditorHost.CommitReplace(string oldText, string newText, int caret)
		=> _pendingHistoryRecord = CreateHistoryRecord(new ReplaceAction(oldText, newText, caret));

	void ITextViewEditorHost.CommitDelete(string oldText, string newText, int selectionStart, int selectionLength)
		=> _pendingHistoryRecord = CreateHistoryRecord(new DeleteAction(oldText, newText, selectionStart, selectionLength));

	static TextBoxCore()
	{
		_platformCtrlKey = Uno.UI.Helpers.DeviceTargetHelper.PlatformCommandModifier;
		_ = ApiExtensibility.CreateInstance(null, out _textBoxNotificationsSingleton);
		InitializeIme();
	}

	// Test hook: replaces the platform notifications (e.g. the Android soft keyboard and autofill) until disposed.
	internal static IDisposable SetNotificationsProviderForTesting(ITextBoxNotificationsProviderSingleton provider)
	{
		var original = _textBoxNotificationsSingleton;
		_textBoxNotificationsSingleton = provider;
		return Disposable.Create(() => _textBoxNotificationsSingleton = original);
	}

	internal CaretDisplayMode CaretMode
	{
		get => _caretMode;
		private set
		{
			if (_caretMode != value)
			{
				_caretMode = value;
				UpdateDisplaySelection();
				if (TextBoxView?.DisplayBlock.Visual is { } visual)
				{
					Owner.Visual.Compositor.InvalidateRender(visual);
				}
				if (value is CaretDisplayMode.ThumblessCaretShowing)
				{
					_timer.Start(); // restart
				}
				else if (value is CaretDisplayMode.CaretWithThumbsBothEndsShowing
						 or CaretDisplayMode.CaretWithThumbsOnlyEndShowing)
				{
					_timer.Stop();
				}
			}
		}
	}

	// Settable so runtime tests can force a mobile convention on Skia Desktop, where
	// OperatingSystem.IsAndroid()/IsIOS() are both false and the OS-derived default is Desktop.
	internal TouchTextSelectionConvention TouchSelectionConvention { get; set; } = GetDefaultTouchTextSelectionConvention();

	// A browser on a phone or tablet must follow that device's touch conventions too: on WebAssembly the
	// OS APIs report "browser", so the host device comes from DeviceTargetHelper.BrowserHost.
	private static TouchTextSelectionConvention GetDefaultTouchTextSelectionConvention()
		=> OperatingSystem.IsAndroid() || DeviceTargetHelper.BrowserHost is BrowserHostPlatform.Android ? TouchTextSelectionConvention.Android
			: DeviceTargetHelper.IsUIKit() || DeviceTargetHelper.BrowserHost is BrowserHostPlatform.iOS ? TouchTextSelectionConvention.iOS
			: TouchTextSelectionConvention.Desktop;

	// The undo/redo depth backing the controls' CanUndo/CanRedo dependency properties. The properties
	// themselves stay on the control, because their PropMethodCall callbacks need GetValue/SetValue.
	internal bool CanUndoInternal => _historyIndex > 0;

	internal bool CanRedoInternal => _historyIndex < _history.Count - 1;

	// Ported from: TextBoxBase.cpp GetProofingMenuFlyoutNoRef (lines 5507-5520)
	internal MenuFlyout EnsureAndUpdateProofingMenu()
	{
		EnsureProofingMenu();
		TextControlFlyoutHelper.AddProofingFlyout(_proofingMenu, _host.Owner);
		if (IsSpellCheckEnabled && (FocusState != FocusState.Unfocused || _forceFocusedVisualState))
		{
			UpdateProofingMenu();
		}
		return _proofingMenu;
	}

	private void UpdateCanPasteClipboardContent()
	{
		if (IsReadOnly)
		{
			CanPasteClipboardContent = false;
			return;
		}

		try
		{
			CanPasteClipboardContent = Clipboard.IsTextAvailable();
		}
		catch (Exception error)
		{
			CanPasteClipboardContent = false;
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Unable to query clipboard text availability: {error}");
			}
		}
	}

	// Ported from: TextBoxBase.cpp EnsureProofingMenu (line 5470)
	private void EnsureProofingMenu()
	{
		_proofingMenu ??= new MenuFlyout();
	}

	// Ported from: TextBoxBase.cpp UpdateProofingMenu (line 5536)
	private void UpdateProofingMenu()
	{
		_proofingMenu.Items.Clear();

		if (TextBoxView?.DisplayBlock?.ParsedText is not UnicodeText unicodeText)
		{
			return;
		}

		// Find correction at cursor position
		var correction = unicodeText.GetCorrectionAtIndex(SelectionStart);
		if (correction is null)
		{
			return;
		}

		var (correctionStart, correctionEnd) = correction.Value;

		// Get suggestions (matches WinUI AddSpellingSuggestions, max 3 suggestions)
		var suggestionsResult = unicodeText.GetSpellCheckSuggestions(correctionStart, correctionEnd);
		if (suggestionsResult is not { } result || result.suggestions.Count == 0)
		{
			return;
		}

		var (replaceStart, replaceEnd, suggestions) = result;
		var maxSuggestions = Math.Min(suggestions.Count, 3); // WinUI uses maxSuggestionCount = 3

		for (var i = 0; i < maxSuggestions; i++)
		{
			var suggestion = suggestions[i];
			var item = new MenuFlyoutItem { Text = suggestion };
			item.Click += (_, _) => ReplaceWithSuggestion(replaceStart, replaceEnd, suggestion);
			_proofingMenu.Items.Add(item);
		}
	}

	// Ported from: TextBoxBase.cpp pattern for applying text replacement (similar to PasteFromClipboardPartial)
	internal void ReplaceWithSuggestion(int replaceStart, int replaceEnd, string suggestion)
	{
		if (IsReadOnly)
		{
			return;
		}

		TrySetCurrentlyTyping(false);

		suggestion = CharacterCasing.Apply(suggestion);
		var oldText = Text;
		var newText = string.Concat(oldText.AsSpan(0, replaceStart), suggestion, oldText.AsSpan(replaceEnd));
		var caret = replaceStart + suggestion.Length;
		var record = CreateHistoryRecord(new ReplaceAction(oldText, newText, caret));

		_pendingSelection = (caret, 0);
		ProcessTextInputKeepingHistory(newText, record);
	}

	private void OnClipboardContentChanged(object sender, object e)
	{
		if (DispatcherQueue.HasThreadAccess)
		{
			UpdateCanPasteClipboardContent();
		}
		else
		{
			DispatcherQueue.TryEnqueue(() => UpdateCanPasteClipboardContent());
		}
	}

	private void TrySetCurrentlyTyping(bool newValue)
	{
		if (newValue == _currentlyTyping || _suppressCurrentlyTyping)
		{
			return;
		}

		if (newValue)
		{
			_hasTypingRunChangedText = false;
			_textWhenTypingStarted = Text;
			_selectionWhenTypingStarted = (
				_selection.start,
				_selection.length,
				_selection.selectionEndsAtTheStart);
		}
		else if (_hasTypingRunChangedText)
		{
			// A run whose keys MaxLength or a handler all refused changed nothing, so it is no undo step and keeps Redo.
			CommitRecord(new HistoryRecord(
				new ReplaceAction(_textWhenTypingStarted, Text, _selection.start),
				_selectionWhenTypingStarted.start,
				_selectionWhenTypingStarted.length,
				_selectionWhenTypingStarted.selectionEndsAtTheStart));
		}

		_currentlyTyping = newValue;
	}

	partial void OnUnloadedPartial()
	{
		_textBoxNotificationsSingleton?.OnLeaveVisualTree(this);
		EndImeSession();
		DetachImeGeometryTracking();
		// Unload can happen mid-drag without an intervening blur (e.g. ListView/ItemsRepeater
		// recycling), which would otherwise strand IsCaretDragActive permanently true.
		CancelCaretDrag();
		EndCaretLoupe();
		CancelDeferredTouchFlyout();
		_iosHoldTimer?.Stop();
		_forceFocusedVisualState = false;
		_timer.Stop();
		_gripperPresenter?.Hide();
		CaretMode = CaretDisplayMode.ThumblessCaretHidden;
		_clipboardChangeSubscription.Disposable = null;
	}

	partial void OnLoadedPartial()
	{
		_textBoxNotificationsSingleton?.OnEnteredVisualTree(this);
		if (_imeGeometryTrackingRequested)
		{
			AttachImeGeometryTracking();
		}
	}

	partial void OnIsReadonlyChangedPartial() => UpdateCanPasteClipboardContent();

	partial void OnForegroundColorChangedPartial(Brush newValue)
	{
		TextBoxView?.OnForegroundChanged(newValue);
		// Update the caret brush to match the new foreground color.
		UpdateDisplaySelection();
	}

	partial void OnSelectionHighlightColorChangedPartial(SolidColorBrush brush) => TextBoxView?.OnSelectionHighlightColorChanged(brush);

	partial void UpdateFontPartial()
	{
		TextBoxView?.UpdateFont();
	}

	partial void OnInputScopeChangedPartial(InputScope newValue)
	{
		TextBoxView?.UpdateProperties();
		ImeSessionCoordinator.UpdateSession(this, ImeSessionUpdate.InputScope);
	}

	partial void OnAcceptsReturnChangedPartial(bool newValue)
	{
		TextBoxView?.UpdateProperties();
		ImeSessionCoordinator.UpdateSession(this, ImeSessionUpdate.AcceptsReturn);
	}

	partial void OnIsSpellCheckEnabledChangedPartial(bool newValue)
	{
		if (TextBoxView is not null)
		{
			TextBoxView.DisplayBlock.IsSpellCheckEnabled = newValue;
			TextBoxView.UpdateProperties();
		}
		ImeSessionCoordinator.UpdateSession(this, ImeSessionUpdate.SpellCheck);
	}

	partial void OnIsTextPredictionEnabledChangedPartial(bool newValue)
	{
		TextBoxView?.UpdateProperties();
		ImeSessionCoordinator.UpdateSession(this, ImeSessionUpdate.TextPrediction);
	}

	// Only the keyboard's hint follows: the text already there keeps its case, as on WinUI.
	partial void OnTextCharacterCasingChangedPartial(CharacterCasing newValue)
	{
		// With Normal casing the TextBox takes the platform's text as it is, and during a composition the platform still
		// holds what was cased as its IME gave it.
		if (newValue == CharacterCasing.Normal && _isComposing && _compositionAppliedByPlatform)
		{
			EndCompositionAndRestartSession();
		}

		TextBoxView?.UpdateProperties();
		ImeSessionCoordinator.UpdateSession(this, ImeSessionUpdate.CharacterCasing);
	}

	partial void OnMaxLengthChangedPartial(int newValue) => TextBoxView?.UpdateMaxLength();

	partial void OnFlowDirectionChangedPartial()
	{
		TextBoxView?.SetFlowDirection();
	}

	partial void OnTextWrappingChangedPartial()
	{
		TextBoxView?.SetWrapping();
		if (_contentElement is ScrollViewer sv)
		{
			// This is to work around sv giving infinite width. This has the unfortunate problem of resetting
			// locally-set values and/or changes in the template.
			sv.HorizontalScrollBarVisibility = TextWrapping == TextWrapping.NoWrap ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
		}
	}

	partial void OnTextAlignmentChangedPartial(TextAlignment newValue)
	{
		TextBoxView?.SetTextAlignment();
	}

	partial void SetInputReturnTypePlatform(InputReturnType inputReturnType)
	{
		TextBoxView?.UpdateProperties();
	}

	private void UpdateTextBoxView()
	{
		_textBoxView ??= new TextBoxView(this);
		if (ContentElement != null)
		{
			var displayBlock = TextBoxView.DisplayBlock;
			if (ContentElement.Content != displayBlock)
			{
				ContentElement.Content = displayBlock;

				// The presenter owns the touch-selection gripper visuals and their drag/positioning
				// logic (shared with selectable TextBlock). It subscribes to DisplayBlock.DrawingFinished
				// to keep the grippers glued to the selection ends as the text is (re)drawn.
				_gripperPresenter ??= new TextSelectionGripperPresenter(this);
			}

			TextBoxView.AttachSpellCheckSquiggles(ContentElement);
			TextBoxView.SetTextNative(Text);
		}

		if (_imeGeometryTrackingRequested)
		{
			AttachImeGeometryTracking();
		}
	}

	private void AttachImeGeometryTracking()
	{
		if (!_isImeLayoutTrackingAttached)
		{
			Owner.LayoutUpdated += OnImeLayoutUpdated;
			_isImeLayoutTrackingAttached = true;
		}

		var scrollViewer = _contentElement as ScrollViewer;
		if (ReferenceEquals(_imeScrollViewer, scrollViewer))
		{
			return;
		}

		if (_imeScrollViewer is not null)
		{
			_imeScrollViewer.ViewChanged -= OnImeScrollViewerViewChanged;
		}

		_imeScrollViewer = scrollViewer;
		if (_imeScrollViewer is not null)
		{
			_imeScrollViewer.ViewChanged += OnImeScrollViewerViewChanged;
		}
	}

	private void DetachImeGeometryTracking()
	{
		if (_isImeLayoutTrackingAttached)
		{
			Owner.LayoutUpdated -= OnImeLayoutUpdated;
			_isImeLayoutTrackingAttached = false;
		}

		if (_imeScrollViewer is not null)
		{
			_imeScrollViewer.ViewChanged -= OnImeScrollViewerViewChanged;
			_imeScrollViewer = null;
		}
	}

	private void OnImeLayoutUpdated(object sender, object args)
	{
		// LayoutUpdated fires after every layout pass in the window, so only push when something the IME sees has moved.
		var layoutState = new ImeLayoutState(
			UIElement.GetTransform(Owner, null),
			Owner.ActualSize,
			Owner.XamlRoot?.RasterizationScale ?? 1,
			Text,
			SelectionStart,
			SelectionLength);
		if (layoutState == _lastImeLayoutState)
		{
			return;
		}

		_lastImeLayoutState = layoutState;
		ImeSessionCoordinator.UpdateSession(this, ImeSessionUpdate.TextAndSelection);
	}

	private void OnImeScrollViewerViewChanged(object sender, ScrollViewerViewChangedEventArgs args)
		=> ImeSessionCoordinator.UpdateSession(this, ImeSessionUpdate.TextAndSelection);

	partial void OnFocusStateChangedPartial(FocusState focusState, bool initial)
	{
		_clipboardChangeSubscription.Disposable = null;

		if (focusState != FocusState.Unfocused)
		{
			CaretMode = CaretDisplayMode.ThumblessCaretShowing;
			RequestPlatformTextInput(focusState);
			UpdateCanPasteClipboardContent();
			Clipboard.ContentChanged += OnClipboardContentChanged;
			_clipboardChangeSubscription.Disposable = Disposable.Create(() => Clipboard.ContentChanged -= OnClipboardContentChanged);
		}
		else
		{
			TextBoxView?.OnFocusStateChanged(focusState);

			// Ported from: TextBoxBase.cpp UpdateFocusState (lines 4996-5008)
			// Check if focus is moving to a text control flyout before deciding to unfocus.
			_forceFocusedVisualState = ShouldForceFocusedVisualState();

			// Ported from: TextBoxBase.cpp UpdateFocusState (lines 5009-5016)
			// Hide touch caret thumbs when context flyout is opening.
			if (_forceFocusedVisualState && ShouldHideGrippersOnFlyoutOpening()
				&& CaretMode is CaretDisplayMode.CaretWithThumbsOnlyEndShowing
					or CaretDisplayMode.CaretWithThumbsBothEndsShowing)
			{
				CaretMode = CaretDisplayMode.ThumblessCaretShowing;
			}
		}

		if (focusState == FocusState.Unfocused && !_forceFocusedVisualState)
		{
			IsSoftwareKeyboardSuppressed = false;
			EndImeSession();
			TrySetCurrentlyTyping(false);
			EndCaretLoupe();
			CancelDeferredTouchFlyout();
			CaretMode = CaretDisplayMode.ThumblessCaretHidden;
			if (SelectionFlyout?.IsOpen == true)
			{
				SelectionFlyout.Hide();
			}
			if (!initial)
			{
				_textBoxNotificationsSingleton?.OnUnfocused(this);
			}
			_timer.Stop();
		}
		UpdateDisplaySelection();
	}

	private bool _isPlatformTextInputRequestPending;
	private bool _isPendingPlatformTextInputFromTap;

	// A TextBox focused while a pointer release is processed can lose the focus before the release completes (e.g. a ScrollViewer focuses
	// its first TextBox before a Tapped handler moves the focus away, like in WinUI). Opening the soft keyboard right away would flash it.
	private void RequestPlatformTextInput(FocusState focusState, bool fromTap = false)
	{
		if (_isPlatformTextInputRequestPending)
		{
			_isPendingPlatformTextInputFromTap |= fromTap;
			return;
		}

#if UNO_HAS_MANAGED_POINTERS
		if (Owner.XamlRoot?.VisualTree.ContentRoot.InputManager.Pointers.TryDeferUntilReleaseCompleted(OnPointerReleaseCompleted) is true)
		{
			_isPlatformTextInputRequestPending = true;
			_isPendingPlatformTextInputFromTap = fromTap;
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug("Platform text input deferred until the pointer release has completed.");
			}

			return;
		}
#endif

		StartPlatformTextInput(focusState, fromTap);
	}

	private void OnPointerReleaseCompleted()
	{
		var fromTap = _isPendingPlatformTextInputFromTap;
		_isPlatformTextInputRequestPending = false;
		_isPendingPlatformTextInputFromTap = false;
		if (FocusState is not FocusState.Unfocused and var focusState)
		{
			StartPlatformTextInput(focusState, fromTap);
		}
		else if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug("Platform text input not started: the focus moved away before the pointer release completed.");
		}
	}

	// Tapping an already-focused TextBox re-shows the soft keyboard the user may have hidden. Deferred for the same reason: a Tapped handler can still move the focus away.
	private void NotifyFocusedAgain()
	{
		if (_isPlatformTextInputRequestPending)
		{
			return;
		}

		// A tap opens the keyboard a programmatic focus kept hidden, as WinUI does from OnTappedCore. The focus origin can't
		// tell: refocusing the focused box only updates it when the coerced focus state changes, so it stays programmatic.
		if (IsSoftwareKeyboardSuppressed)
		{
			RequestPlatformTextInput(FocusState, fromTap: true);
			return;
		}

#if UNO_HAS_MANAGED_POINTERS
		if (Owner.XamlRoot?.VisualTree.ContentRoot.InputManager.Pointers.TryDeferUntilReleaseCompleted(OnFocusedAgainReleaseCompleted) is true)
		{
			return;
		}
#endif

		_textBoxNotificationsSingleton?.OnFocused(this);
	}

	private void OnFocusedAgainReleaseCompleted()
	{
		if (FocusState is not FocusState.Unfocused)
		{
			_textBoxNotificationsSingleton?.OnFocused(this);
		}
	}

	/// <summary>
	/// Whether the current focus keeps the software keyboard hidden (<c>PreventKeyboardDisplayOnProgrammaticFocus</c>).
	/// </summary>
	internal bool IsSoftwareKeyboardSuppressed { get; private set; }

	private void StartPlatformTextInput(FocusState focusState, bool fromTap = false)
	{
		// FocusState is coerced to the last input device: the focus request's own state tells whether it was programmatic.
		var origin = fromTap
			? FocusState.Pointer
			: VisualTree.GetFocusManagerForElement(Owner)?.GetRealFocusStateForFocusedElement() ?? focusState;
		IsSoftwareKeyboardSuppressed = _host.PreventKeyboardDisplayOnProgrammaticFocus && origin == FocusState.Programmatic;
		TextBoxView?.OnFocusStateChanged(origin, IsSoftwareKeyboardSuppressed);
		_textBoxNotificationsSingleton?.OnFocused(this);
		StartImeSession(origin);
	}

	// Ported from: TextBoxBase.cpp ShouldForceFocusedVisualState (lines 5286-5290)
	private bool ShouldForceFocusedVisualState()
	{
		return TextControlFlyoutHelper.IsGettingFocus(SelectionFlyout, Owner)
			|| TextControlFlyoutHelper.IsGettingFocus(ContextFlyout, Owner);
	}

	// Ported from: TextBoxBase.cpp ShouldHideGrippersOnFlyoutOpening (lines 5291-5294)
	private bool ShouldHideGrippersOnFlyoutOpening()
	{
		return TextControlFlyoutHelper.IsGettingFocus(ContextFlyout, Owner);
	}

	// Ported from: TextBoxBase.cpp DismissAllFlyouts (lines 5566-5574)
	internal void DismissAllFlyouts()
	{
		TextControlFlyoutHelper.CloseIfOpen(_proofingMenu);
		TextControlFlyoutHelper.CloseIfOpen(SelectionFlyout);
		TextControlFlyoutHelper.CloseIfOpen(ContextFlyout);
	}

	// Ported from: TextBoxBase.cpp ForceFocusLoss (lines 5551-5560)
	internal void ForceFocusLoss()
	{
		_forceFocusedVisualState = false;
		// Trigger the unfocus behavior that was deferred
		OnFocusStateChangedPartial(FocusState.Unfocused, initial: false);
		UpdateVisualState();
	}

#if false // Removing temporarily. We'll need to add it back.
	// TODO: Discuss this public API.
	public static void FinishAutofillContext(bool shouldSave)
	{
		_textBoxNotificationsSingleton?.FinishAutofillContext(shouldSave);
	}
#endif

	partial void SelectPartial(int start, int length)
	{
		if (!_isApplyingNativeInput)
		{
			TrySetCurrentlyTyping(false);
		}

		if (!_inSelectInternal)
		{
			// SelectInternal sets _selectionEndsAtTheStart and _caretXOffset on its own
			_selection.selectionEndsAtTheStart = false;
			_caretXOffset = (float)(TextBoxView?.DisplayBlock.ParsedText.GetRectForIndex(start + length).Left ?? 0);
		}

		var selection = (start, length, _selection.selectionEndsAtTheStart);
		var selectionChanged = selection != _selection;
		_selection = selection;

		// Even when using Skia TextBox, we may need to call Select,
		// which will update the native input in case of Wasm Skia for example.
		// Not while the platform loupe shows (a caret or handle drag): on iOS, moving the first responder's selection
		// makes UIKit dismiss the loupe. EndCaretLoupe syncs the final selection once the drag is over.
		if (!_isLoupeActive)
		{
			TextBoxView?.Select(start, length);
		}

		if (length == 0 && CaretMode == CaretDisplayMode.CaretWithThumbsBothEndsShowing)
		{
			// It doesn't make sense to have 2 caret ends when there's no selection.
			CaretMode = CaretDisplayMode.CaretWithThumbsOnlyEndShowing;
		}
		else if (CaretMode is CaretDisplayMode.ThumblessCaretHidden)
		{
			CaretMode = CaretDisplayMode.ThumblessCaretShowing;
		}
		else if (CaretMode is CaretDisplayMode.ThumblessCaretShowing)
		{
			_timer.Start(); // restart
		}

		if (selectionChanged && !_inSelectInternal)
		{
			UpdateScrolling();
		}
		UpdateDisplaySelection();
	}

	partial void SelectAllPartial() => Select(0, Text.Length);

	internal int SelectionStart
	{
		get => _selection.start;
		set => Select(start: value, length: SelectionLength);
	}

	internal int SelectionLength
	{
		get => _selection.length;
		set => Select(SelectionStart, value);
	}

	private void UpdateDisplaySelection()
	{
		if (TextBoxView?.DisplayBlock is { } displayBlock)
		{
			displayBlock.Selection = new TextBlock.Range(SelectionStart, SelectionStart + SelectionLength);
			var isFocused = FocusState != FocusState.Unfocused || _forceFocusedVisualState;
			displayBlock.RenderSelection = isFocused;
			if (CaretMode is CaretDisplayMode.ThumblessCaretShowing &&
				(SelectionLength == 0 || _caretDragPreviewIndex is not null) &&
				isFocused &&
				!IsReadOnly &&
				!FeatureConfiguration.TextBox.HideCaret)
			{
				// WinUI uses DestInvert composite mode with a white brush so the caret
				// is always visible regardless of theme. Uno doesn't support DestInvert,
				// so we use the TextBox's own Foreground (element-theme-aware via
				// ThemeResource) with fully opaque alpha for maximum caret visibility.
				var caretBrush = GetOpaqueCaretBrush();
				// A caret drag previews its position without committing the selection until the
				// gesture ends, so the preview wins while it is active. Text can shrink mid-drag.
				var caretIndex = _caretDragPreviewIndex is { } previewIndex
					? Math.Clamp(previewIndex, 0, Text.Length)
					: (IsBackwardSelection ? SelectionStart : SelectionStart + SelectionLength);
				displayBlock.RenderCaret = (caretIndex, caretBrush);
			}
			else
			{
				displayBlock.RenderCaret = null;
			}
			((IBlock)TextBoxView.DisplayBlock).Invalidate(false);

			var currentSelection = (SelectionStart, SelectionLength, IsBackwardSelection);
			if (currentSelection != _lastNotifiedSelection)
			{
				_lastNotifiedSelection = currentSelection;
				_textBoxNotificationsSingleton?.NotifySelectionChanged(this);
			}
		}

		// Caret blinks re-run this without any change; the IME only needs actual selection moves.
		var imeSelection = (SelectionStart, SelectionLength, IsBackwardSelection);
		if (imeSelection != _lastImeSelection)
		{
			_lastImeSelection = imeSelection;
			ImeSessionCoordinator.UpdateSession(this, ImeSessionUpdate.TextAndSelection);
		}
	}

	/// <summary>
	/// Gets a fully opaque composition brush derived from the TextBox's Foreground for caret rendering.
	/// WinUI uses DestInvert composite mode (white brush + invert), but Uno doesn't support that.
	/// Instead, we use the element-theme-aware Foreground with full opacity for maximum visibility.
	/// </summary>
	private CompositionBrush GetOpaqueCaretBrush()
	{
		var compositor = Compositor.GetSharedCompositor();
		if (Foreground is SolidColorBrush scb)
		{
			var color = scb.Color;
			if (color.A < 255)
			{
				// Force fully opaque for caret visibility
				color = Color.FromArgb(255, color.R, color.G, color.B);
			}

			if (_cachedCaretBrush is not null && _cachedCaretColor == color)
			{
				return _cachedCaretBrush;
			}

			_cachedCaretColor = color;
			_cachedCaretBrush = compositor.CreateColorBrush(color);
			return _cachedCaretBrush;
		}

		_cachedCaretBrush = null;
		_cachedCaretColor = default;
		return DefaultBrushes.TextForegroundBrush.GetOrCreateCompositionBrush(compositor);
	}

	private void UpdateScrolling() => UpdateScrolling(true);

	/// <summary>
	/// Gets the position where a context menu should be shown for keyboard invocation.
	/// Returns the position at the selection/caret location.
	/// </summary>
	/// <returns>The position in local coordinates, or null if position cannot be determined.</returns>
	internal Point? GetContextMenuShowPosition()
	{
		if (TextBoxView?.DisplayBlock?.ParsedText == null)
		{
			return null;
		}

		// Determine the character index to use for positioning
		// Use selection end for LTR (selection start for RTL to match WinUI behavior)
		var index = FlowDirection == FlowDirection.RightToLeft && SelectionLength > 0
			? SelectionStart
			: SelectionStart + SelectionLength;

		// Get the rect for the character at the position
		var rect = TextBoxView.DisplayBlock.ParsedText.GetRectForIndex(index);

		// Transform from DisplayBlock coordinates to TextBox coordinates
		var transform = TextBoxView.DisplayBlock.TransformToVisual(Owner);
		var point = transform.TransformPoint(new Point(rect.Left, rect.Bottom));

		return point;
	}

	#region SelectionFlyout Support

	// Ported from: microsoft-ui-xaml2/src/dxaml/xcp/core/native/text/Controls/TextBoxBase.h (lines 225-226)
	// m_lastInputDeviceType, m_lastPointerPositionForFlyout, m_isSelectionFlyoutUpdateQueued
	private PointerDeviceType _lastInputDeviceType;
	private Point _lastPointerPosition;
	private bool _isSelectionFlyoutUpdateQueued;
	// Uno addition (not part of the WinUI port): lets the flyout re-open over a collapsed caret when the single
	// insertion handle is tapped. See QueueGripperSelectionFlyout / OnGripperTapped.
	private bool _allowEmptySelectionFlyout;

	// Ported from: microsoft-ui-xaml2/src/dxaml/xcp/core/native/text/Controls/TextBoxBase.cpp (lines 5292-5302)
	private bool HasSelectionFlyout() => SelectionFlyout is not null;

	// Ported from: microsoft-ui-xaml2/src/dxaml/xcp/core/native/text/Controls/TextBoxBase.cpp (lines 5349-5377)
	// QueueUpdateSelectionFlyoutVisibility - queues async visibility update
	private void QueueUpdateSelectionFlyoutVisibility(PointerDeviceType deviceType, Point position, bool allowEmptySelection = false)
	{
		_lastInputDeviceType = deviceType;
		_lastPointerPosition = position;
		_allowEmptySelectionFlyout = allowEmptySelection;

		// Line 5358-5360: Prevent duplicate queued updates
		if (!_isSelectionFlyoutUpdateQueued)
		{
			_isSelectionFlyoutUpdateQueued = true;
			DispatcherQueue.TryEnqueue(() => UpdateSelectionFlyoutVisibility());
		}
	}

	// Ported from: microsoft-ui-xaml2/src/dxaml/xcp/core/native/text/Controls/TextBoxBase.cpp (lines 5379-5452)
	// UpdateSelectionFlyoutVisibility - shows/hides SelectionFlyout based on device type and selection
	private void UpdateSelectionFlyoutVisibility()
	{
		// Line 5381: Reset the queued flag
		_isSelectionFlyoutUpdateQueued = false;

		// Line 5383: Only shows SelectionFlyout if ContextFlyout is NOT open
		if (!HasSelectionFlyout() || TextControlFlyoutHelper.IsOpen(ContextFlyout))
		{
			return;
		}

		var selectionLength = SelectionLength;
		var showMode = FlyoutShowMode.Transient;
		var shouldShow = false;

		switch (_lastInputDeviceType)
		{
			case PointerDeviceType.Mouse:
				// Line 5389-5401: Mouse input - only for RichEditBox, NOT TextBox
				shouldShow = false;
				break;

			case PointerDeviceType.Pen:
			case PointerDeviceType.Touch:
				// Line 5403-5411: Pen/Touch - show if selection exists.
				// Uno addition (beyond the WinUI port): also show over a collapsed caret when the single insertion
				// handle was tapped, matching the native iOS/Android Paste/Select-all popup (gated to those
				// conventions by the caller).
				if (selectionLength > 0 || _allowEmptySelectionFlyout)
				{
					shouldShow = true;
					showMode = FlyoutShowMode.Transient;
				}
				break;

			default:
				// Line 5413-5415: Keyboard/other - never show SelectionFlyout
				shouldShow = false;
				break;
		}

		if (shouldShow)
		{
			// Line 5424-5441: Get selection bounds and adjust flyout position
			var position = _lastPointerPosition;

			if (TextBoxView?.DisplayBlock?.ParsedText is { } parsedText)
			{
				// Get selection bounding rect in DisplayBlock coordinates
				var startRect = parsedText.GetRectForIndex(SelectionStart);
				var endRect = parsedText.GetRectForIndex(SelectionStart + SelectionLength);

				// Compute union of start and end rects for full selection bounds
				var selectionTop = Math.Min(startRect.Top, endRect.Top);

				// Transform from DisplayBlock coordinates to TextBox coordinates
				var transform = TextBoxView.DisplayBlock.TransformToVisual(Owner);
				var transformedTop = transform.TransformPoint(new Point(0, selectionTop));

				// Set Y position to top of selection for consistent placement
				// (WinUI: "We want the point to appear at a consistent location regardless of
				// whether it overlaps the selection, so we'll set its vertical position to be
				// the top of the exclusion rectangle.")
				position = new Point(position.X, transformedTop.Y);
			}

			if (SelectionFlyout is { } selectionFlyout)
			{
				TextControlFlyoutHelper.ShowAt(selectionFlyout, Owner, position, showMode);
			}
		}
		else
		{
			// Line 5444-5447: Close SelectionFlyout if it's open and we shouldn't show it
			if (SelectionFlyout?.IsOpen == true)
			{
				SelectionFlyout.Hide();
			}
		}

		// Line 5450: Reset input device type after processing
		_lastInputDeviceType = default;
		_allowEmptySelectionFlyout = default;
	}

	#endregion

	/// <summary>
	/// Narrows the BringIntoView target rect to the caret position so that parent
	/// ScrollViewers scroll to the cursor rather than the full TextBox bounds.
	/// </summary>
	/// <remarks>
	/// When a TextBox has its internal scrolling disabled and relies on an outer
	/// ScrollViewer, the default BringIntoView uses the full element bounds.
	/// For a tall TextBox this causes the outer ScrollViewer to scroll to the
	/// element edges rather than to the cursor position.
	/// </remarks>
	internal void OnBringIntoViewRequested(BringIntoViewRequestedEventArgs e)
	{
		if ((e.TargetElement is null || e.TargetElement == Owner)
			&& FocusState != FocusState.Unfocused
			&& _contentElement is ScrollViewer { VerticalScrollMode: ScrollMode.Disabled }
			&& TextBoxView?.DisplayBlock is { } displayBlock
			&& displayBlock.ParsedText is { } parsedText)
		{
			var selectionEnd = _selection.selectionEndsAtTheStart
				? _selection.start
				: _selection.start + _selection.length;

			var caretRect = parsedText.GetRectForIndex(selectionEnd);
			caretRect = caretRect with { Width = Math.Max(caretRect.Width, TextBlock.CaretThickness) };

			// Transform from TextBlock coordinate space to TextBox coordinate space
			var transform = displayBlock.TransformToVisual(Owner);
			var caretRectInTextBox = transform.TransformBounds(caretRect);

			e.TargetRect = caretRectInTextBox;
		}
	}

	/// <summary>
	/// Scrolls the <see cref="_contentElement"/> so that the caret is inside the visible viewport
	/// </summary>
	/// <remarks>
	/// By default, only the selection end moves, while the selection start stays fixed. This is not the
	/// case when dragging the caret thumb, in which case both ends can move. This case requires an
	/// explicit call to this method with <see cref="putSelectionEndInVisibleViewport"/> = false.
	/// </remarks>>
	private void UpdateScrolling(bool putSelectionEndInVisibleViewport)
	{
		if (_contentElement is ScrollViewer sv)
		{
			var horizontalOffset = sv.HorizontalOffset;
			var verticalOffset = sv.VerticalOffset;

			var (selectionStart, selectionEnd) = _selection.selectionEndsAtTheStart ? (_selection.start + _selection.length, _selection.start) : (_selection.start, _selection.start + _selection.length);
			var index = putSelectionEndInVisibleViewport ? selectionEnd : selectionStart;

			// A caret drag moves the previewed caret without committing the selection, so the
			// viewport has to follow the preview instead.
			if (_caretDragPreviewIndex is { } caretDragIndex)
			{
				index = Math.Clamp(caretDragIndex, 0, Text.Length);
			}

			var caretRect = TextBoxView.DisplayBlock.ParsedText.GetRectForIndex(index) with { Width = TextBlock.CaretThickness };

			// Because the caret is only a single-pixel wide, and because screens can't draw in fractions of a pixel,
			// we need to add Math.Ceiling to ensure that the caret is (fully) included in the visible viewport. This
			// Math.Ceiling sometimes horizontal overscrolling, but it's more acceptable than sometimes not showing the caret.
			var newHorizontalOffset = horizontalOffset.AtMost(caretRect.Left).AtLeast(Math.Ceiling(caretRect.Right - sv.ViewportWidth + TextBlock.CaretThickness));

			var newVerticalOffset = verticalOffset.AtMost(caretRect.Top).AtLeast(caretRect.Bottom - sv.ViewportHeight);

			sv.ChangeView(newHorizontalOffset, newVerticalOffset, null);
		}

		// When the TextBox's internal scrolling is disabled, an outer ScrollViewer
		// handles scrolling. Notify it so the caret stays visible after text changes.
		if (FocusState != FocusState.Unfocused
			&& _contentElement is ScrollViewer { VerticalScrollMode: ScrollMode.Disabled })
		{
			StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
		}
	}

	partial void OnKeyDownPartial(KeyRoutedEventArgs args)
	{
		// This is a minimal copy of OnkeyDownSkia that just sets args.Handled without doing any work.
		// This is to match WinUI behavior where Handled is set for certain keys before public
		// subscribers get the event, but before any actual text processing is done.
		var (selectionStart, selectionLength) = _selection.selectionEndsAtTheStart ? (_selection.start + _selection.length, -_selection.length) : (_selection.start, _selection.length);
		var text = Text;
		var shift = args.KeyboardModifiers.HasFlag(VirtualKeyModifiers.Shift);
		var ctrl = args.KeyboardModifiers.HasFlag(_platformCtrlKey);
		var command = DeviceTargetHelper.IsCommandShortcut(args.KeyboardModifiers);
		switch (args.Key)
		{
			case VirtualKey.Escape:
				if (HasPointerCapture)
				{
					args.Handled = true;
				}
				return;
			case VirtualKey.Z when command:
			case VirtualKey.Y when command:
			case VirtualKey.Delete when !IsReadOnly:
			case VirtualKey.A when command:
				if (!HasPointerCapture)
				{
					args.Handled = true;
				}
				return;
			case VirtualKey.Up:
				// on Apple platforms start of document is `Command` and `Up`
				if (ctrl && DeviceTargetHelper.UsesAppleKeyboardLayout)
				{
					KeyDownHome(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				}
				else
				{
					KeyDownUpArrow(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				}
				break;
			case VirtualKey.Down:
				// on Apple platforms end of document is `Command` and `Down`
				if (ctrl && DeviceTargetHelper.UsesAppleKeyboardLayout)
				{
					KeyDownEnd(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				}
				else
				{
					KeyDownDownArrow(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				}
				break;
			case VirtualKey.Left when !TextBoxView.DisplayBlock.ParsedText.IsBaseDirectionRightToLeft:
			case VirtualKey.Right when TextBoxView.DisplayBlock.ParsedText.IsBaseDirectionRightToLeft:
				KeyDownLeftArrow(args, text, shift, ctrl, ref selectionStart, ref selectionLength);
				break;
			case VirtualKey.Left when TextBoxView.DisplayBlock.ParsedText.IsBaseDirectionRightToLeft:
			case VirtualKey.Right when !TextBoxView.DisplayBlock.ParsedText.IsBaseDirectionRightToLeft:
				KeyDownRightArrow(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				break;
			case VirtualKey.Home:
				KeyDownHome(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				break;
			case VirtualKey.End:
				KeyDownEnd(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				break;
			// TODO: PageUp/Down
			case VirtualKey.Back when !IsReadOnly:
				KeyDownBack(args, ref text, ctrl, shift, ref selectionStart, ref selectionLength);

				// This pass only works out Handled on a copy of the text; OnKeyDownSkia records the step of the deletion it applies.
				_pendingHistoryRecord = null;
				break;
		}
	}

	partial void OnCharacterReceivedPartial(CharacterReceivedRoutedEventArgs e)
	{
		// Characters produced by a key press are inserted by OnKeyDownSkia. Only characters
		// that can't be delivered through a key press — composed on a key release, i.e.
		// Windows Alt+numpad codes — arrive solely through this event.
		if (e.Handled || e.OriginalSource != Owner || !e.KeyStatus.IsKeyReleased)
		{
			return;
		}

		if (IsReadOnly || HasPointerCapture || ShouldSwallowKeyDuringComposition || char.IsControl(e.Character))
		{
			return;
		}

		e.Handled = true;
		TrySetCurrentlyTyping(true);

		var (selectionStart, selectionLength) = _selection.selectionEndsAtTheStart
			? (_selection.start + _selection.length, -_selection.length)
			: (_selection.start, _selection.length);
		var text = Text;
		var start = Math.Min(selectionStart, selectionStart + selectionLength);
		var end = Math.Max(selectionStart, selectionStart + selectionLength);
		var character = e.Character;
		text = string.Concat(text.AsSpan(0, start), new ReadOnlySpan<char>(in character), text.AsSpan(end));
		text = CharacterCasing.Apply(text, start, 1);

		_pendingSelection = (start + 1, 0);
		ProcessTextInputKeepingHistory(text);
	}

	private void OnKeyDownSkia(KeyRoutedEventArgs args)
	{
		_pendingHistoryRecord = null;

		if (SelectionFlyout?.IsOpen == true)
		{
			SelectionFlyout.Hide();
		}

		if (_selection.length != 0 &&
			args.Key is not (VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right))
		{
			// On WinUI, pressing anything except arrow keys will immediately make the caret thumbless.
			// Even shift + arrow keys will make the caret thumbless (because it's a shift _then_ an arrow key).
			CaretMode = CaretDisplayMode.ThumblessCaretShowing;
		}

		// Note: On windows ** only KeyDown ** is handled (not KeyUp)

		// move to possibly-negative selection length format
		var (selectionStart, selectionLength) = _selection.selectionEndsAtTheStart ? (_selection.start + _selection.length, -_selection.length) : (_selection.start, _selection.length);

		var text = Text;
		var shift = args.KeyboardModifiers.HasFlag(VirtualKeyModifiers.Shift);
		var ctrl = args.KeyboardModifiers.HasFlag(_platformCtrlKey);
		var command = DeviceTargetHelper.IsCommandShortcut(args.KeyboardModifiers);
		// Text commands: always return from this switch, never break
		switch (args.Key)
		{
			case VirtualKey.Z when command:
				if (!HasPointerCapture)
				{
					args.Handled = true;
					Undo();
				}
				return;
			case VirtualKey.Y when command:
				if (!HasPointerCapture)
				{
					args.Handled = true;
					Redo();
				}
				return;
			case VirtualKey.X when command:
				CutSelectionToClipboard();
				return;
			case VirtualKey.V when command:
			case VirtualKey.Insert when shift:
				PasteFromClipboard(); // async so doesn't actually do anything right now
				return;
			case VirtualKey.C when command:
			case VirtualKey.Insert when command:
				CopySelectionToClipboard();
				return;
			case VirtualKey.Escape:
				if (HasPointerCapture)
				{
					args.Handled = true;
					ReleasePointerCaptures();
				}
				return;
			case VirtualKey.LeftShift:
			case VirtualKey.RightShift:
			case VirtualKey.Shift:
			case VirtualKey.Control:
			case VirtualKey.LeftControl:
			case VirtualKey.RightControl:
			case VirtualKey.Menu:
			case VirtualKey.LeftMenu:
			case VirtualKey.RightMenu:
			case VirtualKey.LeftWindows:
			case VirtualKey.RightWindows:
				// No-op when pressing these key specifically.
				return;
		}

		// text input/movement
		switch (args.Key)
		{
			case VirtualKey.Up:
				// on Apple platforms start of document is `Command` and `Up`
				if (ctrl && DeviceTargetHelper.UsesAppleKeyboardLayout)
				{
					KeyDownHome(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				}
				else
				{
					KeyDownUpArrow(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				}
				break;
			case VirtualKey.Down:
				// on Apple platforms end of document is `Command` and `Down`
				if (ctrl && DeviceTargetHelper.UsesAppleKeyboardLayout)
				{
					KeyDownEnd(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				}
				else
				{
					KeyDownDownArrow(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				}
				break;
			case VirtualKey.Left when !TextBoxView.DisplayBlock.ParsedText.IsBaseDirectionRightToLeft:
			case VirtualKey.Right when TextBoxView.DisplayBlock.ParsedText.IsBaseDirectionRightToLeft:
				KeyDownLeftArrow(args, text, shift, ctrl, ref selectionStart, ref selectionLength);
				break;
			case VirtualKey.Left when TextBoxView.DisplayBlock.ParsedText.IsBaseDirectionRightToLeft:
			case VirtualKey.Right when !TextBoxView.DisplayBlock.ParsedText.IsBaseDirectionRightToLeft:
				KeyDownRightArrow(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				break;
			case VirtualKey.Home:
				KeyDownHome(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				break;
			case VirtualKey.End:
				KeyDownEnd(args, text, ctrl, shift, ref selectionStart, ref selectionLength);
				break;
			// TODO: PageUp/Down
			case VirtualKey.Back when !IsReadOnly:
				KeyDownBack(args, ref text, ctrl, shift, ref selectionStart, ref selectionLength);
				break;
			case VirtualKey.Delete when !IsReadOnly:
				KeyDownDelete(args, ref text, ctrl, shift, ref selectionStart, ref selectionLength);
				break;
			case VirtualKey.A when command:
				if (!HasPointerCapture)
				{
					args.Handled = true;
					TrySetCurrentlyTyping(false);
					selectionStart = 0;
					selectionLength = text.Length;
				}
				break;
			case VirtualKey.Tab:
				// Tab is handled by UnoFocusInputHandler for focus navigation.
				// Never insert a tab character in TextBox (no AcceptsTab property).
				return;
			default:
				// During IME composition, skip normal character insertion.
				// The IME extension handles text updates via OnImeCompositionUpdated → ProcessTextInput.
				// On platforms where the platform applies text directly (e.g., Android),
				// key events are independent of composition events and should not be swallowed.
				if (ShouldSwallowKeyDuringComposition)
				{
					return;
				}
				var isEnterKey = args.UnicodeKey is '\r' or '\n' || args.Key == VirtualKey.Enter;
				// Don't insert characters when shortcut modifier keys are held down.
				// On non-Apple platforms, AltGr (Ctrl+Alt together) produces valid characters (like @, €),
				// so we must not suppress those. On Apple, Option (Menu/Alt) produces special characters.
				var altHeld = args.KeyboardModifiers.HasFlag(VirtualKeyModifiers.Menu);
				var ctrlHeld = args.KeyboardModifiers.HasFlag(VirtualKeyModifiers.Control);
				var isAltGr = !DeviceTargetHelper.UsesAppleKeyboardLayout && ctrlHeld && altHeld;
				var hasShortcutModifier = !isAltGr && (
					ctrlHeld ||
					args.KeyboardModifiers.HasFlag(VirtualKeyModifiers.Windows) ||
					(!DeviceTargetHelper.UsesAppleKeyboardLayout && altHeld));
				if (!IsReadOnly && !HasPointerCapture && !hasShortcutModifier && args.UnicodeKey is { } key && (!isEnterKey || AcceptsReturn))
				{
					TrySetCurrentlyTyping(true);
					var start = Math.Min(selectionStart, selectionStart + selectionLength);
					var end = Math.Max(selectionStart, selectionStart + selectionLength);

					if (key is '\n')
					{
						// TextBox autoconverts to \r, like WinUI
						key = '\r';
					}

					text = string.Concat(text.AsSpan(0, start), new ReadOnlySpan<char>(in key), text.AsSpan(end));
					text = CharacterCasing.Apply(text, start, 1);
					selectionStart = start + 1;
					selectionLength = 0;
					break;
				}
				else
				{
					return;
				}
		}

		selectionStart = Math.Max(0, Math.Min(text.Length, selectionStart));
		selectionLength = Math.Max(-selectionStart, Math.Min(text.Length - selectionStart, selectionLength));

		var caretXOffset = _caretXOffset;

		if (!HasPointerCapture)
		{
			_pendingSelection = (selectionStart, selectionLength);
		}

		var record = _pendingHistoryRecord;
		_pendingHistoryRecord = null;
		ProcessTextInputKeepingHistory(text, record);

		// don't change the caret offset when moving up and down
		if (args.Key is VirtualKey.Up or VirtualKey.Down)
		{
			// this condition is accurate in the case of hitting Down on the last line
			// or up on the first line. On WinUI, the caret offset won't change.
			_caretXOffset = caretXOffset;
		}
	}

	internal void SetPendingSelection(int selectionStart, int selectionLength)
		=> _pendingSelection = (selectionStart, selectionLength);

	private void KeyDownBack(KeyRoutedEventArgs args, ref string text, bool ctrl, bool shift, ref int selectionStart, ref int selectionLength)
		=> _editor.KeyDownBack(args, ref text, ctrl, shift, ref selectionStart, ref selectionLength);

	private void KeyDownUpArrow(KeyRoutedEventArgs args, string text, bool ctrl, bool shift, ref int selectionStart, ref int selectionLength)
		=> _editor.KeyDownUpArrow(args, text, ctrl, shift, ref selectionStart, ref selectionLength);

	private void KeyDownDownArrow(KeyRoutedEventArgs args, string text, bool ctrl, bool shift, ref int selectionStart, ref int selectionLength)
		=> _editor.KeyDownDownArrow(args, text, ctrl, shift, ref selectionStart, ref selectionLength);

	private void KeyDownLeftArrow(KeyRoutedEventArgs args, string text, bool shift, bool ctrl, ref int selectionStart, ref int selectionLength)
		=> _editor.KeyDownLeftArrow(args, text, shift, ctrl, ref selectionStart, ref selectionLength);

	private void KeyDownRightArrow(KeyRoutedEventArgs args, string text, bool ctrl, bool shift, ref int selectionStart, ref int selectionLength)
		=> _editor.KeyDownRightArrow(args, text, ctrl, shift, ref selectionStart, ref selectionLength);

	private void KeyDownHome(KeyRoutedEventArgs args, string text, bool ctrl, bool shift, ref int selectionStart, ref int selectionLength)
		=> _editor.KeyDownHome(args, text, ctrl, shift, ref selectionStart, ref selectionLength);

	private void KeyDownEnd(KeyRoutedEventArgs args, string text, bool ctrl, bool shift, ref int selectionStart, ref int selectionLength)
		=> _editor.KeyDownEnd(args, text, ctrl, shift, ref selectionStart, ref selectionLength);

	private void KeyDownDelete(KeyRoutedEventArgs args, ref string text, bool ctrl, bool shift, ref int selectionStart, ref int selectionLength)
		=> _editor.KeyDownDelete(args, ref text, ctrl, shift, ref selectionStart, ref selectionLength);

	/// <summary>
	/// Takes a possibly-negative selection length, indicating a selection that goes backwards.
	/// This makes the calculations a lot more natural.
	/// </summary>
	internal bool SelectInternal(int selectionStart, int selectionLength)
	{
		// Clamp both ends the same way Select does, so the direction and caret offset describe
		// the selection that actually gets applied.
		var textLength = Text.Length;
		var anchor = Math.Min(selectionStart, textLength);
		var caret = Math.Min(selectionStart + selectionLength, textLength);
		var normalizedStart = Math.Min(anchor, caret);
		var normalizedLength = Math.Abs(caret - anchor);

		var originalSelection = _selection;
		var originalCaretXOffset = _caretXOffset;
		var rangeChanges = normalizedStart != originalSelection.start || normalizedLength != originalSelection.length;

		_inSelectInternal = true;
		try
		{
			// The native overlay reads IsBackwardSelection during Select, before this method returns.
			// Publish the direction first, then restore it below if SelectionChanging rejects the update.
			_selection.selectionEndsAtTheStart = caret < anchor;
			if (DisplayBlockInlines is { })
			{
				var caretRect = TextBoxView.DisplayBlock.ParsedText.GetRectForIndex(caret);
				_caretXOffset = (float)(caret >= anchor ? caretRect.Left : caretRect.Right);
			}

			if (!Select(normalizedStart, normalizedLength))
			{
				_selection = originalSelection;
				_caretXOffset = originalCaretXOffset;
				return false;
			}

			if (rangeChanges)
			{
				// SelectPartial already refreshed the display; scrolling waits for the final direction.
				UpdateScrolling();
			}
			else if (_selection.selectionEndsAtTheStart != originalSelection.selectionEndsAtTheStart || _caretXOffset != originalCaretXOffset)
			{
				// Select is a no-op when only the direction flips, but the caret moved to the other end.
				UpdateDisplaySelection();
				UpdateScrolling();
			}

			return true;
		}
		finally
		{
			_inSelectInternal = false;
		}
	}

	private void TimerOnTick(object sender, object e)
	{
		if (IsLoaded && IsFocused)
		{
			if (CaretMode == CaretDisplayMode.ThumblessCaretHidden)
			{
				CaretMode = CaretDisplayMode.ThumblessCaretShowing;
			}
			else if (CaretMode == CaretDisplayMode.ThumblessCaretShowing)
			{
				CaretMode = CaretDisplayMode.ThumblessCaretHidden;
			}
		}
	}

	private InlineCollection DisplayBlockInlines => TextBoxView?.DisplayBlock.Inlines;

	/// <summary>
	/// There are 2 concepts of a "line", there's a line that ends at end-of-text, \r, \n, etc.
	/// and then there's an actual rendered line that may end due to wrapping and not a line break.
	/// StartOfLine and EndOfLine care about the first kind of lines.
	/// </summary>
	private int StartOfLine(int i)
	{
		var text = Text;

		i--;
		for (; i >= 0; i--)
		{
			var c = text[i];
			if (c == '\r')
			{
				break;
			}
		}

		return i + 1;
	}

	private int EndOfLine(int i)
	{
		var index = Text.IndexOf('\r', i);
		return index == -1 ? Text.Length - 1 : index;
	}

	partial void OnTextChangedPartial()
	{
		CancelCompositionOnExternalChange();
		_touchMultiTapAnchor = null;
		_hasTypingRunChangedText |= _currentlyTyping;

		// Ported from: TextBoxBase.cpp TxNotify EN_CHANGE (line 3113)
		// Close the selection flyout when text changes.
		TextControlFlyoutHelper.CloseIfOpen(SelectionFlyout);

		if (_pendingSelection is { } selection)
		{
			SelectInternal(selection.start, selection.length);
		}
		else
		{
			SelectInternal(0, 0);
		}

		if (_clearHistoryOnTextChanged)
		{
			ClearUndoRedoHistory();
		}

		_textBoxNotificationsSingleton?.NotifyValueChanged(this);
		ImeSessionCoordinator.UpdateSession(this, ImeSessionUpdate.TextAndSelection);
	}

	private string RemoveLF(string baseString, bool adjustPendingSelection)
	{
		// It only rewrites \n and \r\n, both of which contain a \n: without one, the text is returned as is.
		var firstLineFeed = baseString.IndexOf('\n');
		if (firstLineFeed < 0)
		{
			return baseString;
		}

		var builder = new StringBuilder(baseString.Length);
		builder.Append(baseString, 0, Math.Max(0, firstLineFeed - 1));
		for (int i = Math.Max(0, firstLineFeed - 1); i < baseString.Length; i++)
		{
			var c = baseString[i];
			if (c == '\n')
			{
				builder.Append('\r');
			}
			else if (c == '\r' && i + 1 < baseString.Length && baseString[i + 1] == '\n')
			{
				if (adjustPendingSelection && _pendingSelection is { } selection)
				{
					var (start, end) = (selection.start, selection.start + selection.length);
					if (start > i)
					{
						start--;
					}
					if (end > i)
					{
						end--;
					}
					_pendingSelection = (start, end - start);
				}

				builder.Append('\r');
				i++;
			}
			else
			{
				builder.Append(c);
			}
		}

		baseString = builder.ToString();
		return baseString;
	}

	partial void PasteFromClipboardPartial(string adjustedClipboardText, int selectionStart, string newText)
	{
		if (_currentlyTyping)
		{
			TrySetCurrentlyTyping(false);
		}
		else
		{
			// we only commit an action if we were not typing, because if we were typing and we now set CurrentlyTyping = false,
			// we will already get a new action from the setter, so we don't need to commit another one here.
			CommitAction(new ReplaceAction(Text, newText, selectionStart));
		}

		_pendingSelection = (selectionStart + adjustedClipboardText.Length, 0);
	}

	partial void CutSelectionToClipboardPartial()
	{
		if (_currentlyTyping)
		{
			TrySetCurrentlyTyping(false);
		}
		else
		{
			// we only commit an action if we were not typing, because if we were typing and we now set CurrentlyTyping = false,
			// we will already get a new action from the setter, so we don't need to commit another one here.
			CommitAction(new ReplaceAction(Text, Text.Remove(SelectionStart, SelectionLength), SelectionStart + SelectionLength));
		}
		_pendingSelection = (_selection.start, 0);
	}

	private void EnsureHistory()
	{
		if (_history.Count == 0)
		{
			_history.Add(new HistoryRecord(SentinelAction.Instance, _selection.start, _selection.length, _selection.selectionEndsAtTheStart));
		}
		_historyIndex = Math.Max(0, Math.Min(_history.Count - 1, _historyIndex));
	}

	internal void ClearUndoRedoHistory()
	{
		TrySetCurrentlyTyping(false);
		_history.Clear();
		EnsureHistory();
	}

	/// <summary>
	/// Adds a new Action at the present point in history and deletes the old "future"
	/// </summary>
	private void CommitAction(TextBoxAction action)
		=> CommitRecord(CreateHistoryRecord(action));

	/// <summary>
	/// The undo step of <paramref name="action"/>, with the selection from before the action.
	/// </summary>
	private HistoryRecord CreateHistoryRecord(TextBoxAction action)
		=> new(action, _selection.start, _selection.length, _selection.selectionEndsAtTheStart);

	/// <summary>
	/// Adds <paramref name="record"/> at the present point in history and deletes the old "future".
	/// </summary>
	private void CommitRecord(HistoryRecord record)
	{
		_historyIndex++;
		_history.RemoveAllAt(_historyIndex);
		_history.Add(record);
	}

	/// <summary>
	/// Applies user input whose undo step the caller or a typing run records: the text change neither clears the history nor
	/// ends the typing run, and an IME composition doesn't take it for an outside change.
	/// </summary>
	/// <param name="record">The edit's own undo step, recorded only if the edit is applied, or null when a typing run records
	/// the edit.</param>
	/// <returns>Whether the edit was applied: MaxLength or a BeforeTextChanging handler can refuse it.</returns>
	private bool ProcessTextInputKeepingHistory(string newText, HistoryRecord? record = null)
	{
		var (clearHistoryOnTextChanged, suppressCurrentlyTyping) = (_clearHistoryOnTextChanged, _suppressCurrentlyTyping);
		_clearHistoryOnTextChanged = false;
		_suppressCurrentlyTyping = true;
		try
		{
			ProcessTextInput(newText, out var applied);
			if (applied && record is { } appliedRecord)
			{
				CommitRecord(appliedRecord);
			}

			return applied;
		}
		finally
		{
			_clearHistoryOnTextChanged = clearHistoryOnTextChanged;
			_suppressCurrentlyTyping = suppressCurrentlyTyping;
		}
	}

	internal void Undo()
	{
		_pendingHistoryRecord = null;
		TrySetCurrentlyTyping(false);
		if (_historyIndex == 0 || HasPointerCapture)
		{
			return;
		}

		var currentAction = _history[_historyIndex];
		_historyIndex--;

		var clearHistoryOnTextChanged = _clearHistoryOnTextChanged;
		_clearHistoryOnTextChanged = false;
		try
		{
			switch (currentAction.Action)
			{
				case ReplaceAction r:
					// remember that we use the possibly-negative format in _pendingSelection
					_pendingSelection = currentAction.SelectionEndsAtTheStart ?
						(currentAction.SelectionStart + currentAction.SelectionLength, -currentAction.SelectionLength) :
						(currentAction.SelectionStart, currentAction.SelectionLength);
					ProcessTextInput(r.OldText, limitToMaxLength: false);
					break;
				case DeleteAction d:
					_pendingSelection = (d.UndoSelectionStart, d.UndoSelectionLength);
					ProcessTextInput(d.OldText, limitToMaxLength: false);
					break;
				case SentinelAction:
					break;
				default:
					global::System.Diagnostics.CI.Assert(false, "TextBoxActions are not exhaustively switch-matched.");
					break;
			}
		}
		finally
		{
			_clearHistoryOnTextChanged = clearHistoryOnTextChanged;
		}
	}

	internal void Redo()
	{
		_pendingHistoryRecord = null;
		if (_historyIndex == _history.Count - 1 || HasPointerCapture)
		{
			// With nothing to redo, a typing run goes on.
			return;
		}

		// Ending an open typing run first commits it, which deletes the "future" this would redo.
		TrySetCurrentlyTyping(false);
		if (_historyIndex == _history.Count - 1)
		{
			return;
		}

		_historyIndex++;
		var currentAction = _history[_historyIndex];

		var clearHistoryOnTextChanged = _clearHistoryOnTextChanged;
		_clearHistoryOnTextChanged = false;
		try
		{
			switch (currentAction.Action)
			{
				case ReplaceAction r:
					_pendingSelection = (r.caretIndexAfterReplacement, 0); // we always have an empty selection here.
					ProcessTextInput(r.NewText, limitToMaxLength: false);
					break;
				case DeleteAction d:
					_pendingSelection = (Math.Min(d.UndoSelectionStart, d.UndoSelectionStart + d.UndoSelectionLength), 0);
					ProcessTextInput(d.NewText, limitToMaxLength: false);
					break;
				case SentinelAction:
					break;
				default:
					global::System.Diagnostics.CI.Assert(false, "TextBoxActions are not exhaustively switch-matched.");
					break;
			}
		}
		finally
		{
			_clearHistoryOnTextChanged = clearHistoryOnTextChanged;
		}
	}

	internal bool IsDelegatingFocusToTemplateChild()
		=> OperatingSystem.IsBrowser();

	internal enum CaretDisplayMode
	{
		ThumblessCaretHidden,
		ThumblessCaretShowing,
		CaretWithThumbsOnlyEndShowing,
		CaretWithThumbsBothEndsShowing
	}

	// Which platform's native touch text-selection conventions the Skia TextBox follows.
	// Defaults to the running device (on WebAssembly, the device hosting the browser); runtime tests override
	// it to exercise the mobile behavior on Skia Desktop, where OperatingSystem.IsAndroid()/IsIOS() are both false.
	internal enum TouchTextSelectionConvention
	{
		// Desktop convention (Windows, macOS, Linux and desktop browsers).
		Desktop,
		Android,
		iOS
	}

	private record struct HistoryRecord(TextBoxAction Action, int SelectionStart, int SelectionLength, bool SelectionEndsAtTheStart);

	private abstract record TextBoxAction;

	/// <summary>
	/// Instead of remembered what was removed and what was added in place, we just remember the initial and final states
	/// as well as where the caret will be if we Redo. This is used by typing, paste, etc.
	/// </summary>
	private record ReplaceAction(string OldText, string NewText, int caretIndexAfterReplacement) : TextBoxAction;

	/// <summary>
	/// Unlike other forms of text modification, Delete doesn't follow the simple undo sequence of *unapply modification* -> *select what was selected when the action happened*
	/// So we need to specifically need to remember what selection to go to when we Undo depending on how we got here (e.g. ctrl vs no ctrl)
	/// Selection uses the possibly-negative format
	/// </summary>
	private record DeleteAction(string OldText, string NewText, int UndoSelectionStart, int UndoSelectionLength) : TextBoxAction;

	/// <summary>
	/// Probably unnecessary, but we pad the bottom of the history as it makes index manipulation easier (the invariant we
	/// get is that history is never empty)
	/// </summary>
	private record SentinelAction : TextBoxAction
	{
		private SentinelAction() { }
		public static SentinelAction Instance { get; } = new SentinelAction();
	}

	private sealed class TextBoxCommand(Action action) : ICommand
	{
		public bool CanExecute(object parameter) => true;

		public void Execute(object parameter) => action();

#pragma warning disable 67 // An event was declared but never used in the class in which it was declared.
		public event EventHandler CanExecuteChanged;
#pragma warning restore 67 // An event was declared but never used in the class in which it was declared.
	}

	#region ITextSelectionGripperHost
	// The touch-selection grippers are driven by the shared TextSelectionGripperPresenter. The presenter
	// owns the visuals/drag mechanics; these members expose just enough of TextBox's selection model and
	// text surface for it to do its job.

	TextBlock ITextSelectionGripperHost.GripperTextSurface => TextBoxView.DisplayBlock;

	// Ancestor-clipped, not the raw bounds: a TextBox scrolled out of an enclosing ScrollViewer still has
	// valid bounds, and the grippers live in an unclipped popup above the tree - so culling against the raw
	// bounds leaves them painted over whatever the ScrollViewer scrolled them onto.
	Rect ITextSelectionGripperHost.GripperClipBounds => Owner.GetGlobalBoundsWithOptions(
		ignoreClipping: false,
		ignoreClippingOnScrollContentPresenters: false,
		useTargetInformation: false);

	GripperMode ITextSelectionGripperHost.GripperMode => _caretMode switch
	{
		CaretDisplayMode.CaretWithThumbsOnlyEndShowing => GripperMode.EndOnly,
		CaretDisplayMode.CaretWithThumbsBothEndsShowing => GripperMode.Both,
		_ => GripperMode.Hidden,
	};

	int ITextSelectionGripperHost.SelectionLowerIndex => SelectionStart;

	int ITextSelectionGripperHost.SelectionUpperIndex => SelectionStart + SelectionLength;

	void ITextSelectionGripperHost.SetGripperSelection(int start, int end) => SelectInternal(start, end - start);

	void ITextSelectionGripperHost.MoveGripperCaret(int index) => Select(index, 0);

	void ITextSelectionGripperHost.ScrollForGripper(bool isEndGripper)
	{
		UpdateScrolling(isEndGripper);

		// Called on every handle move, so it doubles as the drag tick for the iOS magnifier.
		UpdateCaretLoupe(isEndGripper ? SelectionStart + SelectionLength : SelectionStart);
	}

	void ITextSelectionGripperHost.OnGripperPressed(PointerRoutedEventArgs args)
	{
		// A tap on a handle toggles the menu, like a tap on the selection (see OnGripperTapped).
		_selectionFlyoutOpenAtPress = IsSelectionFlyoutOpenAtPress(args);
		// A handle press is a new touch too: drop a menu still waiting on the previous tap.
		CancelDeferredTouchFlyout();
		DismissSelectionFlyoutForPointerPress();
	}

	void ITextSelectionGripperHost.OnGripperPointerLost() => EndCaretLoupe();

	// Dismiss the selection flyout (the floating copy/paste bar) when a touch interaction begins, so it
	// doesn't linger next to a context menu opened on the same gesture.
	internal void DismissSelectionFlyoutForPointerPress() => TextControlFlyoutHelper.CloseIfOpen(SelectionFlyout);

	void ITextSelectionGripperHost.RequestGripperContextMenu(PointerRoutedEventArgs args)
	{
		EndCaretLoupe();

		// Ported from TextBoxBase.cpp OnGripperHeld: a held gripper opens the context flyout.
		var contextArgs = new ContextRequestedEventArgs();
		contextArgs.SetGlobalPoint(args.GetCurrentPoint(null).Position);
		UIElement.OnContextRequested(_host.Owner, contextArgs);
	}

	void ITextSelectionGripperHost.QueueGripperSelectionFlyout(PointerRoutedEventArgs args, bool allowEmptySelection)
	{
		// The handle interaction is over (released), so the magnifier goes away.
		EndCaretLoupe();

		if (_suppressGripperTapFlyout)
		{
			// The tap hid the menu (see OnGripperTapped).
			_suppressGripperTapFlyout = false;
			_deferGripperTapFlyout = false;
			return;
		}

		if (_deferGripperTapFlyout)
		{
			// A triple-tap may still follow this double-tap (see OnGripperTapped).
			_deferGripperTapFlyout = false;
			QueueDeferredTouchFlyout(args.GetCurrentPoint(Owner).Position, forSelection: true);
			return;
		}

		QueueUpdateSelectionFlyoutVisibility(
			args.Pointer.PointerDeviceType,
			args.GetCurrentPoint(Owner).Position,
			// The single insertion handle only exists under the mobile (iOS/Android) conventions; tapping it
			// re-opens the flyout even over a collapsed caret. Desktop never gets the empty-selection flyout.
			allowEmptySelection: allowEmptySelection && TouchSelectionConvention != TouchTextSelectionConvention.Desktop);
	}

	bool ITextSelectionGripperHost.OnGripperTapped(PointerPoint press, int anchorIndex)
	{
		var displayBlock = TextBoxView.DisplayBlock;
		var anchorRect = displayBlock.ParsedText.GetRectForIndex(anchorIndex);
		// Without an inverse (a singular transform), the tap counts as one at the handle.
		var fingerPoint = ToTouchTextPoint(displayBlock.TransformToVisual(null).Inverse?.TransformPoint(press.Position) ?? new Point(anchorRect.X, anchorRect.Y));

		// The insertion handle's thumb hangs over the line below the caret. A tap there, as quick after the tap on the
		// text as a double-tap, is meant for that line's text. Any other tap is on the handle, which shows the paste
		// flyout (native Android).
		var isMobile = TouchSelectionConvention != TouchTextSelectionConvention.Desktop;
		var tapsTextBelow = isMobile
			&& _caretMode == CaretDisplayMode.CaretWithThumbsOnlyEndShowing
			&& QuicklyFollowsTextTap(press)
			&& GetTextLineTop(fingerPoint) != anchorRect.Y;
		// Anywhere else on the handle, the tap is on the handle's line, under the finger.
		var textPoint = tapsTextBelow ? fingerPoint : new Point(fingerPoint.X, anchorRect.Y + anchorRect.Height / 2);

		// The insertion handle (EndOnly gripper) sits over the character it points at, so the taps of a double-tap
		// can land on the handle instead of the text. Fold them into the same multi-tap counter as
		// OnPointerReleasedPartial (press-to-press) so the double-tap still selects the word.
		var repeatedPresses = CountTouchPress(press, textPoint, GetCharacterIndexAt(textPoint), onHandle: !tapsTextBelow);

		if (TouchSelectionConvention == TouchTextSelectionConvention.iOS && repeatedPresses >= 2)
		{
			// After a double-tap the word's handles sit over it, so the third tap of a triple-tap often lands on one.
			TouchSelectParagraphAt(anchorIndex);
		}
		else if (isMobile && repeatedPresses >= 1 && _touchMultiTapAnchor is { } anchor)
		{
			TouchSelectWordAt(anchor.character);

			// iOS: a triple-tap may follow, so the flyout must not open (and swallow it) yet.
			_deferGripperTapFlyout = TouchSelectionConvention == TouchTextSelectionConvention.iOS;
		}
		else if (tapsTextBelow)
		{
			TouchTap(textPoint, wasFocused: true);
		}
		else if (_caretMode != CaretDisplayMode.CaretWithThumbsBothEndsShowing)
		{
			// Act on the character the handle points at, not the finger's position on the thumb (which hangs below
			// the caret line and would jump the caret to the end of the text).
			TouchTapAt(anchorIndex);
		}
		else if (TouchSelectionConvention == TouchTextSelectionConvention.iOS)
		{
			// Native iOS: a handle sits over its selection (a short word is mostly covered by them), so a tap on one
			// toggles the edit menu like a tap on the selection. Opening waits out the multi-tap window.
			_suppressGripperTapFlyout = _selectionFlyoutOpenAtPress;
			_deferGripperTapFlyout = !_selectionFlyoutOpenAtPress;
		}
		// Both thumbs showing: the tap grabbed a selection edge, so keep the selection (native iOS/Android)
		// instead of collapsing it to a caret. The presenter re-shows the selection flyout on release.

		return !tapsTextBelow;
	}
	#endregion

	/// <summary>
	/// Fires the ContextMenuOpening event synchronously and returns whether it was handled.
	/// </summary>
	/// <remarks>
	/// Ported from CTextBoxBase::FireContextMenuOpeningEventSynchronously (TextBoxBase.cpp:5304)
	/// and TextControlHelper::OnContextMenuOpeningHandler (TextControlHelper.h:10).
	///
	/// WinUI does m_pView->TransformToRoot(point) then divides by rasterization scale
	/// to convert physical pixels to DIPs. In Uno/Skia, TransformToVisual(null) already
	/// yields DIP coordinates, so no rasterization scale division is needed.
	/// </remarks>
	internal bool FireContextMenuOpeningEventSynchronously(Point point)
	{
		// WinUI: m_pView->TransformToRoot + pointerPosition /= zoomScale
		var rootPoint = TransformToVisual(null).TransformPoint(point);

		// WinUI: TextControlHelper::OnContextMenuOpeningHandler
		// — creates ContextMenuEventArgs, sets CursorLeft/CursorTop, Handled=false
		// — raises event synchronously
		// — reads back Handled
		return _host.RaiseContextMenuOpening(rootPoint.X, rootPoint.Y);
	}

	private readonly record struct ImeLayoutState(Matrix3x2 Transform, Vector2 Size, double Scale, string Text, int SelectionStart, int SelectionLength);
}
