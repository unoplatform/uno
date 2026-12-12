#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Windows.Foundation;
using Windows.Globalization;

namespace Windows.Media.SpeechRecognition;

public partial class SpeechRecognizer : IDisposable
{
	// WinRT reports a declined speech privacy policy with this HRESULT.
	internal const int SpeechPrivacyPolicyNotAcceptedHResult = unchecked((int)0x80045509);

	// How long the audio must stay quiet before SoundEnded is reported.
	private static readonly TimeSpan SoundEndedDelay = TimeSpan.FromMilliseconds(150);

	private readonly object _gate = new();
	private readonly Queue<Action> _pendingEvents = new();
	private readonly AudioLevelTracker _audioLevels = new();
	private readonly TimeProvider _timeProvider = TimeProvider.System;
	private ISpeechRecognizerExtension? _extension;
	private bool _isLanguageSupported;
	private bool _isFlushingEvents;
	private bool _isDisposed;
	private SynchronizationContext? _eventContext;
	private bool _isStopRequestedDuringStartup;
	private ConstraintPlan? _compiledConstraints;
	private ConstraintPlan _activeConstraints = ConstraintPlan.Create(Array.Empty<ISpeechRecognitionConstraint>());

	private SessionKind _session;
	private int _sessionId;
	private int _utteranceId;
	private bool _isUtteranceActive;
	private UtteranceEndReason _endReason;
	private bool _isSpeechDetected;
	private bool _isSoundActive;
	private DateTimeOffset _utteranceStartTime;
	private DateTimeOffset? _quietSince;
	private DeadlineTimer? _initialSilenceTimer;
	private DeadlineTimer? _endSilenceTimer;
	private DeadlineTimer? _babbleTimer;
	private TaskCompletionSource<SpeechRecognitionResult>? _recognitionCompletion;
	private TaskCompletionSource? _idleCompletion;

	internal SpeechRecognizer(Language language, ISpeechRecognizerExtension extension, TimeProvider timeProvider)
	{
		CurrentLanguage = language;
		_extension = extension;
		_timeProvider = timeProvider;
		InitializeSpeechRecognizer();
	}

	private void InitializeSpeechRecognizer()
	{
		if (_extension is null && ApiExtensibility.CreateInstance<ISpeechRecognizerExtension>(this, out var extension))
		{
			_extension = extension;
		}

		if (_extension is null)
		{
			return;
		}

		_extension.HypothesisGenerated += OnExtensionHypothesisGenerated;
		_extension.SpeechDetected += OnExtensionSpeechDetected;
		_extension.AudioCaptureEnded += OnExtensionAudioCaptureEnded;
		_extension.AudioLevelChanged += OnExtensionAudioLevelChanged;
		_extension.UtteranceCompleted += OnExtensionUtteranceCompleted;
		_isLanguageSupported = _extension.Initialize(CurrentLanguage);
	}

	public IAsyncOperation<SpeechRecognitionCompilationResult> CompileConstraintsAsync()
		=> AsyncOperation.FromTask(_ => Task.FromResult(new SpeechRecognitionCompilationResult { Status = CompileConstraints() }));

	public IAsyncOperation<SpeechRecognitionResult> RecognizeAsync()
		=> AsyncOperation.FromTask(RecognizeCoreAsync);

	public IAsyncAction StopRecognitionAsync()
		=> AsyncAction.FromTask(_ => StopRecognitionCoreAsync());

	public void Dispose()
	{
		ISpeechRecognizerExtension? extension;
		lock (_gate)
		{
			if (_isDisposed)
			{
				return;
			}

			_isDisposed = true;
			if (_isUtteranceActive)
			{
				EndUtteranceLocked();
			}

			if (_session == SessionKind.Single)
			{
				CompleteRecognitionLocked(null);
			}
			else if (_session == SessionKind.Continuous)
			{
				FinishContinuousRecognitionLocked(SpeechRecognitionResultStatus.UserCanceled);
			}

			_session = SessionKind.None;
			extension = _extension;
			_extension = null;
		}

		FlushEvents();

		if (extension is not null)
		{
			extension.HypothesisGenerated -= OnExtensionHypothesisGenerated;
			extension.SpeechDetected -= OnExtensionSpeechDetected;
			extension.AudioCaptureEnded -= OnExtensionAudioCaptureEnded;
			extension.AudioLevelChanged -= OnExtensionAudioLevelChanged;
			extension.UtteranceCompleted -= OnExtensionUtteranceCompleted;
			extension.Dispose();
		}
	}

