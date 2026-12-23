using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Media.Core;
using Windows.Media.Playback;
using static Private.Infrastructure.TestServices;
using _MediaPlayer = Windows.Media.Playback.MediaPlayer; // alias to avoid same name root namespace from ios/macos

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.WinAppSDK)]
public class Given_MediaPlayer
{
	[TestMethod]
	public void When_CommandManager_Then_Belongs_To_Its_Player_And_Can_Be_Disabled()
	{
		_MediaPlayer player = new();

		Assert.AreEqual(player, player.CommandManager.MediaPlayer);
		Assert.IsTrue(player.CommandManager.IsEnabled);

		player.CommandManager.IsEnabled = false;

		Assert.IsFalse(player.CommandManager.IsEnabled);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Playing_Then_Position_Moves_All_The_Time()
	{
		var path = Path.Combine(Path.GetTempPath(), $"uno-silence-{Guid.NewGuid():N}.wav");
		WriteSilence(path, seconds: 10);
		using _MediaPlayer player = new() { IsMuted = true };
		var failed = false;
		player.MediaFailed += (_, _) => failed = true;
		try
		{
			player.Source = MediaSource.CreateFromUri(new Uri(path));
			player.Play();
			var session = player.PlaybackSession;
			await WindowHelper.WaitFor(() => failed || session.Position > TimeSpan.FromSeconds(0.5), timeoutMS: 10000);
			if (failed)
			{
				Assert.Inconclusive("The machine can't play sounds.");
			}

			var clock = Stopwatch.StartNew();
			var start = session.Position;
			var last = start;
			TimeSpan worstLag = default, worstStepBack = default;
			while (clock.Elapsed < TimeSpan.FromSeconds(2))
			{
				await Task.Delay(10);
				var position = session.Position;
				var lag = (position - start - clock.Elapsed).Duration();
				worstLag = lag > worstLag ? lag : worstLag;
				worstStepBack = last - position > worstStepBack ? last - position : worstStepBack;
				last = position;
			}

			Assert.IsLessThan(60, worstLag.TotalMilliseconds, "The position doesn't keep up with the time.");
			Assert.IsLessThan(10, worstStepBack.TotalMilliseconds, "The position went back.");

			player.Pause();
			await WindowHelper.WaitFor(() => session.PlaybackState == MediaPlaybackState.Paused);
			var paused = session.Position;
			Assert.IsGreaterThanOrEqualTo(last, paused);
			await Task.Delay(300);
			Assert.AreEqual(paused.TotalMilliseconds, session.Position.TotalMilliseconds, 60);

			session.Position = TimeSpan.FromSeconds(6);
			Assert.AreEqual(6, session.Position.TotalSeconds, 0.05);
		}
		finally
		{
			Release(player, path);
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Sound_Starts_Then_It_Does_Not_Start_Over()
	{
		var path = Path.Combine(Path.GetTempPath(), $"uno-silence-{Guid.NewGuid():N}.wav");
		WriteSilence(path, seconds: 10);
		using _MediaPlayer player = new() { IsMuted = true };
		var failed = false;
		player.MediaFailed += (_, _) => failed = true;
		try
		{
			player.Source = MediaSource.CreateFromUri(new Uri(path));
			player.Play();

			// An app that is still starting: the sound is well under way when the UI thread hears that it was loaded.
			Thread.Sleep(1500);
			await Task.Delay(400);
			if (failed)
			{
				Assert.Inconclusive("The machine can't play sounds.");
			}

			Assert.IsGreaterThan(1, player.PlaybackSession.Position.TotalSeconds);
		}
		finally
		{
			Release(player, path);
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Disposed_With_Position_Reports_Pending_Then_They_Are_Ignored()
	{
		var path = Path.Combine(Path.GetTempPath(), $"uno-silence-{Guid.NewGuid():N}.wav");
		WriteSilence(path, seconds: 10);
		_MediaPlayer player = new() { IsMuted = true };
		var failed = false;
		player.MediaFailed += (_, _) => failed = true;
		player.Source = MediaSource.CreateFromUri(new Uri(path));
		player.Play();
		await WindowHelper.WaitFor(() => failed || player.PlaybackSession.Position > TimeSpan.FromSeconds(0.2), timeoutMS: 10000);
		if (failed)
		{
			Assert.Inconclusive("The machine can't play sounds.");
		}

		// Reports arrive on the UI thread, so they pile up while it is busy.
		Thread.Sleep(700);
		player.Dispose();
		await Task.Delay(100);
		File.Delete(path);
	}

	private static void Release(_MediaPlayer player, string path)
	{
		player.Source = null;
		try
		{
			File.Delete(path);
		}
		catch (IOException)
		{
			// The player may still hold it.
		}
	}

	private static void WriteSilence(string path, int seconds)
	{
		const int Rate = 8000;
		var bytes = Rate * 2 * seconds;
		using BinaryWriter writer = new(File.Create(path));
		writer.Write(Encoding.ASCII.GetBytes("RIFF"));
		writer.Write(36 + bytes);
		writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
		writer.Write(16);
		writer.Write((short)1);
		writer.Write((short)1);
		writer.Write(Rate);
		writer.Write(Rate * 2);
		writer.Write((short)2);
		writer.Write((short)16);
		writer.Write(Encoding.ASCII.GetBytes("data"));
		writer.Write(bytes);
		writer.Write(new byte[bytes]);
	}
}
