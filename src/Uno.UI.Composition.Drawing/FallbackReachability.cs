#nullable enable

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using Uno.Foundation.Logging;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// Whether the fallback fonts may be requested from their host now. A request that doesn't return the file pauses requests:
/// 30 seconds, then 1, 2 and 4 minutes after further failures in a row, then 5 minutes each time. While a pause runs, the
/// texts drawn without a fallback font are laid out again when it ends, and their lookups make the next requests. Any answer
/// from the host, or the browser's online event, ends a pause at once. A content security policy that blocks the host stops
/// requests for the page (a preload still tries).
/// </summary>
internal sealed partial class FallbackReachability
{
	private static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(30);
	private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

	private readonly Func<TimeSpan> _now;
	private readonly Func<TimeSpan, CancellationToken, Task> _delay;
	private readonly Func<string, string> _fileName;
	private readonly Func<string, bool> _isFallbackHost;
	private int _failures;
	private int _epoch;
	private TimeSpan _pausedUntil;
	private bool _blockedByPolicy;
	private CancellationTokenSource? _pauseEnd;
	private TimeSpan _pauseEndAt;
	// The files not fetched while downloads are paused, for the log: the first few, and how many.
	private readonly List<string> _notFetched = new();
	private readonly HashSet<string> _notFetchedFiles = new(StringComparer.Ordinal);
	private bool _notFetchedLogged;
	private static bool _listening;
	// Every instance hears the one set of browser listeners.
	private static readonly List<WeakReference<FallbackReachability>> _instances = new();

	/// <summary>Log lines written about failed font downloads, by every service. For tests.</summary>
	internal static int LoggedForTests { get; set; }

	/// <summary>The last warning or information line about the downloads. For tests.</summary>
	internal static string? LastLogForTests { get; set; }

	/// <summary>Lookups that found nothing because downloads were paused, so far: a text that saw it change asks again later.</summary>
	internal static int PausedLookups { get; set; }

	/// <summary>
	/// Raised when the texts drawn without a fallback font should be laid out again: a pause ended, or a request succeeded after
	/// failures, or the browser is back online.
	/// </summary>
	internal static event EventHandler? Recovered;

	/// <summary>Whether some text drew without a fallback font during a failure or a pause; set by the text layer.</summary>
	internal static Func<bool>? HasWaitingTexts { get; set; }

	/// <param name="now">A monotonic clock; the system's tick count by default (tests move it).</param>
	/// <param name="delay">Waits for a pause's end; <see cref="Task.Delay(TimeSpan, CancellationToken)"/> by default.</param>
	/// <param name="fileName">The file a family is downloaded from, for the log; the family's name by default.</param>
	/// <param name="isFallbackHost">Whether a host serves the fallback fonts, for the content security policy check.</param>
	public FallbackReachability(
		Func<TimeSpan>? now = null,
		Func<TimeSpan, CancellationToken, Task>? delay = null,
		Func<string, string>? fileName = null,
		Func<string, bool>? isFallbackHost = null)
	{
		_now = now ?? (static () => TimeSpan.FromMilliseconds(Environment.TickCount64));
		_delay = delay ?? Task.Delay;
		_fileName = fileName ?? (static family => family);
		_isFallbackHost = isFallbackHost ?? (static _ => false);
		lock (_instances)
		{
			_instances.RemoveAll(static instance => !instance.TryGetTarget(out _));
			_instances.Add(new WeakReference<FallbackReachability>(this));
		}

		// From the start: the browser reports a blocked request before the request fails.
		ListenToBrowser();
	}

	/// <summary>Whether a request may be made now. A preload's request is made regardless.</summary>
	public bool CanRequest => !_blockedByPolicy && _now() >= _pausedUntil;

	/// <summary>The count of failures so far: a request remembers it when it starts, so that failures of one moment count once.</summary>
	public int Epoch => _epoch;

	/// <summary>
	/// Whether a failure means the request didn't return the file: no response, a timeout, a body that stopped. An HTTP error
	/// status is an answer about that one file instead.
	/// </summary>
	public static bool DidNotReturnFile(Exception error)
		=> error is not HttpRequestException { StatusCode: not null };