	private SpeechRecognitionResultStatus CompileConstraints()
	{
		lock (_gate)
		{
			ThrowIfDisposedLocked();
			if (State is not (SpeechRecognizerState.Idle or SpeechRecognizerState.Paused))
			{
				throw new InvalidOperationException("Constraints can only be compiled while the speech recognizer is idle or paused.");
			}

			_compiledConstraints = ConstraintPlan.Create(Constraints);
			return GetCompilationStatus(_compiledConstraints);
		}
	}

	private SpeechRecognitionResultStatus GetCompilationStatus(ConstraintPlan constraints)
	{
		if (constraints.HasUnsupportedConstraints)
		{
			return SpeechRecognitionResultStatus.GrammarCompilationFailure;
		}

		return _extension is null || _isLanguageSupported
			? SpeechRecognitionResultStatus.Success
			: SpeechRecognitionResultStatus.TopicLanguageNotSupported;
	}

	private async Task<SpeechRecognitionResult> RecognizeCoreAsync(CancellationToken ct)
	{
		var extension = GetExtension();

		lock (_gate)
		{
			ThrowIfDisposedLocked();
			if (State != SpeechRecognizerState.Idle || _session != SessionKind.None)
			{
				throw new InvalidOperationException("RecognizeAsync can only be called while the speech recognizer is idle.");
			}

			_session = SessionKind.Single;
			_isStopRequestedDuringStartup = false;
			_eventContext = SynchronizationContext.Current;
		}

		SpeechRecognitionResultStatus status;
		try
		{
			status = await PrepareRecognitionAsync(extension);
		}
		catch
		{
			lock (_gate)
			{
				_session = SessionKind.None;
			}

			throw;
		}

		var completion = new TaskCompletionSource<SpeechRecognitionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
		lock (_gate)
		{
			ThrowIfDisposedLocked();
			if (ct.IsCancellationRequested)
			{
				_session = SessionKind.None;
				ct.ThrowIfCancellationRequested();
			}

			if (_isStopRequestedDuringStartup)
			{
				status = SpeechRecognitionResultStatus.UserCanceled;
			}

			if (status != SpeechRecognitionResultStatus.Success)
			{
				_session = SessionKind.None;
				return CreateEmptyResult(status);
			}

			_recognitionCompletion = completion;
			StartSessionLocked();
			BeginUtteranceLocked();
		}

		FlushEvents();

		using var registration = ct.Register(CancelRecognition);
		return await completion.Task;
	}

	private async Task<SpeechRecognitionResultStatus> PrepareRecognitionAsync(ISpeechRecognizerExtension extension)
	{
		ConstraintPlan constraints;
		lock (_gate)
		{
			// WinUI requires CompileConstraintsAsync first; compile implicitly when it wasn't called.
			// Constraints can be enabled or disabled after compiling, so pick the enabled ones now.
			constraints = _compiledConstraints?.Reevaluate() ?? ConstraintPlan.Create(Constraints);
			_activeConstraints = constraints;
		}

		var compilationStatus = GetCompilationStatus(constraints);
		if (compilationStatus != SpeechRecognitionResultStatus.Success)
		{
			return compilationStatus;
		}

		switch (await extension.RequestAuthorizationAsync())
		{
			case SpeechRecognizerAuthorization.Denied:
				throw new COMException(
					"The speech privacy policy was not accepted: speech recognition or microphone access was denied.",
					SpeechPrivacyPolicyNotAcceptedHResult);

			case SpeechRecognizerAuthorization.MissingUsageDescription:
				throw new COMException(
					"Speech recognition cannot request permission because the app does not declare why it needs it. " +
					"On macOS, add NSSpeechRecognitionUsageDescription and NSMicrophoneUsageDescription to the app bundle's Info.plist.",
					SpeechPrivacyPolicyNotAcceptedHResult);
		}

		return SpeechRecognitionResultStatus.Success;
	}

