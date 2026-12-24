#if HAS_UNO
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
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
			// Storyboards left behind by other tests have to end first.
			await TestServices.WindowHelper.WaitFor(
				() => transform.X > 0 && !TimeManager.Instance.NeedsTickWithoutFrames(),
				timeoutMS: 45_000,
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

	// The tick that follows layout also runs when no frame tick preceded it, so a storyboard begun from layout (Loaded,
	// a visual state change) applies its first values in the frame being rendered.
	[TestMethod]
	public async Task When_Layout_Without_Frame_Tick_Then_New_Storyboard_Is_Ticked()
	{
		TranslateTransform transform = new();
		Border border = new() { Width = 50, Height = 50, RenderTransform = transform };
		await UITestHelper.Load(border);
		await TestServices.WindowHelper.WaitForIdle();

		DoubleAnimation animation = new() { From = 40, To = 100, Duration = TimeSpan.FromSeconds(10) };
		Storyboard.SetTarget(animation, transform);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));
		Storyboard storyboard = new() { Children = { animation } };
		try
		{
			storyboard.Begin();
			Assert.AreEqual(0, transform.X);

			TimeManager.Instance.TickNewTimelinesAfterLayout();
			Assert.AreEqual(40, transform.X, 0.5);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	// A property registered by app code is set after the tick, not from within it (CAnimation::DoAnimationValueOperation).
	[TestMethod]
	public async Task When_Custom_Property_Is_Animated_Then_Value_Is_Deferred()
	{
		CustomTarget target = new() { Width = 50, Height = 50 };
		await UITestHelper.Load(target, x => x.IsLoaded);
		await TestServices.WindowHelper.WaitForIdle();

		DoubleAnimation animation = new() { From = 40, To = 100, Duration = TimeSpan.FromSeconds(10), EnableDependentAnimation = true };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, nameof(CustomTarget.Custom));
		Storyboard storyboard = new() { Children = { animation } };
		try
		{
			storyboard.Begin();
			TimeManager.Instance.TickNewTimelines();

			Assert.AreEqual(0d, target.Custom);
			Assert.IsTrue(Uno.UI.Xaml.Core.CoreServices.Instance.HasDeferredAnimationOperations);

			await TestServices.WindowHelper.WaitFor(() => target.Custom >= 40, message: "the deferred value should be applied after the tick");
		}
		finally
		{
			storyboard.Stop();
		}
	}

	// Other tests rely on this: a frame that takes longer than the polling of WaitForIdle must not make it return early.
	[TestMethod]
	public async Task When_Slow_Frame_Queues_Work_Then_WaitForIdle_Includes_It()
	{
		TranslateTransform transform = new();
		Border border = new() { Width = 50, Height = 50, RenderTransform = transform };
		await UITestHelper.Load(border);
		await TestServices.WindowHelper.WaitForIdle();

		var isQueued = false;
		var hasRun = false;
		transform.RegisterPropertyChangedCallback(TranslateTransform.XProperty, (_, _) =>
		{
			if (!isQueued)
			{
				isQueued = true;
				var start = Stopwatch.GetTimestamp();
				while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 50)
				{
				}

				border.DispatcherQueue.TryEnqueue(() => hasRun = true);
			}
		});

		DoubleAnimation animation = new() { From = 40, To = 100, Duration = TimeSpan.FromSeconds(10) };
		Storyboard.SetTarget(animation, transform);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));
		Storyboard storyboard = new() { Children = { animation } };
		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsTrue(isQueued, "WaitForIdle should wait for the first tick of the storyboard");
			Assert.IsTrue(hasRun, "WaitForIdle should wait for the work queued by that tick");
		}
		finally
		{
			storyboard.Stop();
		}
	}

	private sealed partial class CustomTarget : ContentControl
	{
		public double Custom
		{
			get => (double)GetValue(CustomProperty);
			set => SetValue(CustomProperty, value);
		}

		public static DependencyProperty CustomProperty { get; } = DependencyProperty.Register(
			nameof(Custom), typeof(double), typeof(CustomTarget), new PropertyMetadata(0d));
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
