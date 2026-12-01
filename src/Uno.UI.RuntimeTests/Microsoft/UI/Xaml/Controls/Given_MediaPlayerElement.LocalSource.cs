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