	private Task StopRecognitionCoreAsync()
	{
		Task idle;
		lock (_gate)
		{
			if (_session != SessionKind.Single)
			{
				return Task.CompletedTask;
			}

			if (!_isUtteranceActive)
			{
				// Still waiting for permission: the recognition won't start.
				_isStopRequestedDuringStartup = true;
				return Task.CompletedTask;
			}

			_idleCompletion ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			idle = _idleCompletion.Task;

			if (_endReason == UtteranceEndReason.None)
			{
				_endReason = UtteranceEndReason.Stopped;
				if (_isSpeechDetected)
				{
					FinishUtteranceLocked();
				}
				else
				{
					_extension!.CancelUtterance();
				}
			}
		}

		FlushEvents();
		return idle;
	}

	private void CancelRecognition()
	{
		lock (_gate)
		{
			if (_session != SessionKind.Single || !_isUtteranceActive)
			{
				return;
			}

			_endReason = UtteranceEndReason.Aborted;
			_extension!.CancelUtterance();
		}
	}

	private void BeginUtteranceLocked()
	{
		_utteranceId++;
		_isUtteranceActive = true;
		_endReason = UtteranceEndReason.None;
		_isSpeechDetected = false;
		_isSoundActive = false;
		_quietSince = null;
		_utteranceStartTime = _timeProvider.GetUtcNow();
		ResetAudioQualityLocked();

		SetStateLocked(SpeechRecognizerState.Capturing);
		_extension!.BeginUtterance(_activeConstraints.Options);
		if (_session == SessionKind.Single)
		{
			_initialSilenceTimer = StartTimerLocked(Timeouts.InitialSilenceTimeout, OnInitialSilenceTimeoutLocked);
		}
	}

	private void StartSessionLocked()
	{
		_sessionId++;
		_audioLevels.Reset();
	}

	// Asks the engine for the final result of the audio captured so far.
	private void FinishUtteranceLocked()
	{
		if (_isSpeechDetected)
		{
			CheckSpeechLevelLocked();
		}

		if (_isSoundActive)
		{
			_isSoundActive = false;
			SetStateLocked(SpeechRecognizerState.SoundEnded);
		}

		// A continuous session keeps capturing between phrases, so it is only Processing when it stops.
		if (_session == SessionKind.Single || _pendingContinuousStop is not null)
		{
			SetStateLocked(SpeechRecognizerState.Processing);
		}

		_extension!.EndUtterance();
	}

	private void EndUtteranceLocked()
	{
		_isUtteranceActive = false;
		StopTimer(ref _initialSilenceTimer);
		StopTimer(ref _endSilenceTimer);
		StopTimer(ref _babbleTimer);
	}

	private void CompleteRecognitionLocked(SpeechRecognitionResult? result)
	{
		_session = SessionKind.None;
		_extension?.StopAudio();
		SetStateLocked(SpeechRecognizerState.Idle);

		var completion = _recognitionCompletion;
		var idle = _idleCompletion;
		_recognitionCompletion = null;
		_idleCompletion = null;

		EnqueueEventLocked(() =>
		{
			if (result is null)
			{
				completion?.TrySetCanceled();
			}
			else
			{
				completion?.TrySetResult(result);
			}

			idle?.TrySetResult();
		});
	}

	private void OnInitialSilenceTimeoutLocked()
	{
		_endReason = UtteranceEndReason.InitialSilenceTimeout;
		_extension!.CancelUtterance();
	}

	private void OnBabbleTimeoutLocked()
	{
		_endReason = UtteranceEndReason.BabbleTimeout;
		_extension!.CancelUtterance();
	}

	private void OnEndSilenceTimeoutLocked()
	{
		_endReason = UtteranceEndReason.EndSilenceTimeout;
		FinishUtteranceLocked();
	}

	private void OnSpeechDetectedLocked()
	{
		if (_isSpeechDetected)
		{
			return;
		}

		_isSpeechDetected = true;
		if (!_isSoundActive)
		{
			_isSoundActive = true;
			SetStateLocked(SpeechRecognizerState.SoundStarted);
		}

		SetStateLocked(SpeechRecognizerState.SpeechDetected);
		RestartAutoStopTimerLocked();
		StopTimer(ref _initialSilenceTimer);
		StopTimer(ref _babbleTimer);
		RestartEndSilenceTimerLocked();
	}

