#if HAS_UNO
using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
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

	[TestMethod]
	public async Task When_Storyboard_Cuts_Off_Endless_Child_Then_Ticks_Without_Frames()
	{
		TranslateTransform transform = new();
		Border border = new() { Width = 50, Height = 50, RenderTransform = transform };
		await UITestHelper.Load(border);

		var storyboard = CreateStoryboard(transform, RepeatBehavior.Forever);
		storyboard.Duration = TimeSpan.FromSeconds(20);
		try
		{
			// Storyboards left behind by other tests have to end first.
			await TestServices.WindowHelper.WaitFor(() => !TimeManager.Instance.NeedsTickWithoutFrames(), timeoutMS: 45_000, message: "Nothing should need a tick yet");

			storyboard.Begin();
			Assert.IsTrue(TimeManager.Instance.NeedsTickWithoutFrames(), "The storyboard ends, although its child never does");
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Completed_Handler_Added_Twice_Then_Last_One_Is_Removed()
	{
		TranslateTransform transform = new();
		Border border = new() { Width = 50, Height = 50, RenderTransform = transform };
		await UITestHelper.Load(border);

		var calls = "";
		void First(object sender, object e) => calls += "A";
		void Second(object sender, object e) => calls += "B";

		var storyboard = CreateStoryboard(transform, new RepeatBehavior(1));
		storyboard.Completed += First;
		storyboard.Completed += Second;
		storyboard.Completed += First;
		storyboard.Completed -= First;
		try
		{
			storyboard.Begin();
			storyboard.SkipToFill();
			await AnimationTestHelper.WaitForFrame(() => calls.Length == 2, "both handlers should run");

			Assert.AreEqual("AB", calls);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	// Nothing is raised for an event without handlers, as in CEventManager::Raise.
	[TestMethod]
	public async Task When_Completed_Without_Handlers_Then_Later_Handler_Is_Not_Called()
	{
		TranslateTransform transform = new();
		Border border = new() { Width = 50, Height = 50, RenderTransform = transform };
		await UITestHelper.Load(border);

		var calls = 0;
		void Removed(object sender, object e) => Assert.Fail("The handler was removed");

		var storyboard = CreateStoryboard(transform, new RepeatBehavior(1));
		storyboard.Completed += Removed;
		storyboard.Completed -= Removed;
		try
		{
			storyboard.Begin();
			storyboard.SkipToFill();
			storyboard.Completed += (_, _) => calls++;
			await AnimationTestHelper.WaitForFrames();

			Assert.AreEqual(0, calls);
		}
		finally
		{
			storyboard.Stop();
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

	// A property-changed callback of the app can throw from the tick: only the storyboard that caused it stops.
	[TestMethod]
	public async Task When_Storyboard_Throws_During_Tick_Then_Older_Storyboards_Still_Run()
	{
		TranslateTransform transform = new();
		TranslateTransform throwing = new();
		StackPanel panel = new()
		{
			Children =
			{
				new Border { Width = 50, Height = 50, RenderTransform = transform },
				new Border { Width = 50, Height = 50, RenderTransform = throwing },
			},
		};
		await UITestHelper.Load(panel);

		var shouldThrow = true;
		var throwCount = 0;
		throwing.RegisterPropertyChangedCallback(TranslateTransform.XProperty, (_, _) =>
		{
			if (shouldThrow)
			{
				throwCount++;
				throw new InvalidOperationException("Thrown by the test");
			}
		});

		var older = CreateStoryboard(transform, new RepeatBehavior(1));
		var failing = CreateStoryboard(throwing, new RepeatBehavior(1));
		try
		{
			older.Begin();
			// The newest storyboard is ticked first.
			failing.Begin();

			await AnimationTestHelper.WaitForFrame(() => throwCount > 0, "the callback should throw");
			await AnimationTestHelper.WaitForFrame(() => transform.X > 0, "the older storyboard should run");
			Assert.AreEqual(1, throwCount, "The failing storyboard should not be ticked again");
		}
		finally
		{
			shouldThrow = false;
			failing.Stop();
			older.Stop();
		}
	}

	[TestMethod]
	public async Task When_Endless_Storyboard_Loses_Its_Target_Then_It_Is_Released()
	{
		var storyboard = BeginOnCollectedTarget();

		for (var i = 0; i < 50 && storyboard.IsAlive; i++)
		{
			await AnimationTestHelper.WaitForFrames(1);
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}

		Assert.IsFalse(storyboard.IsAlive, "The time manager should not keep a storyboard that can't animate anything anymore");

		[MethodImpl(MethodImplOptions.NoInlining)]
		static WeakReference BeginOnCollectedTarget()
		{
			// The opacity of an element is animated without the element being in the tree.
			Border border = new();
			DoubleAnimation animation = new() { From = 1, To = 0, Duration = TimeSpan.FromSeconds(1) };
			Storyboard.SetTarget(animation, border);
			Storyboard.SetTargetProperty(animation, nameof(UIElement.Opacity));
			Storyboard storyboard = new() { Children = { animation }, RepeatBehavior = RepeatBehavior.Forever };
			storyboard.Begin();
			return new WeakReference(storyboard);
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
