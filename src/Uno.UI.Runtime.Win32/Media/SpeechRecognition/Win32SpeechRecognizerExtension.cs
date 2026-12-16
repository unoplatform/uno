#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Uno.Foundation.Logging;
using Windows.Globalization;
using Windows.Media.SpeechRecognition;
using static Uno.UI.Runtime.Win32.WinRTInterop;

namespace Uno.UI.Runtime.Win32;

// Backs SpeechRecognizer with the OS Windows.Media.SpeechRecognition engine, the one WinUI apps use.
// Each utterance is one native RecognizeAsync. The WinRT recognizer is agile, so its interface pointers
// are used from whichever thread calls in.
internal sealed class Win32SpeechRecognizerExtension : ISpeechRecognizerExtension
{
	private const string SpeechRecognizerClassId = "Windows.Media.SpeechRecognition.SpeechRecognizer";
	private const string LanguageClassId = "Windows.Globalization.Language";
	private const int MaxAlternates = 5;
	private const int E_ACCESSDENIED = unchecked((int)0x80070005);

	private static readonly Guid IID_ILanguageFactory = new("9b0252ac-0c27-44f8-b792-9793fb66c63e");
	private static readonly Guid IID_ISpeechRecognizerFactory = new("60c488dd-7fb8-4033-ac70-d046f64818e1");
	private static readonly Guid IID_ISpeechRecognizerStatics = new("87a35eac-a7dc-4b0b-bcc9-24f47c0b7ebf");
	private static readonly Guid IID_ISpeechRecognizer2 = new("63c9baf1-91e3-4ea4-86a1-7c3867d084a6");
	private static readonly Guid IID_ISpeechRecognitionResult2 = new("af7ed1ba-451b-4166-a0c1-1ffe84032d03");

	// Parameterized IIDs, derived from these WinRT signatures:
	// pinterface({fcdcf02c-e5d8-4478-915a-4d90b74b83a5};rc(Windows.Media.SpeechRecognition.SpeechRecognitionResult;{4e303157-034e-4652-857e-d0454cc4beec}))
	private static readonly Guid IID_RecognitionCompletedHandler = new("c2195c7d-dcc2-5c6d-9162-c8df66528762");
	// pinterface({fcdcf02c-e5d8-4478-915a-4d90b74b83a5};rc(Windows.Media.SpeechRecognition.SpeechRecognitionCompilationResult;{407e6c5d-6ac7-4da4-9cc1-2fce32cf7489}))
	private static readonly Guid IID_CompilationCompletedHandler = new("78c859bd-14d4-5c40-abff-490616d5e92d");
	// pinterface({9de1c534-6ae1-11e0-84e1-18a905bcc53f};rc(Windows.Media.SpeechRecognition.SpeechRecognizer;{0bc3c9cb-c26a-40f2-aeb5-8096b2e48073});rc(Windows.Media.SpeechRecognition.SpeechRecognizerStateChangedEventArgs;{563d4f09-ba03-4bad-ad81-ddc6c4dab0c3}))
	private static readonly Guid IID_StateChangedHandler = new("d1185e92-5c30-5561-b3e2-e82ddbd872c3");
	// pinterface({9de1c534-6ae1-11e0-84e1-18a905bcc53f};rc(Windows.Media.SpeechRecognition.SpeechRecognizer;{0bc3c9cb-c26a-40f2-aeb5-8096b2e48073});rc(Windows.Media.SpeechRecognition.SpeechRecognitionHypothesisGeneratedEventArgs;{55161a7a-8023-5866-411d-1213bb271476}))
	private static readonly Guid IID_HypothesisGeneratedHandler = new("4cb45aba-7573-545a-b29a-e9be35bd4682");