	private void RestartEndSilenceTimerLocked()
	{
		var timeout = Timeouts.EndSilenceTimeout;
		if (timeout <= TimeSpan.Zero)
		{
			return;
		}

		if (_endSilenceTimer is null)
		{
			_endSilenceTimer = StartTimerLocked(timeout, OnEndSilenceTimeoutLocked);
		}
		else
		{
			_endSilenceTimer.Restart(_timeProvider, timeout);
		}
	}

	private void OnExtensionHypothesisGenerated(object? sender, string text)
	{
		lock (_gate)
		{
			if (!_isUtteranceActive)
			{
				return;
			}

			if (!string.IsNullOrEmpty(text) && _endReason == UtteranceEndReason.None)
			{
				OnSpeechDetectedLocked();
				RestartEndSilenceTimerLocked();
				RestartAutoStopTimerLocked();
			}

			EnqueueEventLocked(() => OnHypothesisGenerated(text));
		}

		FlushEvents();
	}

	private void OnExtensionSpeechDetected(object? sender, EventArgs e)
	{
		lock (_gate)
		{
			if (_isUtteranceActive && _endReason == UtteranceEndReason.None)
			{
				OnSpeechDetectedLocked();
			}
		}

		FlushEvents();
	}

	private void OnExtensionAudioCaptureEnded(object? sender, EventArgs e)
	{
		lock (_gate)
		{
			if (_isUtteranceActive && _session == SessionKind.Single && _endReason == UtteranceEndReason.None)
			{
				_endReason = UtteranceEndReason.EngineEnded;
				if (_isSoundActive)
				{
					_isSoundActive = false;
					SetStateLocked(SpeechRecognizerState.SoundEnded);
				}

				SetStateLocked(SpeechRecognizerState.Processing);
			}
		}

		FlushEvents();
	}

	private void OnExtensionAudioLevelChanged(object? sender, SpeechAudioLevel level)
	{
		lock (_gate)
		{
			if (!_isUtteranceActive || _endReason != UtteranceEndReason.None)
			{
				return;
			}

			TrackAudioQualityLocked(level);
			if (_audioLevels.IsSound(level.RmsDecibels))
			{
				_quietSince = null;
				if (!_isSoundActive)
				{
					_isSoundActive = true;
					SetStateLocked(SpeechRecognizerState.SoundStarted);
					if (_session == SessionKind.Single && !_isSpeechDetected && _babbleTimer is null)
					{
						_babbleTimer = StartTimerLocked(Timeouts.BabbleTimeout, OnBabbleTimeoutLocked);
					}
				}

				if (_isSpeechDetected)
				{
					RestartEndSilenceTimerLocked();
				}
			}
			else if (_isSoundActive)
			{
				var now = _timeProvider.GetUtcNow();
				_quietSince ??= now;
				if (now - _quietSince.Value >= SoundEndedDelay)
				{
					_isSoundActive = false;
					SetStateLocked(SpeechRecognizerState.SoundEnded);
				}
			}
		}

		FlushEvents();
	}

	private void OnExtensionUtteranceCompleted(object? sender, SpeechUtteranceOutcome outcome)
	{
		lock (_gate)
		{
			if (!_isUtteranceActive)
			{
				return;
			}

			var reason = _endReason;
			EndUtteranceLocked();

			if (_session == SessionKind.Single)
			{
				CompleteRecognitionLocked(reason == UtteranceEndReason.Aborted ? null : CreateResult(outcome, reason));
			}
			else if (_session == SessionKind.Continuous)
			{
				OnContinuousUtteranceCompletedLocked(outcome, reason);
			}
		}

		FlushEvents();
	}