	/// <summary>
	/// Records a request that didn't return the file, and pauses requests. It counts only if no other failure was recorded since
	/// the request started (<paramref name="startEpoch"/>): requests that were in flight together fail as one. While the content
	/// security policy blocks the host (a preload's request), it changes nothing.
	/// </summary>
	public void ReportFailure(string family, Exception error, int startEpoch)
	{
		var file = _fileName(family);
		if (_blockedByPolicy || startEpoch != _epoch)
		{
			typeof(FallbackReachability).LogDebug()?.Debug(_blockedByPolicy
				? $"Couldn't download the fallback font {file} ({error.Message}); the page's content security policy blocks its host."
				: $"Couldn't download the fallback font {file} ({error.Message}), started before the current pause.");
			return;
		}

		_epoch++;
		if (_failures++ == 0)
		{
			LoggedForTests++;
			LastLogForTests = $"Couldn't download the fallback font {file} ({error.Message}). Fallback font downloads are paused, and text that needs one (emoji, other scripts, symbols) is drawn without it; it is tried again in {FirstPause.TotalSeconds:0} seconds, then less often, and at once when the browser is back online. To draw it without the network, ship {file} as {NotoFontFallbackService.PackagedFontFolder}{file}.";
			typeof(FallbackReachability).LogWarn()?.Warn(LastLogForTests);
		}
		else
		{
			NoteNotFetched(family);
			typeof(FallbackReachability).LogDebug()?.Debug($"Couldn't download the fallback font {file} ({error.Message}), {_failures} times in a row.");
			if (!_notFetchedLogged)
			{
				// Once per outage, the next failure names what wasn't fetched meanwhile: what an app would ship to draw it offline.
				_notFetchedLogged = true;
				LoggedForTests++;
				LastLogForTests = $"Not fetched while fallback font downloads were paused: {string.Join(", ", _notFetched)}{(_notFetchedFiles.Count > _notFetched.Count ? $" and {_notFetchedFiles.Count - _notFetched.Count} more" : "")}. To draw the text that needs them without the network, ship these files under {NotoFontFallbackService.PackagedFontFolder}.";
				typeof(FallbackReachability).LogWarn()?.Warn(LastLogForTests);
			}
		}

		var pause = TimeSpan.FromTicks(Math.Min(FirstPause.Ticks << Math.Min(_failures - 1, 10), LongestPause.Ticks));
		_pausedUntil = _now() + pause;
		ArmPauseEnd();
	}

	/// <summary>Records a family that wasn't fetched because downloads are paused, for the log.</summary>
	public void NoteNotFetched(string family)
	{
		var file = _fileName(family);
		if (_notFetchedFiles.Add(file) && _notFetched.Count < 5)
		{
			_notFetched.Add(file);
		}
	}

	/// <summary>Records a request that the host answered: a file, or an error for one file.</summary>
	public void ReportAnswered()
	{
		if (_failures > 0 || _blockedByPolicy)
		{
			Reset("a download succeeded");
		}
	}

	/// <summary>The browser's <c>online</c> event.</summary>
	public void OnBrowserOnline()
	{
		if (_failures > 0 && !_blockedByPolicy)
		{
			Reset("the browser is back online");
		}
	}

	/// <summary>
	/// The browser's <c>securitypolicyviolation</c> event, for a request to <paramref name="blockedUri"/>. Only a fetch that an
	/// enforced policy blocks counts: a report-only policy raises the event while the request goes through.
	/// </summary>
	public void OnPolicyViolation(string blockedUri, string directive, string disposition)
	{
		if (_blockedByPolicy
			|| disposition != "enforce"
			|| directive != "connect-src"
			|| !Uri.TryCreate(blockedUri, UriKind.Absolute, out var blocked)
			|| !_isFallbackHost(blocked.Host))
		{
			return;
		}

		_blockedByPolicy = true;
		CancelPauseEnd();
		LoggedForTests++;
		LastLogForTests = $"The page's content security policy ({directive}) blocks {blocked.Host}: fallback fonts aren't downloaded on this page, and text that needs one (emoji, other scripts, symbols) is drawn without it. Allow {blocked.Host} in the policy's connect-src, or ship the fonts under {NotoFontFallbackService.PackagedFontFolder}, to draw it.";
		typeof(FallbackReachability).LogWarn()?.Warn(LastLogForTests);
	}