	// Vtable slots; 0-5 are IUnknown and IInspectable.
	private const int Slot_ILanguageFactory_CreateLanguage = 6;
	private const int Slot_ILanguage_get_LanguageTag = 6;
	private const int Slot_ISpeechRecognizerFactory_Create = 6;
	private const int Slot_ISpeechRecognizerStatics_get_SystemSpeechLanguage = 6;
	private const int Slot_ISpeechRecognizerStatics_get_SupportedTopicLanguages = 7;
	private const int Slot_ISpeechRecognizer_get_Timeouts = 8;
	private const int Slot_ISpeechRecognizer_CompileConstraintsAsync = 10;
	private const int Slot_ISpeechRecognizer_RecognizeAsync = 11;
	private const int Slot_ISpeechRecognizer_add_StateChanged = 15;
	private const int Slot_ISpeechRecognizer_remove_StateChanged = 16;
	private const int Slot_ISpeechRecognizer2_add_HypothesisGenerated = 9;
	private const int Slot_ISpeechRecognizer2_remove_HypothesisGenerated = 10;
	private const int Slot_ISpeechRecognizerTimeouts_put_InitialSilenceTimeout = 7;
	private const int Slot_ISpeechRecognizerTimeouts_put_EndSilenceTimeout = 9;
	private const int Slot_ISpeechRecognizerTimeouts_put_BabbleTimeout = 11;
	private const int Slot_ISpeechRecognitionCompilationResult_get_Status = 6;
	private const int Slot_ISpeechRecognitionResult_get_Status = 6;
	private const int Slot_ISpeechRecognitionResult_get_Text = 7;
	private const int Slot_ISpeechRecognitionResult_GetAlternates = 10;
	private const int Slot_ISpeechRecognitionResult_get_RawConfidence = 13;
	private const int Slot_ISpeechRecognitionResult2_get_PhraseStartTime = 6;
	private const int Slot_ISpeechRecognitionResult2_get_PhraseDuration = 7;
	private const int Slot_IVectorView_GetAt = 6;
	private const int Slot_IVectorView_get_Size = 7;
	private const int Slot_ISpeechRecognizerStateChangedEventArgs_get_State = 6;
	private const int Slot_ISpeechRecognitionHypothesisGeneratedEventArgs_get_Hypothesis = 6;
	private const int Slot_ISpeechRecognitionHypothesis_get_Text = 6;

	private readonly object _gate = new();
	private readonly SpeechRecognizer? _owner;
	private nint _recognizer; // ISpeechRecognizer
	private nint _recognizer2; // ISpeechRecognizer2
	private long _stateChangedToken;
	private long _hypothesisGeneratedToken;
	private bool _constraintsCompiled;
	private SynchronizationContext? _eventContext;
	private Task _utterance = Task.CompletedTask;
	private int _utteranceId;
	private int _canceledUtteranceId;
	private int _runningUtteranceId; // The utterance the engine is recognizing, or 0
	private nint _operation; // IAsyncOperation<SpeechRecognitionResult> of the current utterance
	private bool _disposed;

	public Win32SpeechRecognizerExtension(SpeechRecognizer? owner) => _owner = owner;

	public event EventHandler<string>? HypothesisGenerated;

	public event EventHandler? SpeechDetected;

	public event EventHandler? AudioCaptureEnded;

	// The engine doesn't report the audio level.
	public event EventHandler<SpeechAudioLevel>? AudioLevelChanged
	{
		add { }
		remove { }
	}

	public event EventHandler<SpeechUtteranceOutcome>? UtteranceCompleted;

	public bool Initialize(Language language)
	{
		ReleaseRecognizer();
		_constraintsCompiled = false;

		var languageTag = language?.LanguageTag ?? CultureInfo.CurrentCulture.Name;
		try
		{
			_recognizer = CreateRecognizer(languageTag);
			_recognizer2 = QueryInterface(_recognizer, IID_ISpeechRecognizer2);
			_stateChangedToken = Subscribe(_recognizer, Slot_ISpeechRecognizer_add_StateChanged, WinRTDelegate.CreateEventHandler(IID_StateChangedHandler, OnNativeStateChanged));
			_hypothesisGeneratedToken = Subscribe(_recognizer2, Slot_ISpeechRecognizer2_add_HypothesisGenerated, WinRTDelegate.CreateEventHandler(IID_HypothesisGeneratedHandler, OnNativeHypothesisGenerated));
			return true;
		}
		catch (Exception e) when (!IsFatal(e))
		{
			ReleaseRecognizer();

			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"Speech recognition is not available for '{languageTag}' (0x{e.HResult:X8}): {e.Message}");
			}