	private SpeechRecognitionResult CreateResult(SpeechUtteranceOutcome outcome, UtteranceEndReason reason)
	{
		if (reason is UtteranceEndReason.InitialSilenceTimeout or UtteranceEndReason.BabbleTimeout)
		{
			return CreateEmptyResult(SpeechRecognitionResultStatus.TimeoutExceeded);
		}

		if (outcome.Kind == SpeechUtteranceOutcomeKind.Success
			&& outcome.Transcriptions.Count > 0
			&& !string.IsNullOrEmpty(outcome.Transcriptions[0].Text))
		{
			return CreateRecognizedResult(outcome);
		}

		if (reason == UtteranceEndReason.Stopped)
		{
			return CreateEmptyResult(SpeechRecognitionResultStatus.UserCanceled);
		}

		return outcome.Kind switch
		{
			SpeechUtteranceOutcomeKind.Error => CreateEmptyResult(outcome.ErrorStatus),
			SpeechUtteranceOutcomeKind.Canceled => CreateEmptyResult(SpeechRecognitionResultStatus.UserCanceled),
			_ => CreateEmptyResult(SpeechRecognitionResultStatus.Success),
		};
	}

	private SpeechRecognitionResult CreateRecognizedResult(SpeechUtteranceOutcome outcome)
	{
		var audioStartTime = outcome.AudioStartTime ?? _utteranceStartTime;
		var constraints = _activeConstraints;
		var alternates = outcome.Transcriptions
			.Select(transcription => new SpeechRecognitionResult
			{
				Text = transcription.Text,
				RawConfidence = transcription.Confidence,
				Confidence = SpeechRecognitionResult.GetConfidence(transcription.Confidence),
				PhraseStartTime = audioStartTime + transcription.Start,
				PhraseDuration = transcription.Duration,
				Status = SpeechRecognitionResultStatus.Success,
				Constraint = constraints.Topic,
			})
			.ToList();

		if (constraints.Lists.Count > 0)
		{
			var matches = new List<SpeechRecognitionResult>();
			foreach (var alternate in alternates)
			{
				if (constraints.Match(alternate.Text) is { } match)
				{
					alternate.Text = match.Command;
					alternate.Constraint = match.Constraint;
					matches.Add(alternate);
				}
			}

			if (matches.Count > 0)
			{
				alternates = matches;
			}
			else if (constraints.Topic is null)
			{
				return CreateEmptyResult(SpeechRecognitionResultStatus.Success);
			}
		}

		foreach (var alternate in alternates)
		{
			alternate.Alternates = alternates;
		}

		return alternates[0];
	}

	private SpeechRecognitionResult CreateEmptyResult(SpeechRecognitionResultStatus status)
	{
		var result = new SpeechRecognitionResult
		{
			Text = string.Empty,
			Status = status,
			Confidence = SpeechRecognitionConfidence.Rejected,
			PhraseStartTime = _utteranceStartTime,
		};
		result.Alternates = new[] { result };
		return result;
	}

	private DeadlineTimer? StartTimerLocked(TimeSpan dueTime, Action onElapsedLocked)
	{
		if (dueTime <= TimeSpan.Zero)
		{
			return null;
		}

		var utteranceId = _utteranceId;
		return DeadlineTimer.Start(
			_timeProvider,
			dueTime,
			timer => RunOnEventContext(() =>
			{
				lock (_gate)
				{
					if (!timer.IsDue(_timeProvider) || _utteranceId != utteranceId || !_isUtteranceActive || _endReason != UtteranceEndReason.None)
					{
						return;
					}

					onElapsedLocked();
				}

				FlushEvents();
			}));
	}

	// Timers fire on the thread pool; raise their events where the engine raises its own, usually the UI thread.
	private void RunOnEventContext(Action action)
	{
		var context = _eventContext;
		if (context is null || SynchronizationContext.Current == context)
		{
			action();
		}
		else
		{
			context.Post(static state => ((Action)state!)(), action);
		}
	}

	private static void StopTimer(ref DeadlineTimer? timer)
	{
		timer?.Dispose();
		timer = null;
	}

	private void SetStateLocked(SpeechRecognizerState state)
	{
		if (State == state)
		{
			return;
		}

		State = state;
		EnqueueEventLocked(() => OnStateChanged(state));
	}

	private void EnqueueEventLocked(Action raise) => _pendingEvents.Enqueue(raise);