	/// <summary>Arms the one wait for the pause's end, when a text is waiting for a font; the text layer calls it when one starts to.</summary>
	public void ArmPauseEnd()
	{
		if (_blockedByPolicy || _failures == 0 || HasWaitingTexts?.Invoke() != true)
		{
			return;
		}

		// A failure during the pause (a preload's) moves its end: the wait follows it.
		if (_pauseEnd is not null)
		{
			if (_pauseEndAt == _pausedUntil)
			{
				return;
			}

			CancelPauseEnd();
		}

		var pauseEnd = _pauseEnd = new CancellationTokenSource();
		_pauseEndAt = _pausedUntil;
		_ = RelayOutAfter(_pausedUntil - _now(), pauseEnd);
	}

	/// <summary>Arms the wait for every instance in a pause.</summary>
	internal static void ArmPauseEnds()
	{
		foreach (var instance in LiveInstances())
		{
			instance.ArmPauseEnd();
		}
	}

	private async Task RelayOutAfter(TimeSpan wait, CancellationTokenSource pauseEnd)
	{
		try
		{
			await _delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, pauseEnd.Token);
		}
		catch (OperationCanceledException)
		{
			return;
		}

		if (_pauseEnd == pauseEnd)
		{
			_pauseEnd = null;
			pauseEnd.Dispose();
			Recovered?.Invoke(this, EventArgs.Empty);
		}
	}

	// The delay took the token when the wait was armed, and the wait only compares references after it: nothing reads the
	// token once it is cancelled (every caller runs on the UI thread).
	private void CancelPauseEnd()
	{
		if (_pauseEnd is { } pauseEnd)
		{
			pauseEnd.Cancel();
			pauseEnd.Dispose();
			_pauseEnd = null;
		}
	}

	private void Reset(string reason)
	{
		_failures = 0;
		_notFetched.Clear();
		_notFetchedFiles.Clear();
		_notFetchedLogged = false;
		_pausedUntil = default;
		_blockedByPolicy = false;
		CancelPauseEnd();
		typeof(FallbackReachability).LogInfo()?.Info($"Fallback font downloads resumed ({reason}).");
		Recovered?.Invoke(this, EventArgs.Empty);
	}

	private static List<FallbackReachability> LiveInstances()
	{
		List<FallbackReachability> live = new();
		lock (_instances)
		{
			foreach (var instance in _instances)
			{
				if (instance.TryGetTarget(out var target))
				{
					live.Add(target);
				}
			}
		}

		return live;
	}

	private static void ListenToBrowser()
	{
		// With threads, the page's thread can't call .NET synchronously: the listeners would only throw. The pauses still apply.
		if (!OperatingSystem.IsBrowser() || global::Uno.Foundation.WebAssemblyThreading.IsThreadingEnabled || _listening)
		{
			return;
		}

		_listening = true;
		try
		{
			NativeMethods.AddEventListener("online", static () =>
			{
				foreach (var instance in LiveInstances())
				{
					instance.OnBrowserOnline();
				}
			});
			NativeMethods.AddEventListenerWithEvent("securitypolicyviolation", static violation =>
			{
				using (violation)
				{
					var blockedUri = violation.GetPropertyAsString("blockedURI") ?? "";
					var directive = violation.GetPropertyAsString("effectiveDirective") ?? violation.GetPropertyAsString("violatedDirective") ?? "";
					var disposition = violation.GetPropertyAsString("disposition") ?? "";
					foreach (var instance in LiveInstances())
					{
						instance.OnPolicyViolation(blockedUri, directive, disposition);
					}
				}
			});
		}
		catch (Exception e)
		{
			typeof(FallbackReachability).LogDebug()?.Debug($"Can't listen to the browser's online and securitypolicyviolation events ({e.Message}).");
		}
	}

	private static partial class NativeMethods
	{
		[JSImport("globalThis.addEventListener")]
		internal static partial void AddEventListener(string type, [JSMarshalAs<JSType.Function>] Action listener);

		[JSImport("globalThis.addEventListener")]
		internal static partial void AddEventListenerWithEvent(string type, [JSMarshalAs<JSType.Function<JSType.Object>>] Action<JSObject> listener);
	}
}
