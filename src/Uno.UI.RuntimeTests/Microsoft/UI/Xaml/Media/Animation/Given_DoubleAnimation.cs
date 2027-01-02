using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Extensions;
using Microsoft.UI;
using Windows.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using static Private.Infrastructure.TestServices;
using Combinatorial.MSTest;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_DoubleAnimation
	{
		[TestMethod]
		public void When_SeekAlignedToLastTick()
		{
			var target = new Border();
			var doubleAnimation = new DoubleAnimation()
			{
				From = 50d,
				To = 100d,
				EnableDependentAnimation = true
			};
			Storyboard.SetTarget(doubleAnimation, target);
			Storyboard.SetTargetProperty(doubleAnimation, "Height");
			var sb = new Storyboard()
			{
				Children =
				{
					doubleAnimation
				}
			};

			sb.Begin();
			sb.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(50));
		}

		[TestMethod]
		public async Task When_RepeatForever_WithoutFrom()
		{
			// note: Without an actual rendered target, playing the storyboard will not
			// affect the actual value effectively voiding this test.
			var target = new TextBlock() { Text = "asdasd" };
			WindowHelper.WindowContent = target;
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitForLoaded(target);

			var transform = new TranslateTransform();
			target.RenderTransform = transform;

			var animation = new DoubleAnimation()
			{
				// From = ..., // left out for this test
				To = 312,
				Duration = TimeSpan.FromMilliseconds(500),
				FillBehavior = FillBehavior.HoldEnd,
				RepeatBehavior = RepeatBehavior.Forever,
			};
			Storyboard.SetTarget(animation, transform);
			Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));

			var storyboard = new Storyboard();
			storyboard.Children.Add(animation);
			storyboard.Begin();

			// The value must not get stuck at DoubleAnimation.To of 312 after the first iteration.
			await WaitForLoops(() => transform.X, count: 2);

			// Every iteration starts from the base value of 0.
			storyboard.Pause();
			foreach (var iteration in new[] { 0, 1, 4 })
			{
				storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(iteration * 500 + 100));
				Assert.AreEqual(62.4, transform.X, 0.01, $"iteration {iteration} at 20%");

				storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(iteration * 500 + 250));
				Assert.AreEqual(156, transform.X, 0.01, $"iteration {iteration} at 50%");
			}

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_RepeatForever_ShouldLoop()
		{
			var target = new Microsoft.UI.Xaml.Shapes.Rectangle
			{
				Stretch = Stretch.Fill,
				Fill = new SolidColorBrush(Colors.SkyBlue),
				Width = 50,
				Height = 50,
			};
			WindowHelper.WindowContent = target;
			await WindowHelper.WaitForLoaded(target);
			await WindowHelper.WaitForIdle();

			var animation = new DoubleAnimation
			{
				EnableDependentAnimation = true,
				From = 0,
				To = 50,
				RepeatBehavior = RepeatBehavior.Forever,
				Duration = TimeSpan.FromMilliseconds(500),
			}.BindTo(target, nameof(Rectangle.Width));
			var storyboard = animation.ToStoryboard();
			storyboard.Begin();

			await WaitForLoops(() => target.Width, count: 2);

			// This 500ms animation climbs from 0 to 50, resets to 0 instantly, and repeats forever.
			storyboard.Pause();
			for (int iteration = 0; iteration < 10; iteration++)
			{
				for (int step = 1; step < 5; step++)
				{
					storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(iteration * 500 + step * 100));
					Assert.AreEqual(step * 10, target.Width, 0.01, $"iteration {iteration}, step {step}");
				}
			}

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_StartingFrom_AnimatedValue() // value from completed(filling) animation
		{
			var translate = new TranslateTransform();
			var border = new Border()
			{
				Background = new SolidColorBrush(Colors.Pink),
				Margin = new Thickness(0, 50, 0, 0),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			// Start an animation. Its final value will serve as
			// the inferred starting value for the next animation.
			var animation0 = new DoubleAnimation
			{
				// From = should be 0
				To = 50,
				Duration = new Duration(TimeSpan.FromMilliseconds(200)),
			}.BindTo(translate, nameof(translate.Y));
			bool completed = false;
			var storyboard0 = animation0.ToStoryboard();
			storyboard0.Completed += (s, e) => completed = true;
			storyboard0.Begin();
			await AnimationTestHelper.WaitForFrame(() => completed, "animation #0 should complete");

			// Start an second animation which should pick up from current animated value.
			var animation1 = new DoubleAnimation
			{
				// From = should be 50 from animation #0
				To = -50,
				Duration = new Duration(TimeSpan.FromMinutes(1)),
			}.BindTo(translate, nameof(translate.Y));
			var storyboard1 = animation1.ToStoryboard();
			storyboard1.Begin();
			await AnimationTestHelper.WaitForFrame(() => translate.Y != 50, "animation #1 should start moving");

			// At the start of a 1 min animation where the value is animating from 50 to -50,
			// the value should be still positive.
			var y = GetTranslateY(translate, isStillAnimating: true);
			Assert.IsGreaterThan(0, y, $"Expecting Translate.Y to be still positive: {y}");

			storyboard1.Stop();
		}

		[TestMethod]
		public async Task When_StartingFrom_AnimatingValue() // value from mid animation
		{
			var translate = new TranslateTransform();
			var border = new Border()
			{
				Background = new SolidColorBrush(Colors.Pink),
				Margin = new Thickness(0, 50, 0, 0),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			translate.Y = 50;
			await WindowHelper.WaitForIdle();
			await Task.Delay(1000);
			var threshold = GetTranslateY(translate); // snapshot the value

			// Start an animation. Its animating value will serve as
			// the inferred starting value for the next animation.
			// Both run long enough that a multi-second frame (software rendering) between the samples cannot finish them.
			var animation0 = new DoubleAnimation
			{
				From = 100,
				To = 105,
				Duration = new Duration(TimeSpan.FromSeconds(30)),
			}.BindTo(translate, nameof(translate.Y));
			animation0.ToStoryboard().Begin();
			await WindowHelper.WaitFor(() => translate.Y > 50, timeoutMS: 30000, message: "animation #0 never applied a frame");

			// Start an second animation which should pick up from current animating value.
			var animation1 = new DoubleAnimation
			{
				// From = should be around 100~105 from animation #0
				To = 50,
				Duration = new Duration(TimeSpan.FromSeconds(30)),
			}.BindTo(translate, nameof(translate.Y));
			var beforeSecond = translate.Y;
			animation1.ToStoryboard().Begin();
			await WindowHelper.WaitFor(() => Math.Abs(translate.Y - beforeSecond) > 0.0001, timeoutMS: 30000, message: "animation #1 never applied a frame");

			var value = GetTranslateY(translate, isStillAnimating: true);
			if (value is double y)
			{
				// Animation #1 should be animating from around[100~105] to 50, and not from 0 (unanimated Local value).
				Assert.IsGreaterThan(50, y, $"Expecting Translate.Y to be still positive: {y}");
			}
			else
			{
				Assert.Fail($"Translate.Y is not a double: value={value}");
			}
		}

		[TestMethod]
		[CombinatorialData]
		public async Task When_OverridingFillingValue_WithLocalValue(bool skipToFill)
		{
			var translate = new TranslateTransform();
			var border = new Border()
			{
				Background = new SolidColorBrush(Colors.Pink),
				Margin = new Thickness(0, 50, 0, 0),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			// Animate the value to fill.
			var animation0 = new DoubleAnimation
			{
				To = 100,
				Duration = new Duration(TimeSpan.FromSeconds(1)),
			}.BindTo(translate, nameof(translate.Y));
			if (skipToFill)
			{
				var storyboard0 = animation0.ToStoryboard();
				storyboard0.Begin();
				storyboard0.SkipToFill();
			}
			else
			{
				await animation0.ToStoryboard().RunAsync();
			}
			var beforeValue = translate.Y;

			// Set a new local value
			translate.Y = 312.0;
			var afterValue = translate.Y;

			Assert.AreEqual(100.0, beforeValue, "before: Should be animated to 100");
			Assert.AreEqual(312.0, afterValue, "after: Should be set to 312");
		}

		[TestMethod]
		public async Task When_Default_Duration_Is_One_Second()
		{
			// WinUI: DoubleAnimation without explicit Duration defaults to 1 second (NULL_DURATION_DEFAULT).
			var translate = new TranslateTransform();
			var border = new Border
			{
				Background = new SolidColorBrush(Colors.Pink),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			// DoubleAnimation with no Duration property set
			var animation = new DoubleAnimation
			{
				From = 0,
				To = 100,
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.Y));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(500));
			Assert.AreEqual(50.0, translate.Y, 0.01, "Half of the default duration");

			storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
			Assert.AreEqual(100.0, translate.Y, 0.01, "Fill value should be 100");
			Assert.AreEqual(1000, storyboard.GetCurrentTime().TotalMilliseconds, 1);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_FillBehavior_Stop_ClearsValue()
		{
			var translate = new TranslateTransform();
			var border = new Border
			{
				Background = new SolidColorBrush(Colors.Pink),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			translate.Y = 20.0;

			var animation = new DoubleAnimation
			{
				To = 100,
				Duration = new Duration(TimeSpan.FromMilliseconds(200)),
				FillBehavior = FillBehavior.Stop,
			}.BindTo(translate, nameof(translate.Y));

			bool completed = false;
			var storyboard = animation.ToStoryboard();
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

			// After FillBehavior.Stop animation completes, the animated value is cleared
			// and the property should return to its local value (20).
			Assert.AreEqual(20.0, translate.Y, "After FillBehavior.Stop, property should return to local value");
		}

		[TestMethod]
		public async Task When_AutoReverse_GoesForwardAndBack()
		{
			var translate = new TranslateTransform();
			var border = new Border
			{
				Background = new SolidColorBrush(Colors.Pink),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			var animation = new DoubleAnimation
			{
				From = 0,
				To = 100,
				Duration = new Duration(TimeSpan.FromMilliseconds(500)),
				AutoReverse = true,
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.Y));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(200));
			Assert.AreEqual(40.0, translate.Y, 0.01, "200 ms into the way there");

			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(600));
			Assert.AreEqual(80.0, translate.Y, 0.01, "100 ms into the way back");

			// After the full 1-second cycle (500ms forward + 500ms backward) with HoldEnd, the fill value
			// should be the FROM value (0) because the reversed animation ends at the starting point.
			storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
			Assert.AreEqual(0.0, translate.Y, 0.01, "After AutoReverse fill");
			Assert.AreEqual(1000, storyboard.GetCurrentTime().TotalMilliseconds, 1);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_BeginTime_DelaysStart()
		{
			var translate = new TranslateTransform();
			var border = new Border
			{
				Background = new SolidColorBrush(Colors.Pink),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			var animation = new DoubleAnimation
			{
				From = 0,
				To = 100,
				Duration = new Duration(TimeSpan.FromMilliseconds(500)),
				BeginTime = TimeSpan.FromMilliseconds(300),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.Y));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(200));
			Assert.AreEqual(0.0, translate.Y, 0.01, "Before BeginTime, value should still be at base");

			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(550));
			Assert.AreEqual(50.0, translate.Y, 0.01, "250 ms after BeginTime");

			storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
			Assert.AreEqual(100.0, translate.Y, 0.01, "After the animation");
			Assert.AreEqual(800, storyboard.GetCurrentTime().TotalMilliseconds, 1);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_By_AnimatesRelativeToCurrentValue()
		{
			var translate = new TranslateTransform();
			var border = new Border
			{
				Background = new SolidColorBrush(Colors.Pink),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			translate.Y = 30.0;
			await WindowHelper.WaitForIdle();

			// By = 70 means animate from current value (30) by 70 → to 100
			var animation = new DoubleAnimation
			{
				By = 70,
				Duration = new Duration(TimeSpan.FromMilliseconds(500)),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.Y));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(250));
			Assert.AreEqual(65.0, translate.Y, 0.01, "Halfway from 30 to 100");

			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(500));
			Assert.AreEqual(100.0, translate.Y, 0.01, "By animation should animate to From+By = 30+70 = 100");

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_Stop_While_Filling_ClearsValue()
		{
			var translate = new TranslateTransform();
			var border = new Border
			{
				Background = new SolidColorBrush(Colors.Pink),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			translate.Y = 20.0;

			var animation = new DoubleAnimation
			{
				To = 100,
				Duration = new Duration(TimeSpan.FromMilliseconds(200)),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.Y));

			var storyboard = animation.ToStoryboard();
			bool completed = false;
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

			// Animation is now filling at 100
			Assert.AreEqual(100.0, translate.Y, 0.01, $"Fill value should be 100, was {translate.Y}");

			// Stop the storyboard - should clear the animated value and return to local
			storyboard.Stop();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(20.0, translate.Y, 0.01,
				$"After Stop, property should return to local value (20), was {translate.Y}");
		}

		[TestMethod]
		public async Task When_RepeatBehavior_Count_CompletesAtExpectedTime()
		{
			var translate = new TranslateTransform();
			var border = new Border
			{
				Background = new SolidColorBrush(Colors.Pink),
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			var animation = new DoubleAnimation
			{
				From = 0,
				To = 100,
				Duration = new Duration(TimeSpan.FromMilliseconds(200)),
				RepeatBehavior = new RepeatBehavior(3),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.Y));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			// The middle of each iteration
			foreach (var time in new[] { 100, 300, 500 })
			{
				storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(time));
				Assert.AreEqual(50.0, translate.Y, 0.01, $"At {time} ms");
			}

			// After 3 repetitions with HoldEnd, the value should be at To (100).
			// The total duration should be 3 * 200ms = 600ms
			storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
			Assert.AreEqual(100.0, translate.Y, 0.01, "After 3 repetitions");
			Assert.AreEqual(600, storyboard.GetCurrentTime().TotalMilliseconds, 1);

			storyboard.Stop();
		}

		private static double GetTranslateY(TranslateTransform translate, bool isStillAnimating = false) =>
			translate.Y;

		/// <summary>Waits until an increasing animation starts over the given number of times.</summary>
		private static async Task WaitForLoops(Func<double> getValue, int count)
		{
			var previous = getValue();
			await AnimationTestHelper.WaitForFrame(
				() =>
				{
					var current = getValue();
					if (current < previous)
					{
						count--;
					}

					previous = current;
					return count <= 0;
				},
				"the animation should keep starting over");
		}
	}
}
