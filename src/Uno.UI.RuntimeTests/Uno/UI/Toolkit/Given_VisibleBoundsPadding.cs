using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.Behaviors;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Uno_UI_Extras
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_VisibleBoundsPadding
	{
		[TestMethod]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
#if __SKIA__
		[Ignore("VisibleBoundsPadding is not working correctly on this platform - see https://github.com/unoplatform/uno/issues/7978")]
#endif
		public async Task When_Mask_All()
		{
			using (ScreenHelper.OverrideVisibleBounds(new Thickness(0, 34, 0, 65)))
			{
				var inner = new Border
				{
					Background = new SolidColorBrush(Colors.AliceBlue),
					Child = new Ellipse
					{
						Fill = new SolidColorBrush(Colors.DarkOrange)
					}
				};
				var container = new Grid
				{
					Children =
					{
						inner
					}
				};

				VisibleBoundsPadding.SetPaddingMask(container, VisibleBoundsPadding.PaddingMask.All);

				WindowHelper.WindowContent = container;
				await WindowHelper.WaitForLoaded(inner);

				var visibleBounds = ApplicationView.GetForCurrentView().VisibleBounds;
				var windowBounds =
#if HAS_UNO
					WindowHelper.XamlRoot.Bounds;
#else
					Window.Current.Bounds;
#endif
				RectAssert.AreNotEqual(windowBounds, visibleBounds);

				var containerBounds = container.GetOnScreenBounds();
				var childBounds = inner.GetOnScreenBounds();
				RectAssert.AreEqual(windowBounds, containerBounds);
				RectAssert.AreEqual(visibleBounds, childBounds);
			}
		}

		// VisibleBoundsPadding sizes the padding from its owner's box. A TextBlock's ActualWidth/ActualHeight are only its text's,
		// so it reads the layout's size: a stretched TextBlock gets the padding a Border with the same margin gets.
		[TestMethod]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public async Task When_TextBlock_Owner_Padding_Is_A_Borders()
		{
			async Task<Thickness> PaddingOf(FrameworkElement owner, Func<Thickness> padding)
			{
				using (ScreenHelper.OverrideVisibleBounds(new Thickness(0, 34, 0, 65), skipIfHasNativeUnsafeArea: false))
				{
					VisibleBoundsPadding.SetPaddingMask(owner, VisibleBoundsPadding.PaddingMask.All);
					WindowHelper.WindowContent = new Grid { Children = { owner } };
					await WindowHelper.WaitForLoaded(owner);
					await WindowHelper.WaitForIdle();
					var result = padding();
					WindowHelper.WindowContent = null;
					await WindowHelper.WaitForIdle();
					return result;
				}
			}

			var margin = new Thickness(0, 10, 0, 10);
			var textBlock = new TextBlock { Text = "Save changes", Margin = margin };
			var border = new Border { Margin = margin, Child = new TextBlock { Text = "Save changes" } };
			var borderPadding = await PaddingOf(border, () => border.Padding);
			var textBlockPadding = await PaddingOf(textBlock, () => textBlock.Padding);

			Assert.IsGreaterThan(0, borderPadding.Bottom, $"The Border gets a bottom padding ({borderPadding}).");
			Assert.AreEqual(borderPadding, textBlockPadding);
		}
	}
}