			return false;
		}
	}

	// Desktop apps get no consent prompt: the engine checks the privacy settings when it recognizes.
	public Task<SpeechRecognizerAuthorization> RequestAuthorizationAsync() => Task.FromResult(SpeechRecognizerAuthorization.Authorized);

	// The engine dictates; SpeechRecognizer matches list constraints against the result.
	public void BeginUtterance(SpeechUtteranceOptions options)
	{
		lock (_gate)
		{
			var context = SynchronizationContext.Current;
			_eventContext = context;
			_utterance = RecognizeUtteranceAsync(++_utteranceId, _utterance, context);
		}
	}

	// The engine ends the phrase after its own EndSilenceTimeout. It can't return the phrase heard so far:
	// stopping it natively cancels the recognition and loses the phrase.
	public void EndUtterance()
	{
	}

	public void CancelUtterance()
	{
		nint operation;
		lock (_gate)
		{
			_canceledUtteranceId = _utteranceId;
			operation = _operation;
			if (operation != 0)
			{
				AddRef(operation);
			}
		}

		if (operation == 0)
		{
			// Not started yet: RecognizeAsync sees the cancellation before starting the engine.
			return;
		}

		try
		{
			Cancel(operation);
		}
		catch (Exception e) when (!IsFatal(e))
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Canceling the speech recognition had no effect: {e.Message}");
			}
		}
		finally
		{
			Release(operation);
		}
	}

	// The engine releases the microphone when its recognition ends.
	public void StopAudio()
	{
	}

	public IReadOnlyList<string> GetSupportedLanguageTags()
	{
		try
		{
			return UseStatics(statics =>
			{
				var languages = GetPointer(statics, Slot_ISpeechRecognizerStatics_get_SupportedTopicLanguages);
				try
				{
					var count = (uint)GetInt32(languages, Slot_IVectorView_get_Size);
					var tags = new string[count];
					for (uint i = 0; i < count; i++)
					{
						var language = GetPointer(languages, Slot_IVectorView_GetAt, i);
						try
						{
							tags[i] = GetString(language, Slot_ILanguage_get_LanguageTag);
						}
						finally
						{
							Release(language);
						}
					}

					return tags;
				}
				finally
				{
					Release(languages);
				}
			});
		}
		catch (Exception e) when (!IsFatal(e))
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Reading the supported speech languages failed (0x{e.HResult:X8}): {e.Message}");
			}

			return Array.Empty<string>();
		}
	}

	public string? GetSystemLanguageTag()
	{
		try
		{
			return UseStatics<string?>(statics =>
			{
				var language = GetPointer(statics, Slot_ISpeechRecognizerStatics_get_SystemSpeechLanguage);
				try
				{
					return language == 0 ? null : GetString(language, Slot_ILanguage_get_LanguageTag);
				}
				finally
				{
					Release(language);
				}
			});
		}
		catch (Exception e) when (!IsFatal(e))
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Reading the system speech language failed (0x{e.HResult:X8}): {e.Message}");
			}

			return null;
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;
		}

		ReleaseRecognizer();
	}

	private async Task RecognizeUtteranceAsync(int utteranceId, Task previousUtterance, SynchronizationContext? context)
	{
		// BeginUtterance is called under the SpeechRecognizer lock, so never complete synchronously.
		// The engine also runs one recognition at a time, and a canceled one may still be completing.
		await previousUtterance.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);

		SpeechUtteranceOutcome outcome;
		try
		{
			outcome = await RecognizeAsync(utteranceId);
		}
		catch (OperationCanceledException)
		{
			outcome = CreateOutcome(SpeechUtteranceOutcomeKind.Canceled);
		}
		catch (Exception e) when (!IsFatal(e))
		{
			outcome = CreateErrorOutcome(e);
		}

		lock (_gate)
		{
			// SpeechRecognizer already ended a superseded utterance: its outcome would complete the next one.
			if (_disposed || utteranceId != _utteranceId)
			{
				return;
			}
		}

		Raise(context, () => UtteranceCompleted?.Invoke(this, outcome));
	}

	private async Task<SpeechUtteranceOutcome> RecognizeAsync(int utteranceId)
	{
		// Own a reference for the whole operation so a concurrent Dispose cannot free the recognizer under us.
		var recognizer = AcquireReference(ref _recognizer);
		if (recognizer == 0)
		{
			return CreateOutcome(SpeechUtteranceOutcomeKind.Canceled);
		}

		try
		{
			ApplyTimeouts(recognizer);

			if (!_constraintsCompiled)
			{
				var status = await CompileConstraintsAsync(recognizer);
				if (status != SpeechRecognitionResultStatus.Success)
				{
					return CreateErrorOutcome(status, $"The speech recognition constraints could not be compiled ({status}).");
				}

				_constraintsCompiled = true;
			}

			nint operation;
			lock (_gate)
			{
				if (_disposed || utteranceId != _utteranceId || utteranceId == _canceledUtteranceId)
				{
					return CreateOutcome(SpeechUtteranceOutcomeKind.Canceled);
				}

				_runningUtteranceId = utteranceId;
				operation = GetPointer(recognizer, Slot_ISpeechRecognizer_RecognizeAsync);
				_operation = operation;
			}

			nint result;
			try
			{
				result = await AwaitAsync(operation, IID_RecognitionCompletedHandler, hasResults: true);
			}
			finally
			{
				lock (_gate)
				{
					_operation = 0;
					_runningUtteranceId = 0;
				}

				Release(operation);
			}

			try
			{
				return ReadOutcome(result);
			}
			finally
			{
				Release(result);
			}
		}
		finally
		{
			Release(recognizer);
		}
	}

	private static nint CreateRecognizer(string languageTag)
	{
		nint languageFactory = 0, language = 0, recognizerFactory = 0;
		try
		{
			languageFactory = GetActivationFactory(LanguageClassId, IID_ILanguageFactory);

			var tag = CreateHString(languageTag);
			try
			{
				language = GetPointer(languageFactory, Slot_ILanguageFactory_CreateLanguage, tag);
			}
			finally
			{
				DeleteHString(tag);
			}

			recognizerFactory = GetActivationFactory(SpeechRecognizerClassId, IID_ISpeechRecognizerFactory);
			return GetPointer(recognizerFactory, Slot_ISpeechRecognizerFactory_Create, language);
		}
		finally
		{
			Release(recognizerFactory);
			Release(language);
			Release(languageFactory);
		}
	}

	private static T UseStatics<T>(Func<nint, T> use)
	{
		var statics = GetActivationFactory(SpeechRecognizerClassId, IID_ISpeechRecognizerStatics);
		try
		{
			return use(statics);
		}
		finally
		{
			Release(statics);
		}
	}

	private static long Subscribe(nint source, int addSlot, nint handler)
	{
		try
		{
			return AddEventHandler(source, addSlot, handler);
		}
		finally
		{
			// The event source holds its own reference until the handler is removed.
			Release(handler);
		}
	}

	// SpeechRecognizer enforces the timeouts too, but only the engine knows when the speech pauses.
	private void ApplyTimeouts(nint recognizer)
	{
		if (_owner?.Timeouts is not { } timeouts)
		{
			return;
		}

		var nativeTimeouts = GetPointer(recognizer, Slot_ISpeechRecognizer_get_Timeouts);
		try
		{
			// A zero timeout is disabled by SpeechRecognizer; the engine keeps its own value then.
			SetIfPositive(Slot_ISpeechRecognizerTimeouts_put_InitialSilenceTimeout, timeouts.InitialSilenceTimeout);
			SetIfPositive(Slot_ISpeechRecognizerTimeouts_put_EndSilenceTimeout, timeouts.EndSilenceTimeout);
			SetIfPositive(Slot_ISpeechRecognizerTimeouts_put_BabbleTimeout, timeouts.BabbleTimeout);
		}
		finally
		{
			Release(nativeTimeouts);
		}

		void SetIfPositive(int slot, TimeSpan value)
		{
			if (value > TimeSpan.Zero)
			{
				try
				{
					SetInt64(nativeTimeouts, slot, value.Ticks);
				}
				catch (Exception e) when (!IsFatal(e))
				{
					// SpeechRecognizer still enforces it, so a value the engine rejects doesn't have to fail the recognition.
					if (this.Log().IsEnabled(LogLevel.Warning))
					{
						this.Log().Warn($"The speech engine rejected a timeout of {value} (0x{e.HResult:X8}): {e.Message}");
					}
				}
			}
		}
	}

	private static async Task<SpeechRecognitionResultStatus> CompileConstraintsAsync(nint recognizer)
	{
		var operation = GetPointer(recognizer, Slot_ISpeechRecognizer_CompileConstraintsAsync);
		nint result;
		try
		{
			result = await AwaitAsync(operation, IID_CompilationCompletedHandler, hasResults: true);
		}
		finally
		{
			Release(operation);
		}

		try
		{
			return (SpeechRecognitionResultStatus)GetInt32(result, Slot_ISpeechRecognitionCompilationResult_get_Status);
		}
		finally
		{
			Release(result);
		}
	}

	private static SpeechUtteranceOutcome ReadOutcome(nint result)
	{
		if (result == 0)
		{
			return CreateErrorOutcome(SpeechRecognitionResultStatus.Unknown, "The speech recognition returned no result.");
		}

		var status = (SpeechRecognitionResultStatus)GetInt32(result, Slot_ISpeechRecognitionResult_get_Status);
		if (status == SpeechRecognitionResultStatus.Success)
		{
			var transcriptions = ReadTranscriptions(result, out var audioStartTime);
			return new SpeechUtteranceOutcome(SpeechUtteranceOutcomeKind.Success, transcriptions, audioStartTime);
		}

		return status == SpeechRecognitionResultStatus.UserCanceled
			? CreateOutcome(SpeechUtteranceOutcomeKind.Canceled)
			: CreateErrorOutcome(status, $"Speech recognition failed ({status}).");
	}

	private static IReadOnlyList<SpeechTranscription> ReadTranscriptions(nint result, out DateTimeOffset? audioStartTime)
	{
		var (text, rawConfidence, startTime, duration) = ReadPhrase(result);
		audioStartTime = startTime;

		var transcriptions = new List<SpeechTranscription> { new SpeechTranscription(text, rawConfidence, TimeSpan.Zero, duration) };

		var alternates = GetPointer(result, Slot_ISpeechRecognitionResult_GetAlternates, (uint)MaxAlternates);
		if (alternates == 0)
		{
			return transcriptions;
		}

		try
		{
			var count = (uint)GetInt32(alternates, Slot_IVectorView_get_Size);
			for (uint i = 0; i < count && transcriptions.Count < MaxAlternates; i++)
			{
				var alternate = GetPointer(alternates, Slot_IVectorView_GetAt, i);
				try
				{
					var phrase = ReadPhrase(alternate);

					// The alternates usually start with the result itself.
					if (!transcriptions.Exists(transcription => transcription.Text == phrase.Text))
					{
						var start = phrase.StartTime is { } alternateStart && startTime is { } resultStart ? alternateStart - resultStart : TimeSpan.Zero;
						transcriptions.Add(new SpeechTranscription(phrase.Text, phrase.RawConfidence, start, phrase.Duration));
					}
				}
				finally
				{
					Release(alternate);
				}
			}
		}
		finally
		{
			Release(alternates);
		}

		return transcriptions;
	}

	private static (string Text, double RawConfidence, DateTimeOffset? StartTime, TimeSpan Duration) ReadPhrase(nint result)
	{
		var text = GetString(result, Slot_ISpeechRecognitionResult_get_Text);
		var rawConfidence = GetDouble(result, Slot_ISpeechRecognitionResult_get_RawConfidence);

		var timing = QueryInterface(result, IID_ISpeechRecognitionResult2);
		try
		{
			// Windows.Foundation.DateTime counts 100ns ticks since 1601, like a FILETIME.
			var startTime = GetInt64(timing, Slot_ISpeechRecognitionResult2_get_PhraseStartTime);
			DateTimeOffset? phraseStart = startTime > 0 ? DateTimeOffset.FromFileTime(startTime) : null;
			var duration = TimeSpan.FromTicks(GetInt64(timing, Slot_ISpeechRecognitionResult2_get_PhraseDuration));
			return (text, rawConfidence, phraseStart, duration);
		}
		finally
		{
			Release(timing);
		}
	}

	private static SpeechUtteranceOutcome CreateOutcome(SpeechUtteranceOutcomeKind kind)
		=> new(kind, Array.Empty<SpeechTranscription>());

	private static SpeechUtteranceOutcome CreateErrorOutcome(SpeechRecognitionResultStatus status, string message)
		=> new(SpeechUtteranceOutcomeKind.Error, Array.Empty<SpeechTranscription>(), ErrorStatus: status, ErrorMessage: message);

	private SpeechUtteranceOutcome CreateErrorOutcome(Exception e)
	{
		if (this.Log().IsEnabled(LogLevel.Warning))
		{
			var hint = e.HResult switch
			{
				SpeechRecognizer.SpeechPrivacyPolicyNotAcceptedHResult => " Turn on Online speech recognition in Settings > Privacy & security > Speech.",
				E_ACCESSDENIED => " Allow desktop apps to use the microphone in Settings > Privacy & security > Microphone.",
				_ => string.Empty,
			};

			this.Log().Warn($"Speech recognition failed (0x{e.HResult:X8}): {e.Message}{hint}");
		}

		var status = e.HResult == E_ACCESSDENIED ? SpeechRecognitionResultStatus.MicrophoneUnavailable : SpeechRecognitionResultStatus.Unknown;
		return CreateErrorOutcome(status, e.Message);
	}

	// SpeechRecognizer expects the events on the thread that started the recognition, usually the UI thread.
	private static void Raise(SynchronizationContext? context, Action raise)
	{
		if (context is null)
		{
			raise();
		}
		else
		{
			context.Post(static state => ((Action)state!)(), raise);
		}
	}

	// Drops what the engine still reports for a canceled utterance: SpeechRecognizer would take it for the next one.
	private void RaiseForRunningUtterance(Action raise)
	{
		int utteranceId;
		SynchronizationContext? context;
		lock (_gate)
		{
			utteranceId = _runningUtteranceId;
			context = _eventContext;
			if (!IsCurrentUtterance(utteranceId))
			{
				return;
			}
		}

		Raise(context, () =>
		{
			lock (_gate)
			{
				if (!IsCurrentUtterance(utteranceId))
				{
					return;
				}
			}

			raise();
		});
	}

	private bool IsCurrentUtterance(int utteranceId)
		=> !_disposed && utteranceId != 0 && utteranceId == _utteranceId && utteranceId != _canceledUtteranceId;

	private void OnNativeStateChanged(nint sender, nint args)
	{
		switch ((SpeechRecognizerState)GetInt32(args, Slot_ISpeechRecognizerStateChangedEventArgs_get_State))
		{
			case SpeechRecognizerState.SpeechDetected:
				RaiseForRunningUtterance(() => SpeechDetected?.Invoke(this, EventArgs.Empty));
				break;

			// The engine stopped listening and computes the final result.
			case SpeechRecognizerState.Processing:
				RaiseForRunningUtterance(() => AudioCaptureEnded?.Invoke(this, EventArgs.Empty));
				break;
		}
	}

	private void OnNativeHypothesisGenerated(nint sender, nint args)
	{
		var hypothesis = GetPointer(args, Slot_ISpeechRecognitionHypothesisGeneratedEventArgs_get_Hypothesis);
		string text;
		try
		{
			text = GetString(hypothesis, Slot_ISpeechRecognitionHypothesis_get_Text);
		}
		finally
		{
			Release(hypothesis);
		}

		RaiseForRunningUtterance(() => HypothesisGenerated?.Invoke(this, text));
	}

	private nint AcquireReference(ref nint field)
	{
		lock (_gate)
		{
			var pointer = field;
			if (pointer != 0)
			{
				AddRef(pointer);
			}

			return pointer;
		}
	}

	private void ReleaseRecognizer()
	{
		nint recognizer, recognizer2;
		lock (_gate)
		{
			recognizer = _recognizer;
			recognizer2 = _recognizer2;
			_recognizer = 0;
			_recognizer2 = 0;
		}

		if (recognizer2 != 0)
		{
			TryRun(() => RemoveEventHandler(recognizer2, Slot_ISpeechRecognizer2_remove_HypothesisGenerated, _hypothesisGeneratedToken));
			Release(recognizer2);
		}

		if (recognizer != 0)
		{
			TryRun(() => RemoveEventHandler(recognizer, Slot_ISpeechRecognizer_remove_StateChanged, _stateChangedToken));

			// Close ends any in-flight recognition, which then completes as canceled.
			TryRun(() => Close(recognizer));
			Release(recognizer);
		}

		_stateChangedToken = 0;
		_hypothesisGeneratedToken = 0;

		void TryRun(Action action)
		{
			try
			{
				action();
			}
			catch (Exception e) when (!IsFatal(e))
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"Releasing the speech recognizer: {e.Message}");
				}
			}
		}
	}
}
