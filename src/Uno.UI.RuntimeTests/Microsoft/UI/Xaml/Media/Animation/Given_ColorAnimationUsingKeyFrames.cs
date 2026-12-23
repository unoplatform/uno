using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Microsoft.UI;
using Windows.UI;
using Microsoft.UI.Xaml;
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
		public async Task When_ThemeChanged_WithColorBinding()
		{
			var page = new TestPages.ColorAnimationPage { RequestedTheme = ElementTheme.Light };
			WindowHelper.WindowContent = page;
			await WindowHelper.WaitForLoaded(page);
			await WindowHelper.WaitForIdle();

			// The page goes to "State1" on Loaded.
			await AnimationTestHelper.WaitForFrame(() => page.Rect3.Fill is SolidColorBrush { Color: var color } && color == Colors.Green, "the visual state should apply");

			page.RequestedTheme = ElementTheme.Dark;

			await AnimationTestHelper.WaitForFrame(() => ((SolidColorBrush)page.Rect3.Fill).Color == Colors.Blue, "the animated color should follow the theme");
		}

		[TestMethod]
		public async Task When_ThemeChanged_WithBrushBinding_AndColorPath()
		{
			var page = new TestPages.ColorAnimationPage { RequestedTheme = ElementTheme.Light };
			WindowHelper.WindowContent = page;
			await WindowHelper.WaitForLoaded(page);
			await WindowHelper.WaitForIdle();

			// The page goes to "State1" on Loaded.
			await AnimationTestHelper.WaitForFrame(() => page.Rect4.Fill is SolidColorBrush { Color: var color } && color == Colors.Green, "the visual state should apply");

			page.RequestedTheme = ElementTheme.Dark;

			await AnimationTestHelper.WaitForFrame(() => ((SolidColorBrush)page.Rect4.Fill).Color == Colors.Blue, "the animated color should follow the theme");
		}
	}
}
