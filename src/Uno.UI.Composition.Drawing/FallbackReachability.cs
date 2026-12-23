#nullable enable

using System;
using System.Collections.Generic;
using System.Net.Http;
using Uno.Foundation.Logging;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// Whether the fallback fonts may be requested from their host now. A second request in a row that doesn't return the file
/// pauses requests (the first is taken as dropped): 30 seconds, then 1, 2 and 4 minutes after further failures in a row,
/// then 5 minutes. Nothing is scheduled: once a pause has run out, the next lookup that needs a fallback font makes the
/// next request. After <see cref="MaxFailures"/> failures that pause, requests stop for the session (a preload still
/// tries). Any answer from the host starts the count over, and the texts drawn without a font are laid out again.
/// </summary>
internal sealed class FallbackReachability
{
	private static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(30);
	private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

	// Every pause, up to the longest, has been tried: the host is taken as blocked (a proxy, a content security policy).
	internal const int MaxFailures = 6;

	private readonly Func<TimeSpan> _now;
	private readonly Func<string, string> _fileName;
	private int _failures;
	// True at the start too: with no answer yet, nothing would lay out again the text that a dropped first request left blank.
	private bool _hasAnswered = true;
	private TimeSpan _pausedUntil;
	// The files not fetched while downloads are paused, for the log: the first few, and how many.
	private readonly List<string> _notFetched = new();
	private readonly HashSet<string> _notFetchedFiles = new(StringComparer.Ordinal);
	private bool _notFetchedLogged;

	/// <summary>Log lines written about failed font downloads, by every service. For tests.</summary>
	internal static int LoggedForTests { get; set; }

	/// <summary>The last warning about the downloads. For tests.</summary>
	internal static string? LastLogForTests { get; set; }

	/// <summary>Raised when the host answers after a failure: a text drawn without a fallback font may get it now.</summary>
	internal static event EventHandler? Recovered;

	/// <summary>Whether the host hasn't answered since a failure: a text that finds no font now may get one when it does.</summary>
	internal static bool IsHostFailing { get; set; }

	/// <param name="now">A monotonic clock; the system's tick count by default (tests move it).</param>
	/// <param name="fileName">The file a family is downloaded from, for the log; the family's name by default.</param>
	public FallbackReachability(Func<TimeSpan>? now = null, Func<string, string>? fileName = null)
	{
		_now = now ?? (static () => TimeSpan.FromMilliseconds(Environment.TickCount64));
		_fileName = fileName ?? (static family => family);
	}

	/// <summary>Whether a request may be made now. A preload's request is made regardless.</summary>
	public bool CanRequest => _failures < MaxFailures && _now() >= _pausedUntil;

	/// <summary>
	/// Whether a failure means the request didn't return the file: no response, a timeout, a body that stopped. An HTTP error
	/// status is an answer about that one file instead.
	/// </summary>
	public static bool DidNotReturnFile(Exception error)
		=> error is not HttpRequestException { StatusCode: not null };

	/// <summary>
	/// Records a request that didn't return the file, and pauses requests, unless it is the session's first or the first since
	/// the host answered. One
	/// that fails during a pause doesn't count: it was in flight with the one that failed first, or a preload made it.
	/// </summary>
	public void ReportFailure(string family, Exception error)
	{
		var file = _fileName(family);
		if (!CanRequest)
		{
			NoteNotFetched(family);
			typeof(FallbackReachability).LogDebug()?.Debug($"Couldn't download the fallback font {file} ({error.Message}) while downloads are paused or stopped.");
			return;
		}

		IsHostFailing = true;
		if (_hasAnswered)
		{
			// One dropped request: the host answered the one before, or none was made yet. A lookup makes it again at once; a second
			// failure pauses.
			_hasAnswered = false;
			typeof(FallbackReachability).LogDebug()?.Debug($"Couldn't download the fallback font {file} ({error.Message}). Not paused: a lookup asks again at once, a preload doesn't.");
			return;
		}

		_failures++;
		if (_failures == 1)
		{
			LoggedForTests++;
			LastLogForTests = $"Couldn't download the fallback font {file} ({error.Message}). Fallback font downloads are paused, and text that needs one (emoji, other scripts, symbols) is drawn without it; the download is tried again when text needs it, after {FirstPause.TotalSeconds:0} seconds, then less often. To draw it without the network, ship {file} as {NotoFontFallbackService.PackagedFontFolder}{file}.";
			typeof(FallbackReachability).LogWarn()?.Warn(LastLogForTests);
		}
		else
		{
			NoteNotFetched(family);
			typeof(FallbackReachability).LogDebug()?.Debug($"Couldn't download the fallback font {file} ({error.Message}), {_failures + 1} times in a row.");
			if (!_notFetchedLogged)
			{
				// Once per outage, the next failure names what wasn't fetched meanwhile: what an app would ship to draw it offline.
				_notFetchedLogged = true;
				LoggedForTests++;
				LastLogForTests = $"Not fetched while fallback font downloads were paused: {NotFetched()}. To draw the text that needs them without the network, ship these files under {NotoFontFallbackService.PackagedFontFolder}.";
				typeof(FallbackReachability).LogWarn()?.Warn(LastLogForTests);
			}

			if (_failures == MaxFailures)
			{
				LoggedForTests++;
				LastLogForTests = $"Couldn't download the fallback font {file} ({error.Message}), {_failures + 1} times in a row: fallback font downloads have stopped. Reload the page to try again. To draw that text without the host, ship these files under {NotoFontFallbackService.PackagedFontFolder}: {NotFetched()}.";
				typeof(FallbackReachability).LogWarn()?.Warn(LastLogForTests);
			}
		}

		var pause = TimeSpan.FromTicks(Math.Min(FirstPause.Ticks << (_failures - 1), LongestPause.Ticks));
		_pausedUntil = _now() + pause;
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

	private string NotFetched()
		=> string.Join(", ", _notFetched) + (_notFetchedFiles.Count > _notFetched.Count ? $" and {_notFetchedFiles.Count - _notFetched.Count} more" : "");

	/// <summary>Records a request that the host answered: a file, or an error for one file.</summary>
	public void ReportAnswered()
	{
		_hasAnswered = true;
		if (_failures > 0)
		{
			_failures = 0;
			_notFetched.Clear();
			_notFetchedFiles.Clear();
			_notFetchedLogged = false;
			_pausedUntil = default;
			typeof(FallbackReachability).LogInfo()?.Info("Fallback font downloads resumed: their host answered.");
		}

		if (IsHostFailing)
		{
			IsHostFailing = false;
			Recovered?.Invoke(this, EventArgs.Empty);
		}
	}
}
