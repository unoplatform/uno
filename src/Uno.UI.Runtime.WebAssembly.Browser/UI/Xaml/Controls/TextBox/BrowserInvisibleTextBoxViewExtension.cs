using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Uno.Foundation.Logging;
using Uno.UI.Extensions;
using Uno.UI.Xaml.Controls;
using Uno.UI.Xaml.Controls.Extensions;
using Windows.Foundation;
using Windows.System;

namespace Uno.UI.Runtime;

internal partial class BrowserInvisibleTextBoxViewExtension : IOverlayTextBoxViewExtension
{
	// The text the shared input holds, as the TextBox holds it (\r line breaks), and the version the browser gave that value:
	// a keystroke is written and read as an edit of it (see SetText and OnInputTextEdited). Null when unknown.
	private static string? _elementText;
	private static int _elementVersion = -1;
	// The text of an edit the browser applied, while the TextBox applies it: the input holds it already.
	private static string? _textFromNative;

	private readonly TextBoxView _view;
	private bool _isNativeInputActive;
	private bool _isNativeInputReadOnly;
	private bool _suppressSoftwareKeyboard;

	// Set while the TextBox applies a change the input reported, so what it writes back is known to be an echo.
	private static bool _isSyncingFromNative;
	// Set while a selection the input reported is applied: pushing it back would only bounce.
	private static bool _isApplyingNativeSelection;

	public BrowserInvisibleTextBoxViewExtension(TextBoxView view)
	{
		_view = view;
		NativeMethods.Initialize();
	}

	private bool IsHostFocused => _view.Host?.Owner is { FocusState: not FocusState.Unfocused };

	private int SelectionStart => _view.Host switch
	{
		TextBoxCore core => core.SelectionStart,
		RichEditBox richEditBox => richEditBox.NativeSelectionStart,
		_ => 0,
	};

	private int SelectionLength => _view.Host switch
	{
		TextBoxCore core => core.SelectionLength,
		RichEditBox richEditBox => richEditBox.NativeSelectionLength,
		_ => 0,
	};

	private string SelectionDirection => _view.Host switch
	{
		TextBoxCore { IsBackwardSelection: true } => "backward",
		RichEditBox { NativeSelectionIsBackward: true } => "backward",
		_ => "forward",
	};

