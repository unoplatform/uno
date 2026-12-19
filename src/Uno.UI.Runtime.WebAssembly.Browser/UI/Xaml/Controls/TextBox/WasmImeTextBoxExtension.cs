#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Xaml.Controls.Extensions;

namespace Uno.UI.Runtime;

/// <summary>
/// WASM browser implementation of <see cref="IImeTextBoxExtension"/>.
/// Bridges browser composition events to the managed TextBox composition event lifecycle
/// (Started → Updated → Completed → Ended). The browser applies the composition to the hidden input, whose
/// text is synced to the TextBox like any other input, so every event reports the text as already applied.
/// A composition is reported from its first text change, since an IME can mark existing text as composing.
/// </summary>
internal sealed partial class WasmImeTextBoxExtension : IImeTextBoxExtension
{
	internal static WasmImeTextBoxExtension Instance { get; } = new();

	private bool _isComposing;
	private bool _restartPending;
	private int _compositionStart = -1;

	public bool IsComposing => _isComposing;

	/// <summary>Where the browser's composition starts in the input's text (0 until reported), or -1 when there is none.</summary>
	internal int CompositionStart => _isComposing ? Math.Max(_compositionStart, 0) : -1;

	public event EventHandler? CompositionStarted;
	public event EventHandler<ImeCompositionEventArgs>? CompositionUpdated;
	public event EventHandler<ImeCompositionEventArgs>? CompositionCompleted;
	public event EventHandler<ImePartialCompositionEventArgs>? CompositionPartiallyCommitted
	{
		add { }
		remove { }
	}
	public event EventHandler<ImeCompositionEventArgs>? CompositionCanceled;
	public event EventHandler? CompositionEnded;

	public void StartImeSession(IImeSessionHost host, ImeSessionActivation activation)
	{
		if (host is TextBoxCore { IsPassword: true })
		{
			return;
		}
		if (_restartPending)
		{
			BrowserInvisibleTextBoxViewExtension.RestartComposition();
			_restartPending = false;
		}
	}

	public void UpdateImeSession(IImeSessionHost host, ImeSessionUpdate update)
	{
		if ((update & (
			ImeSessionUpdate.InputScope |
			ImeSessionUpdate.TextPrediction |
			ImeSessionUpdate.AcceptsReturn |
			ImeSessionUpdate.SpellCheck)) != 0)
		{
			host.TextBoxView?.UpdateProperties();
		}
	}

	public Task<IReadOnlyList<string>> GetLinguisticAlternativesAsync(string compositionText, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
	}

	public event EventHandler<ImeCandidateWindowBoundsChangedEventArgs>? CandidateWindowBoundsChanged
	{
		add { }
		remove { }
	}

	public void EndImeSession()
	{
		_restartPending = _isComposing;
		BrowserInvisibleTextBoxViewExtension.InvalidateComposition();
		if (_isComposing)
		{
			_isComposing = false;
			CompositionEnded?.Invoke(this, EventArgs.Empty);
		}
	}

	// The host refused an edit of the composition (BeforeTextChanging, read-only) or cut its text before the composition:
	// its text goes back to the input at once instead of when the composition ends, so the keyboard's next keystrokes
	// build on the text the host kept. Replacing the input's value ends the browser's composition, so it ends for the
	// host too. Returns whether one was open.
	internal static bool EndRefusedComposition()
	{
		if (!Instance._isComposing)
		{
			return false;
		}

		BrowserInvisibleTextBoxViewExtension.InvalidateComposition();
		Instance._isComposing = false;
		Instance.CompositionEnded?.Invoke(Instance, EventArgs.Empty);
		return true;
	}

	[JSExport]
	private static void OnCompositionStarted()
	{
		Instance._isComposing = true;
		Instance._compositionStart = -1;
		BrowserInvisibleTextBoxViewExtension.RunSyncingFromNative(static () => Instance.CompositionStarted?.Invoke(Instance, EventArgs.Empty));
	}

	[JSExport]
	private static Task OnCompositionStartedAsync()
	{
		OnCompositionStarted();

		return Task.CompletedTask;
	}

	[JSExport]
	private static void OnCompositionUpdated(string text, int cursorPosition, int compositionStart)
	{
		if (!Instance._isComposing)
		{
			return;
		}
		Instance._compositionStart = compositionStart;
		BrowserInvisibleTextBoxViewExtension.RunSyncingFromNative(() => Instance.CompositionUpdated?.Invoke(Instance, new ImeCompositionEventArgs(text, cursorPosition, textAlreadyApplied: true, compositionStart: compositionStart)));
	}

	[JSExport]
	private static Task OnCompositionUpdatedAsync(string text, int cursorPosition, int compositionStart)
	{
		OnCompositionUpdated(text, cursorPosition, compositionStart);

		return Task.CompletedTask;
	}

	[JSExport]
	private static void OnCompositionCompleted(string text)
	{
		if (!Instance._isComposing)
		{
			return;
		}
		Instance._isComposing = false;
		BrowserInvisibleTextBoxViewExtension.RunSyncingFromNative(() =>
		{
			Instance.CompositionCompleted?.Invoke(Instance, new ImeCompositionEventArgs(text, textAlreadyApplied: true));
			Instance.CompositionEnded?.Invoke(Instance, EventArgs.Empty);
		});
	}

	[JSExport]
	private static Task OnCompositionCompletedAsync(string text)
	{
		OnCompositionCompleted(text);

		return Task.CompletedTask;
	}

	[JSExport]
	private static void OnCompositionEnded()
	{
		if (!Instance._isComposing)
		{
			return;
		}

		Instance._isComposing = false;
		BrowserInvisibleTextBoxViewExtension.RunSyncingFromNative(static () => Instance.CompositionEnded?.Invoke(Instance, EventArgs.Empty));
	}

	[JSExport]
	private static Task OnCompositionEndedAsync()
	{
		OnCompositionEnded();

		return Task.CompletedTask;
	}

	[JSExport]
	private static void OnCompositionCanceled()
	{
		if (!Instance._isComposing)
		{
			return;
		}

		Instance._isComposing = false;
		BrowserInvisibleTextBoxViewExtension.RunSyncingFromNative(static () =>
		{
			Instance.CompositionCanceled?.Invoke(Instance, new ImeCompositionEventArgs(string.Empty, textAlreadyApplied: true));
			Instance.CompositionEnded?.Invoke(Instance, EventArgs.Empty);
		});
	}

	[JSExport]
	private static Task OnCompositionCanceledAsync()
	{
		OnCompositionCanceled();

		return Task.CompletedTask;
	}
}
