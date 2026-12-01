using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_MediaPlayerElement
{
	// Shipped with the SamplesApp, so these tests don't depend on the network.
	private static readonly Uri LocalTestVideoUri = new("ms-appx:///Assets/Videos/Getting_Started_with_Uno_Platform_for_Figma.mp4");

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	// WASM (HTML5) never leaves Opening so Paused is unreachable.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Local_Source_Without_AutoPlay_Then_Opens_Paused_And_Play_Button_Plays()
	{
		CheckMediaPlayerExtensionAvailability();
		var sut = new MediaPlayerElement()
		{
			AutoPlay = false,
			AreTransportControlsEnabled = true,
			Source = MediaSource.CreateFromUri(LocalTestVideoUri),
			Width = 320,
			Height = 240,
		};

		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			var session = sut.MediaPlayer.PlaybackSession;

			// Opened but not started, the transport controls leave their loading state and offer to play.
			await WaitForPlaybackState(session, MediaPlaybackState.Paused);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Normal", GetCurrentStateName(sut.TransportControls, "MediaStates"));
			Assert.AreEqual("PlayState", GetCurrentStateName(sut.TransportControls, "PlayPauseStates"));
			Assert.IsTrue(session.NaturalDuration > TimeSpan.Zero, $"NaturalDuration is {session.NaturalDuration}.");

			InvokePlayPauseButton(sut.TransportControls);

			await WaitForPlaybackState(session, MediaPlaybackState.Playing);
			await WindowHelper.WaitFor(
				() => session.Position > TimeSpan.FromSeconds(0.5),
				timeoutMS: PlaybackTimeoutMS,
				message: "Playback did not advance after the play button was invoked.");
			Assert.AreEqual("PauseState", GetCurrentStateName(sut.TransportControls, "PlayPauseStates"));
		}
		finally
		{
			sut.MediaPlayer?.Pause();
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	[DataRow(true, false, DisplayName = "AutoPlay")]
	[DataRow(false, true, DisplayName = "Play() in Loaded")]
	// The headless browser the runtime tests run in may not play this MP4, so playback isn't asserted there.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Local_Source_Starts_Playing_Then_Transport_Controls_Show_Pause(bool autoPlay, bool playOnLoaded)
	{
		CheckMediaPlayerExtensionAvailability();
		var sut = new MediaPlayerElement()
		{
			AutoPlay = autoPlay,
			AreTransportControlsEnabled = true,
			Source = MediaSource.CreateFromUri(LocalTestVideoUri),
			Width = 320,
			Height = 240,
		};

		if (playOnLoaded)
		{
			sut.Loaded += (s, _) => ((MediaPlayerElement)s).MediaPlayer?.Play();
		}

		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			var session = sut.MediaPlayer.PlaybackSession;

			await WaitForPlaybackState(session, MediaPlaybackState.Playing);
			await WindowHelper.WaitFor(
				() => session.Position > TimeSpan.FromSeconds(0.5),
				timeoutMS: PlaybackTimeoutMS,
				message: "Playback did not advance.");
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("PauseState", GetCurrentStateName(sut.TransportControls, "PlayPauseStates"));

			// The button pauses what is playing, rather than asking to play it.
			InvokePlayPauseButton(sut.TransportControls);
			await WaitForPlaybackState(session, MediaPlaybackState.Paused);
			Assert.AreEqual("PlayState", GetCurrentStateName(sut.TransportControls, "PlayPauseStates"));
		}
		finally
		{
			sut.MediaPlayer?.Pause();
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	[DataRow("ms-appx:///Assets/Videos/No_Such_Video.mp4", DisplayName = "Missing file")]
	[DataRow("http://127.0.0.1:9/no-such-video.mp4", DisplayName = "Unreachable URL")]
	public async Task When_Source_Fails_Then_Transport_Controls_Leave_Loading(string uri)
	{
		CheckMediaPlayerExtensionAvailability();
		var sut = new MediaPlayerElement()
		{
			AutoPlay = false,
			AreTransportControlsEnabled = true,
			Width = 320,
			Height = 240,
		};

		var failed = false;
		var opened = false;
		var offUIThread = false;

		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.MediaPlayer.MediaFailed += (_, _) => failed = true;
			sut.MediaPlayer.MediaOpened += (_, _) => opened = true;
			// The transport controls update their visual states from this event.
			sut.MediaPlayer.PlaybackSession.PlaybackStateChanged += (_, _) => offUIThread |= !sut.Dispatcher.HasThreadAccess;
			sut.Source = MediaSource.CreateFromUri(new Uri(uri));

			await WindowHelper.WaitFor(() => failed, timeoutMS: PlaybackTimeoutMS, message: "MediaFailed was not raised.");
			await WaitForPlaybackState(sut.MediaPlayer.PlaybackSession, MediaPlaybackState.None);
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(opened, "MediaOpened was raised for a source that failed.");
			Assert.IsFalse(offUIThread, "The playback state changed off the UI thread.");
			Assert.AreNotEqual("Loading", GetCurrentStateName(sut.TransportControls, "MediaStates"));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	// The headless browser the runtime tests run in may not play this MP4, so playback isn't asserted there.
	// The iOS and tvOS player still hears every item's end, failure and stall (MediaPlayer.UIKit.cs, Observer).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm | RuntimeTestPlatforms.SkiaUIKit)]
	public async Task When_One_Of_Two_Players_Ends_Then_The_Other_Keeps_Playing()
	{
		CheckMediaPlayerExtensionAvailability();
		var ending = new MediaPlayerElement() { AutoPlay = true, Source = MediaSource.CreateFromUri(LocalTestVideoUri), Width = 160, Height = 120 };
		var other = new MediaPlayerElement() { AutoPlay = true, Source = MediaSource.CreateFromUri(LocalTestVideoUri), Width = 160, Height = 120 };
		var endingEnded = false;
		var otherEnded = false;

		try
		{
			WindowHelper.WindowContent = new StackPanel { Orientation = Orientation.Horizontal, Children = { ending, other } };
			await WindowHelper.WaitForLoaded(ending);
			await WindowHelper.WaitForLoaded(other);
			ending.MediaPlayer.MediaEnded += (_, _) => endingEnded = true;
			other.MediaPlayer.MediaEnded += (_, _) => otherEnded = true;

			await WaitForPlaybackState(ending.MediaPlayer.PlaybackSession, MediaPlaybackState.Playing);
			await WaitForPlaybackState(other.MediaPlayer.PlaybackSession, MediaPlaybackState.Playing);
			await WindowHelper.WaitFor(() => ending.MediaPlayer.PlaybackSession.NaturalDuration > TimeSpan.FromSeconds(2), timeoutMS: PlaybackTimeoutMS);

			ending.MediaPlayer.PlaybackSession.Position = ending.MediaPlayer.PlaybackSession.NaturalDuration - TimeSpan.FromSeconds(1);
			await WindowHelper.WaitFor(() => endingEnded, timeoutMS: PlaybackTimeoutMS, message: "The first player did not end.");
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(otherEnded, "The second player reported the first one's end.");
			Assert.AreEqual(MediaPlaybackState.Playing, other.MediaPlayer.PlaybackSession.PlaybackState);
		}
		finally
		{
			ending.MediaPlayer?.Pause();
			other.MediaPlayer?.Pause();
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	[DataRow("ms-appx:///Assets/Videos/Getting_Started_with_Uno_Platform_for_Figma.mp4", DisplayName = "Opens")]
	[DataRow("ms-appx:///Assets/Videos/No_Such_Video.mp4", DisplayName = "Fails")]
	public async Task When_Player_Is_Disposed_While_Its_Source_Opens_Then_Nothing_Is_Reported(string uri)
	{
		CheckMediaPlayerExtensionAvailability();
		var player = new Windows.Media.Playback.MediaPlayer();
		var reported = 0;
		player.MediaOpened += (_, _) => reported++;
		player.MediaFailed += (_, _) => reported++;

		player.Source = MediaSource.CreateFromUri(new Uri(uri));
		player.Dispose();
		var reportedAtDispose = reported;

		// Long enough for the source to open or fail, which would call back into the disposed player.
		await Task.Delay(TimeSpan.FromSeconds(2));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(reportedAtDispose, reported, "The disposed player reported its source.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	// LibVLC (Win32, X11) reads its disposed player right after raising MediaOpened (SharedMediaPlayerExtension.OnLoadedMetadata).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaX11)]
	[DataRow("ms-appx:///Assets/Videos/No_Such_Video.mp4", DisplayName = "From MediaFailed")]
	[DataRow("ms-appx:///Assets/Videos/Getting_Started_with_Uno_Platform_for_Figma.mp4", DisplayName = "From MediaOpened")]
	public async Task When_Player_Is_Disposed_From_Its_Own_Event_Then_Nothing_More_Is_Reported(string uri)
	{
		CheckMediaPlayerExtensionAvailability();
		var player = new Windows.Media.Playback.MediaPlayer();
		var (raised, after) = ListenAndDisposeOnFirstEvent(player);

		player.Source = MediaSource.CreateFromUri(new Uri(uri));

		await WindowHelper.WaitFor(() => raised(), timeoutMS: PlaybackTimeoutMS, message: "The player reported nothing.");
		await Task.Delay(TimeSpan.FromSeconds(2));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(0, after(), "The player reported more after it was disposed.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	// The headless browser the runtime tests run in may not play this MP4, so playback isn't asserted there.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Player_Is_Disposed_From_MediaEnded_Then_Nothing_More_Is_Reported()
	{
		CheckMediaPlayerExtensionAvailability();
		var player = new Windows.Media.Playback.MediaPlayer();
		var opened = false;
		player.MediaOpened += (_, _) => opened = true;
		player.Source = MediaSource.CreateFromUri(LocalTestVideoUri);

		await WindowHelper.WaitFor(() => opened && player.PlaybackSession.NaturalDuration > TimeSpan.FromSeconds(2), timeoutMS: PlaybackTimeoutMS, message: "The video did not open.");
		var (raised, after) = ListenAndDisposeOnFirstEvent(player, onlyEnded: true);
		player.Play();
		player.PlaybackSession.Position = player.PlaybackSession.NaturalDuration - TimeSpan.FromSeconds(1);

		await WindowHelper.WaitFor(() => raised(), timeoutMS: PlaybackTimeoutMS, message: "The video did not end.");
		await Task.Delay(TimeSpan.FromSeconds(2));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(0, after(), "The player reported more after it was disposed.");
	}

	// Disposes the player from the first of its events, as an app tearing down on an error or at the end would.
	private static (Func<bool> Raised, Func<int> After) ListenAndDisposeOnFirstEvent(Windows.Media.Playback.MediaPlayer player, bool onlyEnded = false)
	{
		var disposed = false;
		var after = 0;
		void OnEvent()
		{
			if (disposed)
			{
				after++;
				return;
			}

			disposed = true;
			player.Dispose();
		}

		player.MediaEnded += (_, _) => OnEvent();
		if (!onlyEnded)
		{
			player.MediaFailed += (_, _) => OnEvent();
			player.MediaOpened += (_, _) => OnEvent();
		}

		return (() => disposed, () => after);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	public async Task When_Source_Is_Cleared_While_It_Opens_Then_It_Does_Not_Report_Opening()
	{
		CheckMediaPlayerExtensionAvailability();
		var sut = new MediaPlayerElement() { AutoPlay = false, Width = 320, Height = 240 };
		var opened = false;

		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.MediaPlayer.MediaOpened += (_, _) => opened = true;

			sut.Source = MediaSource.CreateFromUri(LocalTestVideoUri);
			sut.Source = null;

			await Task.Delay(TimeSpan.FromSeconds(2));
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(opened, "MediaOpened was raised for a source that was cleared.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	// Setting the source stops the player and then clears it; both pause it natively, which reports the rate change:
	// macOS only, where that report comes at once.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Playing_Source_Is_Cleared_Then_State_Goes_Straight_To_None()
	{
		CheckMediaPlayerExtensionAvailability();
		var sut = new MediaPlayerElement()
		{
			AutoPlay = true,
			Source = MediaSource.CreateFromUri(LocalTestVideoUri),
			Width = 320,
			Height = 240,
		};

		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			var session = sut.MediaPlayer.PlaybackSession;
			await WaitForPlaybackState(session, MediaPlaybackState.Playing);

			var states = new System.Collections.Generic.List<MediaPlaybackState>();
			session.PlaybackStateChanged += (_, _) => states.Add(session.PlaybackState);
			sut.Source = null;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("None", string.Join(", ", states), "The states a playing source went through as it was cleared.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	// The native player reports an item's readiness in two callbacks, the state and then MediaOpened: macOS only.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Source_Is_Replaced_From_The_State_Its_Readiness_Raised_Then_Only_The_New_Source_Opens()
	{
		CheckMediaPlayerExtensionAvailability();
		var player = new Windows.Media.Playback.MediaPlayer();
		var session = player.PlaybackSession;
		var replaced = false;
		var opened = 0;
		var openedWhileOpening = 0;
		session.PlaybackStateChanged += (_, _) =>
		{
			if (!replaced && session.PlaybackState == MediaPlaybackState.Paused)
			{
				replaced = true;
				player.Source = MediaSource.CreateFromUri(LocalTestVideoUri);
			}
		};
		player.MediaOpened += (_, _) =>
		{
			opened++;
			if (session.PlaybackState == MediaPlaybackState.Opening)
			{
				openedWhileOpening++;
			}
		};

		try
		{
			player.Source = MediaSource.CreateFromUri(LocalTestVideoUri);

			await WindowHelper.WaitFor(() => replaced && session.PlaybackState == MediaPlaybackState.Paused, timeoutMS: PlaybackTimeoutMS, message: "The second source did not open.");
			await Task.Delay(TimeSpan.FromSeconds(2));
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, openedWhileOpening, "The replaced source was reported opened while the new one opened.");
			Assert.AreEqual(1, opened, "MediaOpened count.");
		}
		finally
		{
			player.Dispose();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23656")]
	// WASM (HTML5) never leaves Opening, so the duration isn't refreshed on bind there.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Transport_Controls_Are_Retemplated_Then_The_Position_Slider_Gets_The_Duration()
	{
		CheckMediaPlayerExtensionAvailability();
		var sut = new MediaPlayerElement()
		{
			AutoPlay = false,
			AreTransportControlsEnabled = true,
			Source = MediaSource.CreateFromUri(LocalTestVideoUri),
			Width = 320,
			Height = 240,
		};

		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			var session = sut.MediaPlayer.PlaybackSession;
			await WaitForPlaybackState(session, MediaPlaybackState.Paused);
			await WindowHelper.WaitFor(() => session.NaturalDuration > TimeSpan.Zero, timeoutMS: PlaybackTimeoutMS);

			// A new template brings a new position slider, created after the duration was reported.
			var mtc = sut.TransportControls;
			var template = mtc.Template;
			mtc.Template = null;
			mtc.Template = template;
			mtc.ApplyTemplate();
			await WindowHelper.WaitForIdle();

			var templateRoot = (FrameworkElement)VisualTreeHelper.GetChild(mtc, 0);
			var slider = (Microsoft.UI.Xaml.Controls.Primitives.RangeBase)templateRoot.FindName("ProgressSlider");
			Assert.IsNotNull(slider, "The transport controls' template has no ProgressSlider.");
			await WindowHelper.WaitFor(() => slider.Maximum == session.NaturalDuration.TotalSeconds, message: $"The slider's maximum is {slider.Maximum}, not {session.NaturalDuration.TotalSeconds}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static async Task WaitForPlaybackState(MediaPlaybackSession session, MediaPlaybackState expected)
	{
		var stopwatch = Stopwatch.StartNew();
		while (session.PlaybackState != expected && stopwatch.ElapsedMilliseconds < PlaybackTimeoutMS)
		{
			await Task.Delay(50);
		}

		Assert.AreEqual(expected, session.PlaybackState, $"The playback state did not reach {expected} within {PlaybackTimeoutMS} ms.");
	}

	private static string GetCurrentStateName(MediaTransportControls mtc, string groupName)
	{
		var templateRoot = (FrameworkElement)VisualTreeHelper.GetChild(mtc, 0);
		var group = VisualStateManager.GetVisualStateGroups(templateRoot).FirstOrDefault(g => g.Name == groupName);
		Assert.IsNotNull(group, $"The transport controls' template has no {groupName} group.");
		return group.CurrentState?.Name;
	}

	private static void InvokePlayPauseButton(MediaTransportControls mtc)
	{
		var templateRoot = (FrameworkElement)VisualTreeHelper.GetChild(mtc, 0);
		var button = (UIElement)templateRoot.FindName("PlayPauseButton");
		Assert.IsNotNull(button, "The transport controls' template has no PlayPauseButton.");

		var peer = FrameworkElementAutomationPeer.CreatePeerForElement(button);
		var invoke = peer?.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
		Assert.IsNotNull(invoke, "The play/pause button can't be invoked.");
		invoke.Invoke();
	}
}
