using System;
using System.Collections.Generic;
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
	private readonly TextBoxView _view;
	private bool _isNativeInputActive;
	private bool _suppressSoftwareKeyboard;
	// The hint the input was given when this TextBox took it.
	private string _autocapitalize = "";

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

	// The edit replaced removedText at editStart with insertedLength characters of text. removedText is null when the input only
	// reports its value again.
	[JSExport]
	private static void OnInputTextChanged(string text, int selectionStart, int selectionLength, int editStart, string? removedText, int insertedLength, bool isComposing) => RunSyncingFromNative(() =>
	{
		var xamlRoot = WebAssemblyWindowWrapper.Instance.XamlRoot;
		// We are expecting this to be called only when the TextBox is focused, as it's the result of an interaction with the native HTML input.
		switch (FocusManager.GetFocusedElement(xamlRoot!))
		{
			case ITextBoxHost { Core: { } core }:
				// A multi-line TextBox's textarea breaks lines with \n where the TextBox uses \r: a text differing only
				// by them is not an edit of the TextBox's own, which it would echo back and revert the caret for.
				text = text.Replace('\n', '\r');
				// Only casing reads the edit. One that doesn't fit the text is left out, so the TextBox compares the texts.
				IReadOnlyList<NativeTextEdit>? edits = null;
				if (core.CharacterCasing != CharacterCasing.Normal)
				{
					edits = removedText is null ? []
						: editStart >= 0 && insertedLength >= 0 && editStart <= text.Length - insertedLength
							? [new NativeTextEdit(editStart, removedText.Replace('\n', '\r'), text.Substring(editStart, insertedLength), isComposing)]
							: null;
				}

				core.ApplyNativeInput(text, selectionStart, selectionLength, edits);
				break;
			case RichEditBox richEditBox:
				richEditBox.UpdateTextFromNative(text, selectionStart, selectionLength);
				break;
		}
	});

	[JSExport]
	private static Task OnInputTextChangedAsync(string text, int selectionStart, int selectionLength, int editStart, string? removedText, int insertedLength, bool isComposing, int generation)
	{
		// Queued by the browser thread: if the TextBox has written to the input since, the input's state is what counts.
		var state = NativeMethods.GetSelectionState();
		if (state.Length > 0 && state[0] != generation)
		{
			text = NativeMethods.GetValue();
			selectionStart = state[1];
			selectionLength = state[2];
			removedText = null;
		}

		OnInputTextChanged(text, selectionStart, selectionLength, editStart, removedText, insertedLength, isComposing);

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
		var state = NativeMethods.GetSelectionState();
		if (state.Length > 0 && state[0] != generation)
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
		_autocapitalize = GetAutocapitalizeValue();
		var host = _view.Host;
		_isNativeInputActive = NativeMethods.Focus(
			host?.Owner.Visual.Handle ?? 0,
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
			_autocapitalize);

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
			_isNativeInputActive = false;
			_suppressSoftwareKeyboard = false;
		}
	}

	internal static void DetachNativeInputPreservingFocus() => NativeMethods.Detach();

	internal static void InvalidateComposition() => NativeMethods.InvalidateComposition();

	internal static void RestartComposition() => NativeMethods.RestartComposition();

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
		NativeMethods.SetText(text);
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
		if (_isNativeInputActive && _autocapitalize != GetAutocapitalizeValue() && !IsHostComposing)
		{
			// The keyboard only reads the hint when an input gets focus, so the TextBox takes the entry again with a new one.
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

	private bool IsHostComposing => _view.Host is IImeSessionHost { IsComposing: true };

	private bool GetAcceptsReturn() => _view.Host is IImeSessionHost { AcceptsReturn: true };

	// The TextBox cases what is entered anyway; the keyboard's shift state only shows what will be typed.
	private string GetAutocapitalizeValue() => (_view.Host as IImeSessionHost)?.CharacterCasing switch
	{
		CharacterCasing.Upper => "characters",
		CharacterCasing.Lower => "none",
		_ => "",
	};

	private static partial class NativeMethods
	{
		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.initialize")]
		public static partial void Initialize();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.setText")]
		public static partial void SetText(string text);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.replaceText")]
		public static partial void ReplaceText(int start, int length, string replacement);

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.invalidateComposition")]
		public static partial void InvalidateComposition();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.restartComposition")]
		public static partial void RestartComposition();

		[JSImport("globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.focus")]
		public static partial bool Focus(IntPtr handle, bool isPassword, string? text, bool acceptsReturn, string inputMode, string enterKeyHint, string autocapitalize);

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
