using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Extensions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation
{
	/// <summary>
	/// Tests ported from WinUI DoubleAnimationTests.cpp (FillBehaviorWUC, EasingFunctionsWUC,
	/// From/To/By precedence, Duration edge cases, AutoReverse+RepeatBehavior).
	/// </summary>
	[TestClass]
	[RunsOnUIThread]
	public class Given_DoubleAnimation_Parity
	{
		private static void AssertXAt(Storyboard storyboard, TranslateTransform translate, double milliseconds, double expected)
		{
			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds));
			Assert.AreEqual(expected, translate.X, 0.01, $"X at {milliseconds} ms");
		}

		#region FillBehavior (ported from DoubleAnimationTests::FillBehaviorWUC)

		[TestMethod]
		public async Task When_FillBehavior_HoldEnd_Holds_Value()
		{
			// WinUI: FillBehavior::HoldEnd keeps the To value after the animation completes.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			translate.X = 0;

			var animation = new DoubleAnimation
			{
				From = 0,
				To = 100,
				Duration = new Duration(TimeSpan.FromMilliseconds(300)),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			bool completed = false;
			var storyboard = animation.ToStoryboard();
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");
			await AnimationTestHelper.WaitForFrames();

			Assert.AreEqual(100.0, translate.X, 0.01,
				$"HoldEnd should maintain To value (100) after completion, was {translate.X}");
		}

		[TestMethod]
		public async Task When_FillBehavior_Stop_Returns_To_Base()
		{
			// WinUI: FillBehavior::Stop reverts to the local value after the animation completes.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			// Set local value first — animation should revert to this.
			translate.X = 25;

			var animation = new DoubleAnimation
			{
				From = 0,
				To = 100,
				Duration = new Duration(TimeSpan.FromMilliseconds(300)),
				FillBehavior = FillBehavior.Stop,
			}.BindTo(translate, nameof(translate.X));

			bool completed = false;
			var storyboard = animation.ToStoryboard();
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

			Assert.AreEqual(25.0, translate.X, 0.01,
				$"FillBehavior.Stop should revert to local value (25), was {translate.X}");
		}

		[TestMethod]
		public async Task When_FillBehavior_HoldEnd_Then_Stop_And_SetLocal()
		{
			// WinUI: After HoldEnd fills at 100, calling Stop clears the animated value,
			// then setting a local value should read that local value.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			translate.X = 0;

			var animation = new DoubleAnimation
			{
				From = 0,
				To = 100,
				Duration = new Duration(TimeSpan.FromMilliseconds(300)),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			bool completed = false;
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

			// Animation is filling at 100
			Assert.AreEqual(100.0, translate.X, 0.01,
				$"Fill value should be 100, was {translate.X}");

			// Stop the storyboard — clears the animated value
			storyboard.Stop();
			await WindowHelper.WaitForIdle();

			// Set a new local value
			translate.X = 42;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(42.0, translate.X, 0.01,
				$"After Stop + set local, value should be 42, was {translate.X}");
		}

		[TestMethod]
		public async Task When_FillBehavior_Stop_With_AutoReverse()
		{
			// WinUI: AutoReverse + FillBehavior.Stop → after the full forward+reverse cycle,
			// the animated value is cleared and the property returns to the local value.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			translate.X = 15;

			var animation = new DoubleAnimation
			{
				From = 0,
				To = 100,
				Duration = new Duration(TimeSpan.FromMilliseconds(300)),
				AutoReverse = true,
				FillBehavior = FillBehavior.Stop,
			}.BindTo(translate, nameof(translate.X));

			bool completed = false;
			var storyboard = animation.ToStoryboard();
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

			Assert.AreEqual(15.0, translate.X, 0.01,
				$"AutoReverse + FillBehavior.Stop should return to local value (15), was {translate.X}");
		}

		#endregion

		#region Easing functions (ported from DoubleAnimationTests::EasingFunctionsWUC)

		[TestMethod]
		public async Task When_CircleEase_Applied()
		{
			// WinUI: CircleEase applied to a DoubleAnimation.
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				EasingFunction = new CircleEase { EasingMode = EasingMode.EaseOut },
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 250, 86.603);
			AssertXAt(storyboard, translate, 500, 100);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_CubicEase_EaseIn_SlowStart()
		{
			// WinUI: CubicEase EaseIn starts slow — at 30% time, value should be 0.3^3 = 2.7% of range.
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				Duration = new Duration(TimeSpan.FromMilliseconds(1000)),
				EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 300, 2.7);
			AssertXAt(storyboard, translate, 1000, 100);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_ExponentialEase_Applied()
		{
			// WinUI: ExponentialEase with custom Exponent.
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				EasingFunction = new ExponentialEase
				{
					Exponent = 4,
					EasingMode = EasingMode.EaseOut,
				},
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 250, 88.080);
			AssertXAt(storyboard, translate, 500, 100);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_ElasticEase_Completes()
		{
			// WinUI: ElasticEase EaseOut with Oscillations=3, Springiness=3.
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				Duration = new Duration(TimeSpan.FromMilliseconds(800)),
				EasingFunction = new ElasticEase
				{
					EasingMode = EasingMode.EaseOut,
					Oscillations = 3,
					Springiness = 3,
				},
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			bool completed = false;
			var storyboard = animation.ToStoryboard();
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			storyboard.Pause();

			// It overshoots on the way.
			AssertXAt(storyboard, translate, 400, 112.900);

			storyboard.Resume();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");
			Assert.AreEqual(100.0, translate.X, 0.01, "Final value");
		}

		[TestMethod]
		public async Task When_BounceEase_Completes()
		{
			// WinUI: BounceEase EaseOut, Bounces=3, Bounciness=2.
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				Duration = new Duration(TimeSpan.FromMilliseconds(800)),
				EasingFunction = new BounceEase
				{
					EasingMode = EasingMode.EaseOut,
					Bounces = 3,
					Bounciness = 2,
				},
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			bool completed = false;
			var storyboard = animation.ToStoryboard();
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 400, 53.125);

			storyboard.Resume();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");
			Assert.AreEqual(100.0, translate.X, 0.01, "Final value");
		}

		[TestMethod]
		public async Task When_BackEase_Completes()
		{
			// WinUI: BackEase EaseOut with Amplitude=1.
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				EasingFunction = new BackEase
				{
					EasingMode = EasingMode.EaseOut,
					Amplitude = 1,
				},
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			bool completed = false;
			var storyboard = animation.ToStoryboard();
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			storyboard.Pause();

			// It overshoots on the way.
			AssertXAt(storyboard, translate, 250, 137.5);

			storyboard.Resume();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");
			Assert.AreEqual(100.0, translate.X, 0.01, "Final value");
		}

		[TestMethod]
		public async Task When_PowerEase_Applied()
		{
			// WinUI: PowerEase with Power=4.
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				EasingFunction = new PowerEase
				{
					EasingMode = EasingMode.EaseOut,
					Power = 4,
				},
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 250, 93.75);
			AssertXAt(storyboard, translate, 500, 100);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_QuinticEase_Applied()
		{
			// WinUI: QuinticEase.
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				EasingFunction = new QuinticEase
				{
					EasingMode = EasingMode.EaseOut,
				},
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 250, 96.875);
			AssertXAt(storyboard, translate, 500, 100);

			storyboard.Stop();
		}

		#endregion

		#region KeyFrame easing (ported from DoubleAnimationTests::EasingFunctionsWUC)

		[TestMethod]
		public async Task When_EasingKeyFrame_ExponentialEase()
		{
			// WinUI: EasingDoubleKeyFrame at 200ms with ExponentialEase Exponent=1.25 EaseIn.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			var keyFrameAnimation = new DoubleAnimationUsingKeyFrames
			{
				Duration = new Duration(TimeSpan.FromMilliseconds(500)),
				FillBehavior = FillBehavior.HoldEnd,
			};
			Storyboard.SetTarget(keyFrameAnimation, translate);
			Storyboard.SetTargetProperty(keyFrameAnimation, nameof(translate.X));

			keyFrameAnimation.KeyFrames.Add(new EasingDoubleKeyFrame
			{
				KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
				Value = 100,
				EasingFunction = new ExponentialEase
				{
					Exponent = 1.25,
					EasingMode = EasingMode.EaseIn,
				},
			});

			var storyboard = new Storyboard();
			storyboard.Children.Add(keyFrameAnimation);
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 100, 34.865);

			// The value holds from the last keyframe (100) to the end.
			AssertXAt(storyboard, translate, 300, 100);
			AssertXAt(storyboard, translate, 500, 100);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_EasingKeyFrame_CubicEase()
		{
			// WinUI: Second keyframe at 400ms with CubicEase (default EaseOut).
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			var keyFrameAnimation = new DoubleAnimationUsingKeyFrames
			{
				Duration = new Duration(TimeSpan.FromMilliseconds(500)),
				FillBehavior = FillBehavior.HoldEnd,
			};
			Storyboard.SetTarget(keyFrameAnimation, translate);
			Storyboard.SetTargetProperty(keyFrameAnimation, nameof(translate.X));

			keyFrameAnimation.KeyFrames.Add(new EasingDoubleKeyFrame
			{
				KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400)),
				Value = 50,
				EasingFunction = new CubicEase(),
			});

			var storyboard = new Storyboard();
			storyboard.Children.Add(keyFrameAnimation);
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 200, 43.75);
			AssertXAt(storyboard, translate, 500, 50);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_EasingKeyFrame_SineEaseInOut()
		{
			// WinUI: Third keyframe at 600ms with SineEase EaseInOut.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			var keyFrameAnimation = new DoubleAnimationUsingKeyFrames
			{
				Duration = new Duration(TimeSpan.FromMilliseconds(700)),
				FillBehavior = FillBehavior.HoldEnd,
			};
			Storyboard.SetTarget(keyFrameAnimation, translate);
			Storyboard.SetTargetProperty(keyFrameAnimation, nameof(translate.X));

			keyFrameAnimation.KeyFrames.Add(new EasingDoubleKeyFrame
			{
				KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(600)),
				Value = 150,
				EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
			});

			var storyboard = new Storyboard();
			storyboard.Children.Add(keyFrameAnimation);
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 150, 21.967);
			AssertXAt(storyboard, translate, 300, 75);
			AssertXAt(storyboard, translate, 700, 150);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_Multiple_EasingKeyFrames()
		{
			// WinUI: 3 easing keyframes in one animation — ExponentialEase, CubicEase, ElasticEase.
			// Matches the EasingFunctionsWUC test structure with 3 keyframes.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			var keyFrameAnimation = new DoubleAnimationUsingKeyFrames
			{
				Duration = new Duration(TimeSpan.FromMilliseconds(900)),
				FillBehavior = FillBehavior.HoldEnd,
			};
			Storyboard.SetTarget(keyFrameAnimation, translate);
			Storyboard.SetTargetProperty(keyFrameAnimation, nameof(translate.X));

			// KF1: ExponentialEase Exponent=1.25 EaseIn → 100
			keyFrameAnimation.KeyFrames.Add(new EasingDoubleKeyFrame
			{
				KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
				Value = 100,
				EasingFunction = new ExponentialEase
				{
					Exponent = 1.25,
					EasingMode = EasingMode.EaseIn,
				},
			});

			// KF2: CubicEase (default EaseOut) → 50
			keyFrameAnimation.KeyFrames.Add(new EasingDoubleKeyFrame
			{
				KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(600)),
				Value = 50,
				EasingFunction = new CubicEase(),
			});

			// KF3: ElasticEase EaseInOut, Oscillations=2, Springiness=0.7 → 150
			keyFrameAnimation.KeyFrames.Add(new EasingDoubleKeyFrame
			{
				KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900)),
				Value = 150,
				EasingFunction = new ElasticEase
				{
					EasingMode = EasingMode.EaseInOut,
					Oscillations = 2,
					Springiness = 0.7,
				},
			});

			var storyboard = new Storyboard();
			storyboard.Children.Add(keyFrameAnimation);
			storyboard.Begin();
			storyboard.Pause();

			// The middle of each segment
			AssertXAt(storyboard, translate, 150, 34.865);
			AssertXAt(storyboard, translate, 450, 56.25);
			AssertXAt(storyboard, translate, 750, 100);
			AssertXAt(storyboard, translate, 900, 150);

			storyboard.Stop();
		}

		#endregion

		#region From/To/By precedence

		[TestMethod]
		public async Task When_Both_To_And_By_Set_To_Wins()
		{
			// WinUI: When both To and By are set, To takes priority and By is ignored.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			translate.X = 0;

			var animation = new DoubleAnimation
			{
				From = 0,
				To = 80,
				By = 200, // Should be ignored because To is set
				Duration = new Duration(TimeSpan.FromMilliseconds(300)),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 150, 40);
			AssertXAt(storyboard, translate, 300, 80);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_From_And_By_No_To()
		{
			// WinUI: From=20, By=30 → animates from 20 to (20+30)=50.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			var animation = new DoubleAnimation
			{
				From = 20,
				By = 30,
				Duration = new Duration(TimeSpan.FromMilliseconds(300)),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			AssertXAt(storyboard, translate, 150, 35);
			AssertXAt(storyboard, translate, 300, 50);

			storyboard.Stop();
		}

		#endregion

		#region Duration edge cases

		[TestMethod]
		public async Task When_ZeroDuration_Jumps_To_Value()
		{
			// WinUI: Duration=0 causes an instant jump to the To value.
			var translate = new TranslateTransform();
			var border = new Border
			{
				Width = 50,
				Height = 50,
				RenderTransform = translate,
			};
			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			translate.X = 0;

			var animation = new DoubleAnimation
			{
				From = 0,
				To = 100,
				Duration = new Duration(TimeSpan.Zero),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			bool completed = false;
			var storyboard = animation.ToStoryboard();
			storyboard.Completed += (s, e) => completed = true;
			storyboard.Begin();
			await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

			Assert.AreEqual(100.0, translate.X, 0.01,
				$"Zero-duration animation should jump to To value (100), was {translate.X}");
		}

		#endregion

		#region AutoReverse + RepeatBehavior combinations

		[TestMethod]
		public async Task When_AutoReverse_With_RepeatCount2()
		{
			// WinUI: RepeatBehavior.Count=2 with AutoReverse means 2 complete cycles.
			// Each cycle = forward + reverse, so with HoldEnd the fill value is the From value (0).
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				AutoReverse = true,
				RepeatBehavior = new RepeatBehavior(2),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			// Forward and reverse of both cycles
			AssertXAt(storyboard, translate, 50, 25);
			AssertXAt(storyboard, translate, 250, 75);
			AssertXAt(storyboard, translate, 450, 25);
			AssertXAt(storyboard, translate, 650, 75);

			// 2 complete forward+reverse cycles = 2 * (200ms + 200ms) = 800ms total
			AssertXAt(storyboard, translate, 10_000, 0);
			Assert.AreEqual(800, storyboard.GetCurrentTime().TotalMilliseconds, 1);

			storyboard.Stop();
		}

		[TestMethod]
		public async Task When_AutoReverse_With_RepeatCount3_Odd()
		{
			// WinUI: RepeatBehavior.Count=3 with AutoReverse.
			// RepeatBehavior.Count counts full iterations where each iteration = forward+reverse
			// when AutoReverse=true. So 3 iterations = 3 * (forward+reverse) and always ends at From (0).
			var translate = new TranslateTransform();
			var border = new Border
			{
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
				AutoReverse = true,
				RepeatBehavior = new RepeatBehavior(3),
				FillBehavior = FillBehavior.HoldEnd,
			}.BindTo(translate, nameof(translate.X));

			var storyboard = animation.ToStoryboard();
			storyboard.Begin();
			storyboard.Pause();

			// Forward and reverse of the third iteration
			AssertXAt(storyboard, translate, 850, 25);
			AssertXAt(storyboard, translate, 1050, 75);

			// 3 iterations with AutoReverse: 3 * (200ms forward + 200ms reverse) = 1200ms.
			// Each iteration includes forward+reverse, so the animation always ends at From (0)
			AssertXAt(storyboard, translate, 10_000, 0);
			Assert.AreEqual(1200, storyboard.GetCurrentTime().TotalMilliseconds, 1);

			storyboard.Stop();
		}

		#endregion
	}
}