	// Raises the queued events outside of the lock, in order, from a single thread at a time.
	private void FlushEvents()
	{
		lock (_gate)
		{
			if (_isFlushingEvents)
			{
				return;
			}

			_isFlushingEvents = true;
		}

		while (true)
		{
			Action? raise;
			lock (_gate)
			{
				if (!_pendingEvents.TryDequeue(out raise))
				{
					_isFlushingEvents = false;
					return;
				}
			}

			try
			{
				raise();
			}
			catch (Exception ex)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().Error("A SpeechRecognizer event handler failed.", ex);
				}
			}
		}
	}

	private void ThrowIfDisposedLocked()
	{
		if (_isDisposed)
		{
			throw new ObjectDisposedException(nameof(SpeechRecognizer));
		}
	}

	// Dispose clears the extension: report a closed recognizer as such, like WinUI, rather than as unsupported.
	private ISpeechRecognizerExtension GetExtension()
	{
		lock (_gate)
		{
			ThrowIfDisposedLocked();
			return _extension ?? throw new NotSupportedException("SpeechRecognizer is not available on this platform.");
		}
	}

	private enum SessionKind
	{
		None,
		Single,
		Continuous,
	}

	private enum UtteranceEndReason
	{
		None,
		EndSilenceTimeout,
		InitialSilenceTimeout,
		BabbleTimeout,
		EngineEnded,
		Stopped,
		Aborted,
	}

	/// <summary>
	/// A one-shot timer that knows its current deadline, so an expiration queued before the timer was
	/// rescheduled or disposed can be told apart from a current one. All members are used under the recognizer lock.
	/// </summary>
	private sealed class DeadlineTimer
	{
		// Timers have a coarse resolution and can fire marginally before their deadline.
		private static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(20);

		private ITimer? _timer;
		private long _deadline;
		private bool _isDisposed;

		public static DeadlineTimer Start(TimeProvider timeProvider, TimeSpan dueTime, Action<DeadlineTimer> onElapsed)
		{
			var timer = new DeadlineTimer { _deadline = GetDeadline(timeProvider, dueTime) };
			timer._timer = timeProvider.CreateTimer(_ => onElapsed(timer), null, dueTime, Timeout.InfiniteTimeSpan);
			return timer;
		}

		public void Restart(TimeProvider timeProvider, TimeSpan dueTime)
		{
			_deadline = GetDeadline(timeProvider, dueTime);
			_timer?.Change(dueTime, Timeout.InfiniteTimeSpan);
		}

		// False once the timer was disposed, or moved to a later deadline than the expiration being handled.
		public bool IsDue(TimeProvider timeProvider)
			=> !_isDisposed && timeProvider.GetElapsedTime(timeProvider.GetTimestamp(), _deadline) <= Tolerance;

		public void Dispose()
		{
			_isDisposed = true;
			_timer?.Dispose();
		}

		private static long GetDeadline(TimeProvider timeProvider, TimeSpan dueTime)
			=> timeProvider.GetTimestamp() + (long)(dueTime.TotalSeconds * timeProvider.TimestampFrequency);
	}

	/// <summary>
	/// Tells sound from background noise by comparing the level to the quietest level of the last few seconds.
	/// </summary>
	private sealed class AudioLevelTracker
	{
		private const int WindowLength = 60; // About 3 seconds of 50 ms samples.
		private const int WarmUpLength = 10;
		private const float InitialNoiseFloorDecibels = -55f;
		private const float SoundMarginDecibels = 12f;
		private const float MinimumSoundDecibels = -60f;

		private readonly float[] _window = new float[WindowLength];
		private int _count;
		private int _next;

		public bool IsWarmedUp => _count >= WarmUpLength;

		public float NoiseFloorDecibels => GetNoiseFloor();

		public void Reset()
		{
			_count = 0;
			_next = 0;
		}

		public bool IsSound(float rmsDecibels)
		{
			var isSound = rmsDecibels > Math.Max(GetNoiseFloor() + SoundMarginDecibels, MinimumSoundDecibels);

			_window[_next] = rmsDecibels;
			_next = (_next + 1) % WindowLength;
			_count = Math.Min(_count + 1, WindowLength);

			return isSound;
		}

		private float GetNoiseFloor()
		{
			var floor = _count < WarmUpLength ? InitialNoiseFloorDecibels : float.MaxValue;
			for (var i = 0; i < _count; i++)
			{
				floor = Math.Min(floor, _window[i]);
			}

			return floor;
		}
	}
}
