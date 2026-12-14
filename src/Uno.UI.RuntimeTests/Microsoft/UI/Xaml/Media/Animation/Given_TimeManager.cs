#if HAS_UNO
using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_TimeManager
{
	// While no frame is produced (a hidden window), only what ends keeps ticking: a storyboard that repeats forever
	// would otherwise tick for as long as the window stays hidden.
	[TestMethod]
	public async Task When_Only_Endless_Storyboard_Runs_Then_No_Tick_Without_Frames()
	{
		TranslateTransform transform = new();
		Border border = new() { Width = 50, Height = 50, RenderTransform = transform };
		await UITestHelper.Load(border);

		var endless = CreateStoryboard(transform, RepeatBehavior.Forever);
		var finite = CreateStoryboard(transform, new RepeatBehavior(1));
		try
		{
			endless.Begin();
			await TestServices.WindowHelper.WaitFor(
				() => transform.X > 0 && !TimeManager.Instance.NeedsTickWithoutFrames(),
				message: "An endless storyboard should not need ticks without frames");

			finite.Begin();
			Assert.IsTrue(TimeManager.Instance.NeedsTickWithoutFrames(), "A storyboard that ends has to complete without frames");
		}
		finally
		{
			finite.Stop();
			endless.Stop();
		}
	}

	private static Storyboard CreateStoryboard(TranslateTransform target, RepeatBehavior repeatBehavior)
	{
		DoubleAnimation animation = new() { To = 100, Duration = TimeSpan.FromSeconds(10), RepeatBehavior = repeatBehavior };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));

		return new Storyboard { Children = { animation } };
	}
}
#endif