	// A managed exception (from an app's TextChanging, SelectionChanged or TextComposition* handler, say) must not cross
	// back into the JS DOM-event callback, which would leave the input's state half-updated. It is logged too, since the
	// app may not handle UnhandledException.
	internal static void RunFromNative(Action action)
	{
		try
		{
			action();
		}
		catch (Exception e)
		{
			if (typeof(BrowserInvisibleTextBoxViewExtension).Log().IsEnabled(LogLevel.Error))
			{
				typeof(BrowserInvisibleTextBoxViewExtension).Log().Error("A text input callback from the browser failed.", e);
			}

			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	internal static void RunSyncingFromNative(Action action)
	{
		_isSyncingFromNative = true;
		try
		{
			RunFromNative(action);
		}
		finally
		{
			_isSyncingFromNative = false;
		}
	}

	private static void SetElementText(string? text, int version)
	{
		_elementText = text;
		_elementVersion = text is null ? -1 : version;
	}

	// A keystroke the browser applied outside a composition, as an edit of the text the input held at the given version.
	// Returns false when the whole text is needed instead: the TextBox doesn't know that version, or no TextBox has focus.
	[JSExport]
	private static bool OnInputTextEdited(int fromVersion, int toVersion, int length, int start, int removedLength, string inserted, int selectionStart, int selectionLength)
	{
		if (_elementText is not { } elementText
			|| _elementVersion != fromVersion
			|| elementText.Length != length
			|| start < 0 || removedLength < 0 || start + removedLength > length
			|| WasmImeTextBoxExtension.Instance.IsComposing
			|| FocusManager.GetFocusedElement(WebAssemblyWindowWrapper.Instance.XamlRoot!) is not ITextBoxHost { Core: { } core })
		{
			SetElementText(null, -1);
			return false;
		}

		// The same text the whole value would give: the input's \n line breaks are the TextBox's \r.
		var text = string.Concat(elementText.AsSpan(0, start), inserted.Replace('\n', '\r'), elementText.AsSpan(start + removedLength));
		SetElementText(text, toVersion);
		RunSyncingFromNative(() =>
		{
			_textFromNative = text;
			try
			{
				core.ApplyNativeInput(text, selectionStart, selectionLength);
			}
			finally
			{
				_textFromNative = null;
			}
		});
		return true;
	}

	// The browser undid or redid something in the input: the TextBox owns the undo history, as on WinUI, so it takes its own
	// step and the input gets the result, whatever the browser made of its value.
	[JSExport]
	private static void OnHistoryCommand(bool redo)
	{
		if (FocusManager.GetFocusedElement(WebAssemblyWindowWrapper.Instance.XamlRoot!) is not ITextBoxHost { Core: { } core })
		{
			return;
		}

		SetElementText(null, -1);
		RunFromNative(() =>
		{
			if (redo)
			{
				core.Redo();
			}
			else
			{
				core.Undo();
			}
		});

		// A handler may have moved focus: the input is then another control's.
		if (core.Owner.FocusState != FocusState.Unfocused)
		{
			// Also when the TextBox had no step to take, which writes nothing on its own.
			core.TextBoxView.SetTextNative(core.Text);
			core.TextBoxView.Select(core.SelectionStart, core.SelectionLength);
			NativeMethods.KeepHistoryCommands(core.CanUndoInternal, core.CanRedoInternal);
		}
	}

	[JSExport]
	private static Task OnHistoryCommandAsync(bool redo, IntPtr ownerHandle)
	{
		// Applied later than the browser raised it: focus may be on another TextBox by now, whose history isn't meant.
		if (FocusManager.GetFocusedElement(WebAssemblyWindowWrapper.Instance.XamlRoot!) is Control control
			&& control.Visual.Handle == ownerHandle)
		{
			OnHistoryCommand(redo);
		}

		return Task.CompletedTask;
	}

	[JSExport]
	private static void OnInputTextChanged(string text, int selectionStart, int selectionLength) => RunSyncingFromNative(() =>
	{
		// The TextBox writes back what the input holds next (see SetText).
		SetElementText(null, -1);
		var xamlRoot = WebAssemblyWindowWrapper.Instance.XamlRoot;
		var ime = WasmImeTextBoxExtension.Instance;
		// We are expecting this to be called only when the TextBox is focused, as it's the result of an interaction with the native HTML input.
		switch (FocusManager.GetFocusedElement(xamlRoot!))
		{
			case ITextBoxHost { Core: { } core }:
				// A multi-line TextBox's textarea breaks lines with \n where the TextBox uses \r: a text differing only
				// by them is not an edit of the TextBox's own, which it would echo back and revert the caret for.
				var nativeText = text.Replace('\n', '\r');
				var refused = !core.ApplyNativeInput(nativeText, selectionStart, selectionLength);

				// The TextBox refused the composition's edit, or cut its text before the composition: its text goes back to the
				// input at once, which ends the composition, so the keyboard builds its next keystrokes and suggestions on the
				// text the TextBox kept.
				if (ime.IsComposing
					&& ImeSessionCoordinator.MustReturnTextToNative(core, nativeText, refused, ime.CompositionStart)
					&& WasmImeTextBoxExtension.EndRefusedComposition())
				{
					// The input got the TextBox's text back, without its caret.
					core.TextBoxView.Select(core.SelectionStart, core.SelectionLength);
				}
				break;
			case RichEditBox richEditBox:
				// The same for a document that refused the edit or cut its text before the composition.
				var documentRefused = !richEditBox.TryUpdateTextFromNative(text, selectionStart, selectionLength);
				if (ime.IsComposing
					&& ImeSessionCoordinator.MustReturnTextToNative(richEditBox, text, documentRefused, ime.CompositionStart)
					&& WasmImeTextBoxExtension.EndRefusedComposition())
				{
					richEditBox.SelectNative();
				}
				break;
		}
	});

	[JSExport]
	private static Task OnInputTextChangedAsync(string text, int selectionStart, int selectionLength, int generation)
	{
		// Queued by the browser thread: if the TextBox has written to the input since, the input's state is what counts.
		var state = NativeMethods.GetSelectionState();
		if (state.Length > 0 && state[0] != generation)
		{
			text = NativeMethods.GetValue();
			selectionStart = state[1];
			selectionLength = state[2];
		}

		OnInputTextChanged(text, selectionStart, selectionLength);

		return Task.CompletedTask;
	}

	[JSExport]
	private static void OnNativePaste(string clipboardText) => RunFromNative(() =>
	{
		var xamlRoot = WebAssemblyWindowWrapper.Instance.XamlRoot;
		// We are expecting this to be called only when the TextBox is focused, as it's the result of an interaction with the native HTML input.
		switch (FocusManager.GetFocusedElement(xamlRoot!))
		{
			case ITextBoxHost { Core: { } core }:
				core.PasteFromClipboard(clipboardText);
				break;
			case RichEditBox richEditBox:
				richEditBox.PasteFromClipboard(clipboardText);
				break;
		}
	});

	[JSExport]
	private static Task OnNativePasteAsync(string clipboardText)
	{
		OnNativePaste(clipboardText);

		return Task.CompletedTask;
	}

	[JSExport]
	private static int GetNativePasteSourceLimit()
	{
		var xamlRoot = WebAssemblyWindowWrapper.Instance.XamlRoot;
		return FocusManager.GetFocusedElement(xamlRoot!) switch
		{
			RichEditBox richEditBox => richEditBox.GetClipboardPasteSourceLimit(),
			ITextBoxHost { Core: { MaxLength: > 0 } core } => GetTextBoxPasteSourceLimit(core),
			_ => int.MaxValue,
		};

		static int GetTextBoxPasteSourceLimit(TextBoxCore textBox)
		{
			var selectedLength = Math.Clamp(textBox.SelectionLength, 0, textBox.Text.Length);
			var outputLimit = Math.Max(0, textBox.MaxLength - (textBox.Text.Length - selectedLength));
			return outputLimit >= (int.MaxValue - 2) / 2
				? int.MaxValue
				: outputLimit * 2 + 2;
		}
	}

	[JSExport]
	private static Task<int> GetNativePasteSourceLimitAsync()
		=> Task.FromResult(GetNativePasteSourceLimit());

	[JSExport]
	private static void OnSelectionChanged(int selectionStart, int selectionLength) => RunSyncingFromNative(() =>
	{
		_isApplyingNativeSelection = true;
		try
		{
			var xamlRoot = WebAssemblyWindowWrapper.Instance.XamlRoot;
			// We are expecting this to be called only when the TextBox is focused, as it's the result of an interaction with the native HTML input.
			switch (FocusManager.GetFocusedElement(xamlRoot!))
			{
				case ITextBoxHost { Core: { } core }:
					core.SelectInternal(selectionStart, selectionLength);
					break;
				case RichEditBox richEditBox:
					richEditBox.SelectFromNative(selectionStart, selectionLength);
					break;
			}
		}
		finally
		{
			_isApplyingNativeSelection = false;
		}
	});

	[JSExport]
	private static Task OnSelectionChangedAsync(int selectionStart, int selectionLength, int generation)
	{
		// Queued by the browser thread. If the TextBox wrote to the input since (text or selection), this
		// notification is stale: drop it, the write raises its own selectionchange with the final caret.
		// Also drop it while the TextBox keeps its caret because a composition's text differs from its own: the
		// browser thread couldn't know that yet when it queued this.
		var state = NativeMethods.GetSelectionState();
		if (state.Length > 0 && (state[0] != generation || state[3] != 0))
		{
			return Task.CompletedTask;
		}

		OnSelectionChanged(selectionStart, selectionLength);

		return Task.CompletedTask;
	}

	[JSExport]
	private static void OnNativeBlur()
		=> OnNativeBlur(ownerHandle: IntPtr.Zero);

	[JSExport]
	private static Task OnNativeBlurAsync(IntPtr ownerHandle)
	{
		OnNativeBlur(ownerHandle);

		return Task.CompletedTask;
	}

	private static void OnNativeBlur(IntPtr ownerHandle)
	{
		try
		{
			var xamlRoot = WebAssemblyWindowWrapper.Instance?.XamlRoot;
			if (xamlRoot is null)
			{
				// Fired before the window/XamlRoot exists or during teardown: no managed focus to re-sync.
				return;
			}

			// Fired only for browser-initiated blurs of the shared native input (managed-initiated
			// blurs are suppressed on the JS side). In that case managed focus is still stale on the
			// TextBox, so clearing it here is what finally raises LostFocus and re-syncs FocusManager.
			var focused = FocusManager.GetFocusedElement(xamlRoot);
			if (typeof(BrowserInvisibleTextBoxViewExtension).Log().IsEnabled(LogLevel.Trace))
			{
				typeof(BrowserInvisibleTextBoxViewExtension).Log().Trace($"OnNativeBlur: focused element is {focused?.GetType().Name ?? "null"}");
			}
			// In MT the notification is applied later: focus may already be on another TextBox, which must keep it.
			if (focused is Control control and (ITextBoxHost or RichEditBox)
				&& (ownerHandle == IntPtr.Zero || control.Visual.Handle == ownerHandle))
			{
				control.Unfocus();
			}
		}
		catch (Exception e)
		{
			// A managed exception must not cross back into the JS DOM-event callback.
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	[JSExport]
	private static void OnEnterKeyPressed() => RunFromNative(() =>
	{
		var xamlRoot = WebAssemblyWindowWrapper.Instance.XamlRoot;

		if (FocusManager.GetFocusedElement(xamlRoot!) is Control control and (ITextBoxHost or RichEditBox))
		{
			var keyArgs = new KeyRoutedEventArgs(control, VirtualKey.Enter, VirtualKeyModifiers.None);
			control.RaiseEvent(UIElement.KeyDownEvent, keyArgs);

			keyArgs.Handled = false;
			control.RaiseEvent(UIElement.KeyUpEvent, keyArgs);
		}
	});

	[JSExport]
	private static Task OnEnterKeyPressedAsync()
	{
		OnEnterKeyPressed();

		return Task.CompletedTask;
	}

	// The "overlay layer" is the DOM, which is always present.
	public bool IsOverlayLayerInitialized(XamlRoot xamlRoot) => true;

	public void StartEntry(bool suppressSoftwareKeyboard = false)
	{
		_suppressSoftwareKeyboard = suppressSoftwareKeyboard;
		// The input takes this TextBox's text, which its next keystroke writes whole.
		SetElementText(null, -1);
		_isNativeInputReadOnly = GetIsReadOnly();
		var host = _view.Host;
		_isNativeInputActive = NativeMethods.Focus(
			host?.Owner.Visual.Handle ?? 0,
			host is TextBoxCore,
			_view.IsPasswordBox,
			host?.Text,
			host switch
			{
				TextBoxCore core => core.AcceptsReturn,
				RichEditBox richEditBox => richEditBox.AcceptsReturn,
				_ => false,
			},
			suppressSoftwareKeyboard ? "none" : GetInputModeValue(),
			GetEnterKeyHintValue(),
			_isNativeInputReadOnly);

		if (_isNativeInputActive)
		{
			InvalidateLayout(); // we create the native <input /> object in Focus, so we should make sure to update the layout
			NativeMethods.SetTextPredictionEnabled(GetTextPredictionEnabled());
			NativeMethods.SetSpellCheckEnabled(GetSpellCheckEnabled());
			PushSelection(SelectionStart, SelectionLength);
		}
	}

	public void EndEntry()
	{
		if (_isNativeInputActive)
		{
			if (NativeMethods.HasInput())
			{
				// The handle lets the JS side ignore this blur when another TextBox has already
				// taken over the shared input (focus moving between TextBoxes).
				NativeMethods.Blur(_view.Host?.Owner.Visual.Handle ?? 0);
			}
			SetElementText(null, -1);
			_isNativeInputActive = false;
			_suppressSoftwareKeyboard = false;
		}
	}

	internal static void DetachNativeInputPreservingFocus()
	{
		SetElementText(null, -1);
		NativeMethods.Detach();
	}

	internal static void InvalidateComposition()
	{
		SetElementText(null, -1);
		NativeMethods.InvalidateComposition();
	}

	internal static void RestartComposition()
	{
		SetElementText(null, -1);
		NativeMethods.RestartComposition();
	}

	public void UpdateSize()
	{
		if (!IsHostFocused)
		{
			// The invisible <input /> instance is shared between all TextBoxes, so only propagate state from managed to native
			// when this TextBox is the one in focus
			return;
		}

		if (_view.Core?.ContentElement is not { } contentElement)
		{
			return;
		}

		// We deliberately track the ContentElement and not the DisplayBlock: the DisplayBlock shrink-wraps the
		// text, so using it would make the <input /> grow by one character's width on every keystroke. Browser
		// password managers anchor their affordances to the <input /> bounds, so a growing element makes them
		// visibly drift across the field. This matches OverlayTextBoxViewExtension on the other Skia targets.
		// Advisory: on iOS the JS side keeps the input off-screen and ignores size and position.
		var (width, height) = GetContentSize(contentElement);
		NativeMethods.UpdateSize(width, height);
	}

	/// <summary>
	/// The area the text is actually laid out in: the ContentElement without its padding.
	/// </summary>
	private static (double Width, double Height) GetContentSize(Control contentElement)
		=> (Math.Max(0, contentElement.ActualWidth - contentElement.Padding.Horizontal()),
			Math.Max(0, contentElement.ActualHeight - contentElement.Padding.Vertical()));

	public void UpdatePosition()
	{
		if (!IsHostFocused)
		{
			// The invisible <input /> instance is shared between all TextBoxes, so only propagate state from managed to native
			// when this TextBox is the one in focus
			return;
		}

		if (_view.Core?.ContentElement is not { } contentElement)
		{
			return;
		}

		// Anchored on the ContentElement for the same reason as UpdateSize: the DisplayBlock moves as the text
		// scrolls or is re-aligned, which would drag the <input /> away from the field it belongs to.
		// Advisory: on iOS the JS side keeps the input off-screen and ignores size and position.
		var p = contentElement
			.TransformToVisual(null)
			.TransformPoint(new Point(contentElement.Padding.Left, contentElement.Padding.Top));

		// Under RightToLeft the subtree is mirrored, so that transformed point lands on the *right* edge of the
		// content area while CSS positions the <input /> by its left edge. Shift it by the content width, not by
		// RenderSize.Width: the latter still includes the padding that was just excluded, which would place the
		// element a padding's worth too far to the left.
		var x = _view.Core?.FlowDirection is FlowDirection.RightToLeft
			? p.X - GetContentSize(contentElement).Width
			: p.X;

		NativeMethods.UpdatePosition(x, p.Y);
	}

	public void NotifyImePositionChanged()
	{
		if (IsHostFocused)
		{
			PushSelection(SelectionStart, SelectionLength);
		}
	}

	public void InvalidateLayout()
	{
		UpdateSize();
		UpdatePosition();
	}

	public void SetText(string text)
	{
		if (!IsHostFocused)
		{
			// The invisible <input /> instance is shared between all TextBoxes, so only propagate state from managed to native
			// when this TextBox is the one in focus
			return;
		}

		// The TextBox took the browser's edit as is, and nothing was written to the input in between (a handler setting Text
		// to something else and back would have).
		if (_textFromNative is { } fromNative
			&& ReferenceEquals(_elementText, fromNative)
			&& string.Equals(text, fromNative, StringComparison.Ordinal))
		{
			return;
		}

		// A keystroke the multi-line TextBox applied (desktop keyboards) is written as an edit, a Text set by its handlers
		// included: the browser lays out its textarea again for a whole value, an input costs the same either way. Outside a
		// keystroke (focus, an app's Text, paste, undo, a composition, an edit of the browser's that the TextBox changed) the
		// whole text is written, which also resets what the browser and the soft keyboard know of it.
		if (_view.Core is { IsApplyingKeystroke: true, AcceptsReturn: true, IsPassword: false } && TryWriteEdit(text))
		{
			return;
		}

		var version = NativeMethods.SetText(text);
		SetElementText(version >= 0 ? text : null, version);
	}

	// Edits longer than this (a TextChanging handler replacing the text, say) are written whole.
	private const int MaxEditLength = 256;

	private static bool TryWriteEdit(string text)
	{
		if (_elementText is not { } elementText)
		{
			return false;
		}

		var (start, removedLength, insertedLength) = FindEdit(elementText, text);
		if (removedLength == 0 && insertedLength == 0)
		{
			// Nothing to edit: the whole write compares with the input itself.
			return false;
		}

		if (removedLength > MaxEditLength || insertedLength > MaxEditLength)
		{
			return false;
		}

		var version = NativeMethods.ApplyEdit(_elementVersion, elementText.Length, start, removedLength, text.Substring(start, insertedLength));
		SetElementText(version >= 0 ? text : null, version);
		return version >= 0;
	}

	// The edit that turns before into after: the range of before it replaces and the length of what it puts there. A
	// surrogate pair stays whole on both sides: a lone surrogate doesn't survive the trip between .NET and JavaScript.
	internal static (int Start, int RemovedLength, int InsertedLength) FindEdit(string before, string after)
	{
		var start = before.AsSpan().CommonPrefixLength(after);
		if (start > 0 && char.IsHighSurrogate(before[start - 1]))
		{
			start--;
		}

		var suffix = CommonSuffixLength(before.AsSpan(start), after.AsSpan(start));
		if (suffix > 0 && char.IsLowSurrogate(before[^suffix]))
		{
			suffix--;
		}

		return (start, before.Length - start - suffix, after.Length - start - suffix);
	}

	private static int CommonSuffixLength(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
	{
		const int Chunk = 64;
		var max = Math.Min(a.Length, b.Length);
		var length = 0;
		// Whole chunks first, which compare vectorized.
		while (max - length >= Chunk && a.Slice(a.Length - length - Chunk, Chunk).SequenceEqual(b.Slice(b.Length - length - Chunk, Chunk)))
		{
			length += Chunk;
		}

		while (length < max && a[a.Length - 1 - length] == b[b.Length - 1 - length])
		{
			length++;
		}

		return length;
	}

	public void ReplaceText(int start, int length, string replacement)
	{
		if (!IsHostFocused)
		{
			return;
		}
		NativeMethods.ReplaceText(start, length, replacement);
	}

	public void Select(int start, int length)
	{
		if (!IsHostFocused)
		{
			// The invisible <input /> instance is shared between all TextBoxes, so only propagate state from managed to native
			// when this TextBox is the one in focus
			return;
		}
		PushSelection(start, length);
	}

	private void PushSelection(int start, int length)
	{
		if (_isApplyingNativeSelection)
		{
			return;
		}

		NativeMethods.UpdateSelection(start, length, SelectionDirection, _isSyncingFromNative);
	}

	// Since we don't actually use the <input /> visually, do we don't need to take care of any of the visual aspects
	public void UpdateNativeView() { }
	public void SetPasswordRevealState(PasswordRevealState passwordRevealState) { }
	public void UpdateProperties()
	{
		if (!IsHostFocused)
		{
			// The invisible <input /> instance is shared between all TextBoxes, so only propagate state from managed to native
			// when this TextBox is the one in focus
			return;
		}
		var isReadOnly = GetIsReadOnly();
		if (_isNativeInputActive && isReadOnly != _isNativeInputReadOnly && !WasmImeTextBoxExtension.Instance.IsComposing)
		{
			// A browser shows or hides the soft keyboard when its input takes focus, not when readOnly flips on the focused
			// one: the TextBox enters a new input, as on focus. During a composition, the input it is in stays.
			StartEntry(_suppressSoftwareKeyboard);
			return;
		}
		if (GetEnterKeyHintValue() is { } enterKeyHintValue)
		{
			NativeMethods.SetEnterKeyHint(enterKeyHintValue);
		}
		NativeMethods.SetInputMode(_suppressSoftwareKeyboard ? "none" : GetInputModeValue());
		NativeMethods.SetTextPredictionEnabled(GetTextPredictionEnabled());
		NativeMethods.SetSpellCheckEnabled(GetSpellCheckEnabled());
		NativeMethods.SetAcceptsReturn(GetAcceptsReturn());
		NativeMethods.SetReadOnly(isReadOnly);
		_isNativeInputReadOnly = isReadOnly;
	}

	public int GetSelectionStart() => 0;
	public int GetSelectionLength() => 0;
	// Read before the TextBox applies the input's edit: the selection the edit started from, which a reverted edit restores.
	public int GetSelectionStartBeforeKeyDown() => SelectionStart;
	public int GetSelectionLengthBeforeKeyDown() => SelectionLength;

	private string GetEnterKeyHintValue()
	{
		if (_view.Core is { } core)
		{
			return TextBoxExtensions.GetInputReturnType(core.Owner).ToEnterKeyHintValue();
		}

		return "";
	}

	private string GetInputModeValue()
	{
		if (_view.Host is IImeSessionHost host)
		{
			return host.InputScope.ToInputModeValue();
		}
		return "";
	}

	private bool GetTextPredictionEnabled() => (_view.Host as IImeSessionHost)?.IsTextPredictionEnabled ?? true;

	private bool GetSpellCheckEnabled() => _view.Host?.IsSpellCheckEnabled ?? true;

	private bool GetAcceptsReturn() => _view.Host is IImeSessionHost { AcceptsReturn: true };

	// WinUI doesn't show the touch keyboard for a read-only TextBox.
	private bool GetIsReadOnly() => _view.Host switch
	{
		TextBoxCore core => core.IsReadOnly,
		RichEditBox richEditBox => richEditBox.IsReadOnly,
		_ => false,
	};

	private static partial class NativeMethods
	{
		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.initialize")]
		public static partial void Initialize();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.setText")]
		public static partial int SetText(string text);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.applyEdit")]
		public static partial int ApplyEdit(int version, int length, int start, int removedLength, string inserted);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.keepHistoryCommands")]
		public static partial void KeepHistoryCommands(bool canUndo, bool canRedo);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.replaceText")]
		public static partial void ReplaceText(int start, int length, string replacement);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.invalidateComposition")]
		public static partial void InvalidateComposition();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.restartComposition")]
		public static partial void RestartComposition();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.focus")]
		public static partial bool Focus(IntPtr handle, bool isTextBox, bool isPassword, string? text, bool acceptsReturn, string inputMode, string enterKeyHint, bool isReadOnly);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.blur")]
		public static partial void Blur(IntPtr handle);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.detach")]
		public static partial void Detach();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.hasInput")]
		public static partial bool HasInput();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.updateSize")]
		public static partial void UpdateSize(double width, double height);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.updatePosition")]
		public static partial void UpdatePosition(double x, double y);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.updateSelection")]
		public static partial void UpdateSelection(int start, int length, string direction, bool syncingFromNative);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.getSelectionState")]
		[return: JSMarshalAs<JSType.Array<JSType.Number>>]
		public static partial int[] GetSelectionState();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.getValue")]
		public static partial string GetValue();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.setEnterKeyHint")]
		public static partial void SetEnterKeyHint(string setEnterKeyHint);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.setReadOnly")]
		public static partial void SetReadOnly(bool isReadOnly);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.setInputMode")]
		public static partial void SetInputMode(string inputMode);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.setTextPredictionEnabled")]
		public static partial void SetTextPredictionEnabled(bool enabled);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.setSpellCheckEnabled")]
		public static partial void SetSpellCheckEnabled(bool enabled);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.setAcceptsReturn")]
		public static partial void SetAcceptsReturn(bool acceptsReturn);
	}
}
