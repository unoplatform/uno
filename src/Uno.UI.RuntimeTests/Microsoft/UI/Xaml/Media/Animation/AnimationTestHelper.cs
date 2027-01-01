using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI.ViewManagement;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>
/// Waits for animation tests. They count frames or wait for a condition, so a slow machine only makes them slower.
/// </summary>
internal static class AnimationTestHelper
{
	private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

	/// <summary>Waits for a number of frames, each of which ticks the running animations.</summary>
	public static Task WaitForFrames(int count = 5)
		=> WaitForFrame(() => count-- <= 0, "frames should be rendered");

	/// <summary>
	/// Waits for the first frame on which the condition holds. Unlike a wait without frames, it also sees the values that
	/// WinUI only updates on the UI thread while something asks it for frames.
	/// </summary>
	public static async Task WaitForFrame(Func<bool> condition, string message)
	{
		TaskCompletionSource<bool> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
		void OnRendering(object sender, object e)
		{
			try
			{
				if (condition())
				{
					done.TrySetResult(true);
				}
			}
			catch (Exception error)
			{
				done.TrySetException(error);
			}
		}

		CompositionTarget.Rendering += OnRendering;
		try
		{
			if (await Task.WhenAny(done.Task, Task.Delay(_timeout)) != done.Task)
			{
				Assert.Fail($"Timed out: {message}");
			}

			await done.Task;
		}
		finally
		{
			CompositionTarget.Rendering -= OnRendering;
		}
	}

	/// <summary>
	/// WinUI ends the transitions between visual states at once when animations are turned off in Windows, as on some CI
	/// agents. There is no transition to test then. Uno runs them regardless of the setting.
	/// </summary>
	public static void RequireSystemAnimations()
	{
#if !HAS_UNO
		if (!new UISettings().AnimationsEnabled)
		{
			Assert.Inconclusive("Animations are turned off in Windows.");
		}
#endif
	}
}
