using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Windows.UI;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_ColorAnimationUsingKeyFrames
	{
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ThemeChanged_WithColorBinding()
		{
			var page = new TestPages.ColorAnimationPage();
			WindowHelper.WindowContent = page;
			await WindowHelper.WaitForLoaded(page);
			await WindowHelper.WaitForIdle();

			// minor delay added, so the "State1" visual-state applied on Page.Loaded have time to complete
			await Task.Delay(1000);

			Assert.AreEqual(Colors.Green, (page.Rect3.Fill as SolidColorBrush).Color);

			using (ThemeHelper.UseDarkTheme())
			{
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(Colors.Blue, (page.Rect3.Fill as SolidColorBrush).Color);
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ThemeChanged_WithBrushBinding_AndColorPath()
		{
			var page = new TestPages.ColorAnimationPage();
			WindowHelper.WindowContent = page;
			await WindowHelper.WaitForLoaded(page);
			await WindowHelper.WaitForIdle();

			// minor delay added, so the "State1" visual-state applied on Page.Loaded have time to complete
			await Task.Delay(1000);

			Assert.AreEqual(Colors.Green, (page.Rect4.Fill as SolidColorBrush).Color);

			using (ThemeHelper.UseDarkTheme())
			{
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(Colors.Blue, (page.Rect4.Fill as SolidColorBrush).Color);
			}
		}

		// The key frame goes from Red to Blue (Light) or Lime (Dark). WinUI ticks the animation again on a theme change
		// (CAnimation::NotifyThemeChangedCore), so the new key frame is applied at the progress the animation has.
		[TestMethod]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_ThemeChanged_While_Animating_Then_Progress_Is_Kept(bool pause)
		{
			var page = new TestPages.ThemedColorAnimationPage();
			Color CurrentColor() => ((SolidColorBrush)page.Part.Fill).Color;

			try
			{
				await UITestHelper.Load(page);

				Assert.IsTrue(VisualStateManager.GoToState(page, "Animated", useTransitions: true));
				await WindowHelper.WaitFor(() => CurrentColor().B >= 20, timeoutMS: 5000, message: "The animation should run.");

				if (pause)
				{
					page.Animation.Pause();
					await WindowHelper.WaitForIdle();
				}

				var before = CurrentColor();
				page.RequestedTheme = ElementTheme.Dark;
				await WindowHelper.WaitFor(() => CurrentColor().G > 0, timeoutMS: 5000, message: "The key frame of the new theme should be applied.");

				var after = CurrentColor();
				Assert.IsTrue(after.B <= 2, $"The key frame of the old theme should be gone: {before} became {after}.");
				Assert.IsTrue(after.G >= before.B - 2 && after.G < 200, $"The progress should be kept: {before} became {after}.");
				if (pause)
				{
					Assert.IsTrue(after.G <= before.B + 5, $"The paused animation should not move on: {before} became {after}.");
				}
			}
			finally
			{
				page.Animation.Stop();
				WindowHelper.WindowContent = null;
			}
		}
	}
}
