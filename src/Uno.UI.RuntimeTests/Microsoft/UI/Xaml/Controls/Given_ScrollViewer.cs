using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using AwesomeAssertions.Execution;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Windows.System;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;
using Uno.Extensions;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.DevTools.Input;

using static Private.Infrastructure.TestServices;
using ScrollContentPresenter = Microsoft.UI.Xaml.Controls.ScrollContentPresenter;
using ScrollViewer = Microsoft.UI.Xaml.Controls.ScrollViewer;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_ScrollViewer
	{
		private ResourceDictionary _testsResources;

		public Style ScrollViewerCrowdedTemplateStyle => _testsResources["ScrollViewerCrowdedTemplateStyle"] as Style;

		[TestInitialize]
		public void Init()
		{
			_testsResources = new TestsResources();
		}

		[TestMethod]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.TvOS)] // tvOS: https://github.com/unoplatform/uno/issues/25151
		[RequiresScaling(1f)] // Asserts exact measure/arrange sizes against the requested ones.
		public async Task When_ScrollViewer_Resized()
		{
			var content = new Border
			{
				HorizontalAlignment = HorizontalAlignment.Stretch,
				VerticalAlignment = VerticalAlignment.Stretch,
				Background = new SolidColorBrush(Colors.Cyan)
			};

			var sut = new ScrollViewer { Content = content };

			var container = new Border { Child = sut };

			WindowHelper.WindowContent = container;

			using var _ = new AssertionScope();

			await CheckForSize(200, 400, "Initial");
			await CheckForSize(250, 450, "Growing 1st time");
			await CheckForSize(225, 425, "Shringking 1st time");
			await CheckForSize(16, 16, "Super-shrinking");
			await CheckForSize(200, 400, "Back Original");

			async Task CheckForSize(int width, int height, string name)
			{
				container.Width = width;
				container.Height = height;

				await WindowHelper.WaitForLoaded(content);

				await WindowHelper.WaitForIdle();

				using var _ = new AssertionScope($"{name} [{width}x{height}]");

#if !WINAPPSDK
				sut.ViewportMeasureSize.Width.Should().Be(width, "ViewportMeasureSize.Width");
				sut.ViewportMeasureSize.Height.Should().Be(height, "ViewportMeasureSize.Height");

				sut.ViewportArrangeSize.Width.Should().Be(width, "ViewportArrangeSize.Width");
				sut.ViewportArrangeSize.Height.Should().Be(height, "ViewportArrangeSize.Height");
#endif

				sut.ExtentWidth.Should().Be(width, "Extent");
				sut.ExtentHeight.Should().Be(height, "Extent");

				sut.ActualWidth.Should().Be(width, "ScrollViewer ActualWidth");
				sut.ActualHeight.Should().Be(height, "ScrollViewer ActualHeight");
				sut.RenderSize.Width.Should().Be(width, "ScrollViewer RenderSize.Width");
				sut.RenderSize.Height.Should().Be(height, "ScrollViewer RenderSize.Height");

				content.ActualWidth.Should().Be(width, "content ActualWidth");
				content.ActualHeight.Should().Be(height, "content ActualHeight");
				content.RenderSize.Width.Should().Be(width, "content RenderSize.Width");
				content.RenderSize.Height.Should().Be(height, "content RenderSize.Height");
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[RequiresScaling(1f)] // Compares the viewport against an exact pixel width.
		public async Task When_Presenter_Doesnt_Take_Up_All_Space()
		{
			const int ContentWidth = 700;
			var content = new Ellipse
			{
				Width = ContentWidth,
				VerticalAlignment = VerticalAlignment.Stretch,
				Fill = new SolidColorBrush(Colors.Tomato)
			};
			const double ScrollViewerWidth = 300;
			var SUT = new ScrollViewer
			{
				Style = ScrollViewerCrowdedTemplateStyle,
				Width = ScrollViewerWidth,
				Height = 200,
				Content = content
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForLoaded(content);

			const double ButtonWidth = 29;
			const double PresenterActualWidth = ScrollViewerWidth - 2 * ButtonWidth;
			await WindowHelper.WaitForEqual(ScrollViewerWidth, () => SUT.ActualWidth);
			Assert.AreEqual(PresenterActualWidth, SUT.ViewportWidth);
			Assert.AreEqual(ContentWidth, SUT.ExtentWidth);
			Assert.AreEqual(ContentWidth - PresenterActualWidth, SUT.ScrollableWidth);
			;
		}

		[TestMethod]
		[DataRow(175, 175, 26, 26)]
		// [DataRow(1, 0, 2, 2)] // https://github.com/unoplatform/uno/issues/13907
		[DataRow(1, 150, 2, 22)]
		[DataRow(16, 17, 2, 3)]
		[DataRow(123, 456, 18, 68)]
		[DataRow(96, 97, 14, 15)]
		[DataRow(393, 277, 59, 42)]
		// KeyboardHelper is a no-op on WinAppSDK.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ArrowKeys_Pressed(int width, int height, int horizontalDelta, int verticalDelta)
		{
			var border = new Border
			{
				Width = width,
				Height = height,
				Child = new ScrollViewer
				{
					VerticalScrollMode = ScrollMode.Enabled,
					HorizontalScrollMode = ScrollMode.Enabled,
					HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
					Content = new Border
					{
						// anything large enough to make it scrollable
						Width = 2000,
						Height = 2000,
						Child = new ItemsControl() // any focusable element
					}
				}
			};

			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			border.FindVisualChildByType<ItemsControl>().Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			var SUT = border.FindVisualChildByType<ScrollViewer>();

			await KeyboardHelper.Down();
			await WindowHelper.WaitForIdle();
			await KeyboardHelper.Down();
			await WindowHelper.WaitForIdle();
			await KeyboardHelper.Right();
			await WindowHelper.WaitForIdle();
			await KeyboardHelper.Right();
			await WindowHelper.WaitForIdle();

			// Horizontal and vertical scrolling amounts should be independent, and each depend on the corresponding ActualSize dimension
			await WaitForOffsets(SUT, horizontalDelta * 2, verticalDelta * 2);

			await KeyboardHelper.Up();
			await WindowHelper.WaitForIdle();
			await KeyboardHelper.Left();
			await WindowHelper.WaitForIdle();

			await WaitForOffsets(SUT, horizontalDelta, verticalDelta);
		}

		// Keyboard scrolling is animated, like DirectManipulation does on WinUI.
		private static async Task WaitForOffsets(ScrollViewer sut, double horizontalOffset, double verticalOffset)
		{
			await UITestHelper.WaitFor(
				() => Math.Abs(sut.VerticalOffset - verticalOffset) <= 1 && Math.Abs(sut.HorizontalOffset - horizontalOffset) <= 1,
				timeoutMS: 3000,
				message: $"Expected offsets ({horizontalOffset}, {verticalOffset}).");
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Key_Press_Cannot_Scroll()
		{
			var navigationView = new NavigationView
			{
				Width = 200,
				Height = 400,
				IsPaneOpen = true,
				PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
			};

			var firstItem = new NavigationViewItem
			{
				Content = "First Item",
			};
			var secondItem = new NavigationViewItem
			{
				Content = "Second Item",
			};
			navigationView.MenuItems.Add(firstItem);
			navigationView.MenuItems.Add(secondItem);

			TestServices.WindowHelper.WindowContent = navigationView;
			await TestServices.WindowHelper.WaitForLoaded(navigationView);

			firstItem.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();

			await TestServices.KeyboardHelper.Down(firstItem);

			await TestServices.WindowHelper.WaitForIdle();

			var focused = FocusManager.GetFocusedElement(navigationView.XamlRoot);
			Assert.AreEqual(secondItem, focused);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Key_Press_Can_Scroll()
		{
			var navigationView = new NavigationView
			{
				Width = 200,
				Height = 400,
				IsPaneOpen = true,
				PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
			};

			var firstItem = new NavigationViewItem
			{
				Content = "First Item",
			};
			var secondItem = new NavigationViewItem
			{
				Content = "Second Item",
			};
			navigationView.MenuItems.Add(firstItem);
			navigationView.MenuItems.Add(secondItem);

			for (int i = 0; i < 100; i++)
			{
				navigationView.MenuItems.Add(new NavigationViewItem() { Content = $"Item {i + 3}" });
			}

			TestServices.WindowHelper.WindowContent = navigationView;
			await TestServices.WindowHelper.WaitForLoaded(navigationView);

			var scrollViewer = VisualTreeUtils.FindVisualParentByType<ScrollViewer>(secondItem);
			Assert.IsNotNull(scrollViewer, "ScrollViewer should be present in the NavigationView");

			Assert.AreEqual(0, scrollViewer.VerticalOffset);

			firstItem.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();

			await TestServices.KeyboardHelper.Down(firstItem);

			await TestServices.WindowHelper.WaitForIdle();

			var focused = FocusManager.GetFocusedElement(navigationView.XamlRoot);
			Assert.AreEqual(secondItem, focused);

			Assert.IsLessThanOrEqualTo(0d, scrollViewer.VerticalOffset, "ScrollViewer should not have scrolled down when focusing the second item");
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Key_Press_Must_Scroll()
		{
			var navigationView = new NavigationView
			{
				Width = 200,
				Height = 400,
				IsPaneOpen = true,
				PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
			};

			var firstItem = new NavigationViewItem
			{
				Content = "First Item",
			};
			var secondItem = new NavigationViewItem
			{
				Content = "Second Item",
			};
			navigationView.MenuItems.Add(firstItem);
			navigationView.MenuItems.Add(secondItem);

			for (int i = 0; i < 100; i++)
			{
				navigationView.MenuItems.Add(new NavigationViewItem() { Content = $"Item {i + 3}" });
			}

			TestServices.WindowHelper.WindowContent = navigationView;
			await TestServices.WindowHelper.WaitForLoaded(navigationView);

			var scrollViewer = VisualTreeUtils.FindVisualParentByType<ScrollViewer>(secondItem);
			Assert.IsNotNull(scrollViewer, "ScrollViewer should be present in the NavigationView");

			Assert.AreEqual(0, scrollViewer.VerticalOffset);

			firstItem.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();

			for (int i = 0; i < 20; i++)
			{
				await TestServices.KeyboardHelper.Down(firstItem);
			}

			await TestServices.WindowHelper.WaitForIdle();

			var item21 = navigationView.MenuItems.OfType<NavigationViewItem>().ElementAt(20);
			var focused = FocusManager.GetFocusedElement(navigationView.XamlRoot);
			Assert.AreEqual(item21, focused);

			Assert.IsGreaterThan(0d, scrollViewer.VerticalOffset, "ScrollViewer should have scrolled down when focusing the 21st item.");
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_ScrollViewer_Pressed()
		{
			var border = new Border
			{
				Width = 175,
				Height = 175,
				Child = new ScrollViewer
				{
					VerticalScrollMode = ScrollMode.Enabled,
					HorizontalScrollMode = ScrollMode.Enabled,
					HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
					Content = new Border
					{
						// anything large enough to make it scrollable
						Width = 2000,
						Height = 2000,
						Child = new ItemsControl() // any focusable element
					}
				}
			};

			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.MoveTo(border.GetAbsoluteBounds().GetCenter());
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(border.FindVisualChildByType<ItemsControl>(), FocusManager.GetFocusedElement(border.XamlRoot));
		}

		[TestMethod]
		// WinAppSDK: KeyboardHelper is a no-op there.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[RequiresScaling(1f)] // Page size derives from the viewport, which is not a whole number at other scales.
		public async Task When_Home_End_PageDown_PageUp()
		{
			var border = new Border
			{
				Width = 175,
				Height = 175,
				Child = new ScrollViewer
				{
					VerticalScrollMode = ScrollMode.Enabled,
					HorizontalScrollMode = ScrollMode.Enabled,
					HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
					Content = new Border
					{
						// anything large enough to make it scrollable
						Width = 2000,
						Height = 2000,
						Child = new ItemsControl() // any focusable element
					}
				}
			};

			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			border.FindVisualChildByType<ItemsControl>().Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			var SUT = border.FindVisualChildByType<ScrollViewer>();

			await KeyboardHelper.PageDown();
			await WindowHelper.WaitForIdle();
			await WaitForOffsets(SUT, 0, 175);

			await KeyboardHelper.PageDown();
			await WindowHelper.WaitForIdle();
			await WaitForOffsets(SUT, 0, 350);

			await KeyboardHelper.PressKeySequence("$d$_pageup#$u$_pageup");
			await WindowHelper.WaitForIdle();
			await WaitForOffsets(SUT, 0, 175);

			await KeyboardHelper.PressKeySequence("$d$_home#$u$_home");
			await WindowHelper.WaitForIdle();
			await WaitForOffsets(SUT, 0, 0);

			await KeyboardHelper.PressKeySequence("$d$_end#$u$_end");
			await WindowHelper.WaitForIdle();
			await WaitForOffsets(SUT, 0, 1825);
		}

		[TestMethod]
		// WinAppSDK: KeyboardHelper is a no-op there.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Args_Handled_Home_End_PageDown_PageUp()
		{
			var SUT = new ScrollViewer
			{
				VerticalScrollMode = ScrollMode.Enabled,
				HorizontalScrollMode = ScrollMode.Enabled,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
				Content = new Border
				{
					// anything large enough to make it scrollable
					Width = 2000,
					Height = 2000,
					Child = new ItemsControl() // any focusable element
				}
			};

			var keyDownCount = 0;
			SUT.KeyDown += (_, _) => keyDownCount++;

			var border = new Border
			{
				Width = 175,
				Height = 175,
				Child = SUT
			};

			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			border.FindVisualChildByType<ItemsControl>().Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await KeyboardHelper.PressKeySequence("$d$_pageup#$u$_pageup");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, keyDownCount);

			await KeyboardHelper.PageDown();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, keyDownCount);

			await KeyboardHelper.PressKeySequence("$d$_pageup#$u$_pageup");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, keyDownCount);

			await KeyboardHelper.PressKeySequence("$d$_home#$u$_home");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, keyDownCount);

			await KeyboardHelper.PressKeySequence("$d$_end#$u$_end");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, keyDownCount);

			await KeyboardHelper.PressKeySequence("$d$_end#$u$_end");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, keyDownCount);

			await KeyboardHelper.PageDown();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, keyDownCount);

			await KeyboardHelper.PressKeySequence("$d$_home#$u$_home");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, keyDownCount);
		}

		[TestMethod]
		// WinAppSDK: KeyboardHelper is a no-op there.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Args_Handled_ArrowKeys()
		{
			var SUT = new ScrollViewer
			{
				VerticalScrollMode = ScrollMode.Enabled,
				HorizontalScrollMode = ScrollMode.Enabled,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
				Content = new Border
				{
					// anything large enough to make it scrollable
					Width = 2000,
					Height = 2000,
					Child = new ItemsControl() // any focusable element
				}
			};

			var keyDownCount = 0;
			SUT.KeyDown += (_, _) => keyDownCount++;

			var border = new Border
			{
				Width = 175,
				Height = 175,
				Child = SUT
			};

			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);
			await WindowHelper.WaitForIdle();

			border.FindVisualChildByType<ItemsControl>().Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await KeyboardHelper.Left();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, keyDownCount);

			await KeyboardHelper.Up();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, keyDownCount);

			await KeyboardHelper.Down();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, keyDownCount);

			await KeyboardHelper.Up();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, keyDownCount);

			await KeyboardHelper.Right();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, keyDownCount);

			await KeyboardHelper.Left();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, keyDownCount);

			SUT.FindVisualChildByType<ScrollContentPresenter>().SetHorizontalOffset(999999);
			SUT.FindVisualChildByType<ScrollContentPresenter>().SetVerticalOffset(999999);

			await KeyboardHelper.Down();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(3, keyDownCount);

			await KeyboardHelper.Right();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(4, keyDownCount);
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_Scrolled_ViewportSizeLargerThanContent()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive();
			}

			var SUT = new ScrollViewer
			{
				Height = 300,
				Width = 450,
				Content = new StackPanel
				{
					Orientation = Orientation.Horizontal,
					Children =
					{
						new TextBlock
						{
							Text = "Hello, Uno platform!",
							FontSize = 40
						}
					}
				}
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var before = await UITestHelper.ScreenShot(SUT, true);

			SUT.ChangeView(5, null, null);
			await WindowHelper.WaitForIdle();

			var after = await UITestHelper.ScreenShot(SUT, true);

			await ImageAssert.AreEqualAsync(before, after);
		}

#if HAS_UNO
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformSensitive]
		public async Task When_WheelChanged_OnlyHorizontallyScrollable()
		{
			var SUT = new ScrollViewer
			{
				Height = 300,
				Width = 400,
				HorizontalScrollMode = ScrollMode.Enabled,
				VerticalScrollMode = ScrollMode.Disabled,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
				Content = new StackPanel
				{
					Orientation = Orientation.Horizontal,
					Children =
					{
						new TextBlock
						{
							Text = "Hello, Uno platform!",
							FontSize = 40
						}
					}
				}
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var scp = SUT.FindVisualChildByType<ScrollContentPresenter>();
			scp.HorizontalOffset.Should().Be(0);

			mouse.MoveTo(scp.GetAbsoluteBounds().GetCenter());
			mouse.WheelDown();

			await WindowHelper.WaitForIdle();

			scp.HorizontalOffset.Should().Be(0);
			scp.VerticalOffset.Should().Be(0);

			mouse.WheelUp();
			await WindowHelper.WaitForIdle();

			scp.HorizontalOffset.Should().Be(0);
			scp.VerticalOffset.Should().Be(0);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Islands | RuntimeTestPlatforms.Wasm)] // Flaky on Skia WPF Islands and Skia WASM #9080
		[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)] // Same flakiness on the GPU-less WebGPU CI agents #9080
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformSensitive]
		public async Task When_Nested_ScrollViewers_WheelChanged()
		{
			var inner = new ScrollViewer
			{
				Height = 20,
				Content = new Button
				{
					Height = 100,
					Background = new SolidColorBrush(Colors.Green)
				},
			};

			var outer = new ScrollViewer
			{
				Height = 150,
				Content = new StackPanel
				{
					Children =
					{
						new Rectangle
						{
							Fill = new SolidColorBrush(Colors.Red),
							Height = 100,
							Width = 200
						},
						inner,
						new Rectangle
						{
							Fill = new SolidColorBrush(Colors.Blue),
							Height = 100,
							Width = 200
						}
					}
				}
			};

			WindowHelper.WindowContent = outer;

			await WindowHelper.WaitForLoaded(outer);
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.MoveTo(inner.GetAbsoluteBounds().GetCenter());
			mouse.Wheel(-50, steps: 5);

			// Wait for the wheel-driven scroll animation to actually move the inner SV.
			// WaitForIdle(waitForCompositionAnimations: true) can return between the discrete
			// wheel steps' animations (compositor momentarily reports not-animating), so we
			// poll for the converged state instead of relying on a single idle/animation check.
			await WindowHelper.WaitFor(() => inner.VerticalOffset > 0, message: "Inner Vertical Offset is not greater than 0");
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

			Assert.AreEqual(0, outer.VerticalOffset);
			Assert.IsGreaterThan(0d, inner.VerticalOffset, "Inner Vertical Offset is not greater than 0");

			// A notch scrolls 15% of the 20px inner viewport, so it takes many to saturate it before chaining.
			mouse.Wheel(-12000, steps: 40);

			// Poll until the inner SV has scrolled all the way to the bottom. The large wheel
			// delta saturates the inner SV and then chains the remainder to the outer SV; we must
			// wait for that to settle before asserting final offsets (avoids asserting mid-animation).
			await WindowHelper.WaitForEqual(inner.ScrollableHeight, () => inner.VerticalOffset);
			var expectedOffset = outer.ScrollableHeight / 2;
			await WindowHelper.WaitFor(() => outer.VerticalOffset > expectedOffset, message: $"Outer Vertical Offset ({outer.VerticalOffset}) did not exceed outer.ScrollableHeight/2 ({expectedOffset})");
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

			Assert.IsGreaterThan(expectedOffset, outer.VerticalOffset, $"Outer Vertical Offset ({outer.VerticalOffset}) is not greater than outer.ScrollableHeight/2 ({expectedOffset})");
			Assert.AreEqual(inner.ScrollableHeight, inner.VerticalOffset);
		}


		[TestMethod]
		[Ignore("This test is flaky on CI")]
		[PlatformSensitive]
		public async Task When_Nested_WebView_WheelChanged()
		{
			var webview = new WebView2
			{
				Height = 200,
				Background = new SolidColorBrush(Colors.Yellow),
				Source = new Uri("https://www.platform.uno"),
			};

			var outer = new ScrollViewer
			{
				Height = 300,
				Content = new StackPanel
				{
					Children =
					{
						new Rectangle
						{
							Fill = new SolidColorBrush(Colors.Red),
							Height = 400,
							Width = 200
						},
						webview,
						new Rectangle
						{
							Fill = new SolidColorBrush(Colors.Blue),
							Height = 400,
							Width = 200
						}
					}
				}
			};

			WindowHelper.WindowContent = outer;

			await WindowHelper.WaitForLoaded(outer);
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.MoveTo(outer.GetAbsoluteBounds().GetCenter());
			mouse.Wheel(-600, steps: 5);
			await WindowHelper.WaitForIdle();

			// waiting for wheel animation
			await Task.Delay(500);

			Assert.IsGreaterThan(200d, outer.VerticalOffset, "Outer Vertical Offset is not greater than 200");

			mouse.Wheel(-500, steps: 5);
			await WindowHelper.WaitForIdle();

			// waiting for wheel animation
			await Task.Delay(500);

			Assert.IsGreaterThan(outer.ScrollableHeight / 2, outer.VerticalOffset);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		// Both iOS and macOS animation were disabled and will be fixed under uno-private#1788
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.IOS | RuntimeTestPlatforms.MacOS)] // uno-private#1740 changed the way mouse wheel events are processed on iOS and macOS: Not using animations
		[PlatformSensitive]
		public async Task When_LotOfWheelEvents_Then_IgnoreIrrelevant()
		{
			// A free-spinning wheel or a touchpad emits many events in quick succession. Each one must feed the
			// motion already in flight rather than restart it, otherwise the presented displacement alternates
			// between a large first step and a small tail and the scroll visibly judders.

			FrameworkElement content;
			var sut = new ScrollViewer
			{
				Height = 100,
				Width = 100,
				Content = content = new Border
				{
					Height = 2000,
					Background = new SolidColorBrush(Colors.Chartreuse)
				},
			};

			var bounds = await UITestHelper.Load(sut);
			var visual = ElementCompositionPreview.GetElementVisual(content);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.MoveTo(bounds.GetCenter());

			sut.VerticalOffset.Should().Be(0, because: "we have not scrolled yet");

			// Sample the visual position every frame so we see the motion, not the coalesced offset property.
			var positions = new List<double>();
			EventHandler<object> onRendering = (_, __) => positions.Add(-visual.AnchorPoint.Y);
			Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += onRendering;
			try
			{
				for (var i = 0; i < 6; i++)
				{
					mouse.Wheel(-120, steps: 1);
					await Task.Delay(50);
				}

				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			}
			finally
			{
				Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= onRendering;
			}

			sut.VerticalOffset.Should().BeGreaterThan(0, because: "the wheel events must scroll");

			// Monotonic: a restart-per-event model overshoots and settles back, which reads as a stutter.
			for (var i = 1; i < positions.Count; i++)
			{
				positions[i].Should().BeGreaterThanOrEqualTo(
					positions[i - 1] - 0.01,
					because: $"same-direction wheel motion must never reverse (frame {i} of {positions.Count})");
			}

			// The opposite direction must take effect rather than being swallowed by the motion in flight.
			var beforeReverse = sut.VerticalOffset;
			mouse.Wheel(+240, steps: 1);
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

			sut.VerticalOffset.Should().BeLessThan(beforeReverse, because: "the wheel event should scroll in the opposite direction");
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Space_Already_Handled()
		{
			var lv = new ListView
			{
				ItemsSource = "012345"
			};

			var SUT = new ScrollViewer
			{
				Height = 50,
				Content = lv
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var lvi1 = (ListViewItem)lv.ContainerFromIndex(0);
			lvi1.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			// This test is targeted at WASM, but this doesn't simulate a real space (like e.g. puppeteer would),
			// so the test is not really validating much, merely documenting behaviour
			await KeyboardHelper.Space();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, SUT.VerticalOffset);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		[RequiresFullWindow]
#if !__SKIA__
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Pointer_Clicks_Inside_ScrollViewer()
		{
			var ts = new ToggleSwitch();
			var tb = new TextBox { Width = 300 };
			var button = new Button() { Content = "Test" };
			var rect = new Rectangle { Width = 300, Height = 300, Fill = new SolidColorBrush(Colors.Red) };

			var SUT = new ScrollViewer
			{
				Height = 300,
				Content = new StackPanel
				{
					Children =
					{
						tb,
						ts,
						rect,
					}
				}
			};
			var outer = new StackPanel()
			{
				Children =
				{
					SUT,
					button,
				}
			};

			await UITestHelper.Load(outer);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.Press(ts.FindVisualChildByType<TextBlock>().GetAbsoluteBounds().GetCenter());
			mouse.Release();
			await WindowHelper.WaitForIdle();

			// The ScrollViewer should NOT grab focus here.
			Assert.AreEqual(ts, FocusManager.GetFocusedElement(WindowHelper.XamlRoot));

			mouse.Press(rect.GetAbsoluteBounds().GetCenter()); // click somewhere empty inside the ScrollViewer
			mouse.Release();
			await WindowHelper.WaitForIdle();

			// Because the focused element is inside the scrollviewer already, keep the focus there.
			Assert.AreEqual(ts, FocusManager.GetFocusedElement(WindowHelper.XamlRoot));

			button.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			mouse.Press(rect.GetAbsoluteBounds().GetCenter()); // click somewhere empty inside the ScrollViewer
			mouse.Release();
			await WindowHelper.WaitForIdle();

			// The ScrollViewer should grab focus here and set it to the first element.
			Assert.AreEqual(tb, FocusManager.GetFocusedElement(WindowHelper.XamlRoot));

		}
#endif

		[TestMethod]
		public async Task When_ScrollViewer_Centered_With_Margin_Inside_Tall_Rectangle()
		{
			const int ContentHeight = 300;
			const int ContentMargin = 10;
			var content = new Border
			{
				Width = 300,
				Height = ContentHeight,
				Margin = new Thickness(ContentMargin),
				Background = new SolidColorBrush(Colors.DeepPink)
			};
			var SUT = new ScrollViewer
			{
				Background = new SolidColorBrush(Colors.Pink),
				Width = 50,
				Height = double.NaN,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				Content = content
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForLoaded(content);

			const double ScrollViewerHeight = ContentHeight + 2 * ContentMargin;
			await WindowHelper.WaitForEqual(ScrollViewerHeight, () => SUT.ActualHeight);

			Assert.AreEqual(ScrollViewerHeight, SUT.ExtentHeight);
		}

		[TestMethod]
		public async Task When_ScrollViewer_Centered_With_Margin_Inside_Wide_Rectangle()
		{
			const int ContentWidth = 300;
			const int ContentMargin = 10;
			var content = new Border
			{
				Height = 300,
				Width = ContentWidth,
				Margin = new Thickness(ContentMargin),
				Background = new SolidColorBrush(Colors.DeepPink)
			};
			var SUT = new ScrollViewer
			{
				Background = new SolidColorBrush(Colors.Pink),
				Height = 50,
				Width = double.NaN,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				Content = content
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForLoaded(content);

			const double ScrollViewerWidth = ContentWidth + 2 * ContentMargin;
			await WindowHelper.WaitForEqual(ScrollViewerWidth, () => SUT.ActualWidth);

			Assert.AreEqual(ScrollViewerWidth, SUT.ExtentWidth);
		}

		[TestMethod]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Crashes the WinUI test app: https://github.com/unoplatform/uno/issues/27539
		public async Task When_Direct_Content_BringIntoView()
		{
			var scrollViewer = new ScrollViewer()
			{
				Height = 200,
				Width = 200
			};
			var rectangle = new Border()
			{
				Background = new SolidColorBrush(Colors.Red),
				Margin = new Thickness(0, 500, 0, 0),
				Width = 100,
				Height = 100
			};
			scrollViewer.Content = rectangle;
			WindowHelper.WindowContent = scrollViewer;
			await WindowHelper.WaitForLoaded(scrollViewer);
			bool viewChanged = false;
			scrollViewer.ViewChanged += (s, e) =>
			{
				viewChanged = true;
			};

			rectangle.StartBringIntoView(new BringIntoViewOptions() { AnimationDesired = false });

			await WindowHelper.WaitFor(() => viewChanged);

			Assert.AreEqual(400, scrollViewer.VerticalOffset, 5);
		}

		[TestMethod]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Nested_Scroll_BringIntoView()
		{
			var outerScrollViewer = new ScrollViewer()
			{
				Background = new SolidColorBrush(Colors.Yellow),
				Height = 300,
				Width = 200,
				Padding = new Thickness(20, 20, 20, 20)
			};

			var innerScrollViewer = new ScrollViewer()
			{
				Background = new SolidColorBrush(Colors.Blue),
				Height = 200,
				Margin = new Thickness(0, 400, 0, 0),
				Padding = new Thickness(20, 20, 20, 20)
			};

			var item = new Border()
			{
				Background = new SolidColorBrush(Colors.Red),
				Margin = new Thickness(0, 600, 0, 0),
				Width = 100,
				Height = 100
			};

			innerScrollViewer.Content = item;
			outerScrollViewer.Content = innerScrollViewer;
			WindowHelper.WindowContent = outerScrollViewer;
			await WindowHelper.WaitForLoaded(outerScrollViewer);

			bool outerViewChanged = false;

			item.BringIntoViewRequested += (s, e) =>
			{
				Assert.IsFalse(e.AnimationDesired);
				Assert.IsFalse(e.Handled);
				Assert.IsTrue(double.IsNaN(e.HorizontalAlignmentRatio));
				Assert.IsTrue(double.IsNaN(e.VerticalAlignmentRatio));
				Assert.AreEqual(0, e.HorizontalOffset);
				Assert.AreEqual(0, e.VerticalOffset);
				Assert.AreEqual(item, e.OriginalSource);
				Assert.AreEqual(item, e.TargetElement);
				Assert.AreEqual(new Rect(0, 0, 100, 100), e.TargetRect);
			};

			innerScrollViewer.BringIntoViewRequested += (s, e) =>
			{
				Assert.IsFalse(e.AnimationDesired);
				Assert.IsFalse(e.Handled);
				Assert.IsTrue(double.IsNaN(e.HorizontalAlignmentRatio));
				Assert.IsTrue(double.IsNaN(e.VerticalAlignmentRatio));
				Assert.AreEqual(0, e.HorizontalOffset);
				Assert.AreEqual(0, e.VerticalOffset);
#if HAS_UNO // These values differ slightly from ScrollViewer's due to the fact that our implementation is based on the newer ScrollView control
				Assert.AreEqual(item, e.OriginalSource);
				Assert.AreEqual(innerScrollViewer, e.TargetElement);
				Assert.AreEqual(new Rect(0, 60, 100, 100), e.TargetRect);
#endif
			};

			outerScrollViewer.BringIntoViewRequested += (s, e) =>
			{
				Assert.IsFalse(e.AnimationDesired);
				Assert.IsFalse(e.Handled);
				Assert.IsTrue(double.IsNaN(e.HorizontalAlignmentRatio));
				Assert.IsTrue(double.IsNaN(e.VerticalAlignmentRatio));
				Assert.AreEqual(0, e.HorizontalOffset);
				Assert.AreEqual(0, e.VerticalOffset);
#if HAS_UNO // These values differ slightly from ScrollViewer's due to the fact that our implementation is based on the newer ScrollView control
				Assert.AreEqual(item, e.OriginalSource);
				Assert.AreEqual(outerScrollViewer, e.TargetElement);
				Assert.AreEqual(new Rect(20, 160, 100, 100), e.TargetRect);
#endif
			};

			outerScrollViewer.ViewChanged += (s, e) =>
			{
				outerViewChanged = true;
			};

			item.StartBringIntoView(new BringIntoViewOptions() { AnimationDesired = false });

			await WindowHelper.WaitFor(() => outerViewChanged);

			Assert.AreEqual(0, innerScrollViewer.HorizontalOffset);
			Assert.AreEqual(540, innerScrollViewer.VerticalOffset);
			Assert.AreEqual(0, outerScrollViewer.HorizontalOffset);
			Assert.AreEqual(320, outerScrollViewer.VerticalOffset);
		}

		// The inner content is stretched past its desired size, so the inner viewport is taller than that content
		// asks for: the request must still reach the outer ScrollViewer instead of being dropped as out of view.
		[TestMethod]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Nested_Stretched_Content_BringIntoView_Then_Outer_Scrolls()
		{
			var item = new Border
			{
				Background = new SolidColorBrush(Colors.Red),
				Width = 100,
				Height = 40,
				VerticalAlignment = VerticalAlignment.Bottom,
			};
			var innerScrollViewer = new ScrollViewer
			{
				Height = 200,
				Margin = new Thickness(0, 400, 0, 0),
				Content = new Grid { Children = { item } },
			};
			var outerScrollViewer = new ScrollViewer
			{
				Height = 300,
				Width = 200,
				Content = innerScrollViewer,
			};
			try
			{
				WindowHelper.WindowContent = outerScrollViewer;
				await WindowHelper.WaitForLoaded(item);

				item.StartBringIntoView(new BringIntoViewOptions() { AnimationDesired = false });

				await WindowHelper.WaitFor(
					() => Math.Abs(outerScrollViewer.VerticalOffset - 300) < 1,
					message: $"The outer ScrollViewer did not scroll the item into view (offset {outerScrollViewer.VerticalOffset}, expected 300).");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}


		[TestMethod]
		[RunsOnUIThread]
		[RequiresScaling(1f)] // Asserts an exact extent/viewport match, which rounding at other scales breaks.
		public async Task When_NonRound_Content_Height()
		{
			var outerScrollViewer = new ScrollViewer()
			{
				Background = new SolidColorBrush(Colors.Yellow)
			};

			var content = new TextBlock()
			{
				Text = "Hello",
				FontSize = 26.756,
				UseLayoutRounding = false
			};

			outerScrollViewer.Content = content;

			WindowHelper.WindowContent = outerScrollViewer;
			await WindowHelper.WaitForLoaded(outerScrollViewer);
			Assert.AreEqual(outerScrollViewer.ExtentHeight, outerScrollViewer.ViewportHeight, 0.000001);
		}

		[TestMethod]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ChangeView_Offset()
		{
			const double offset = 100;

			var scroll = new ScrollViewer()
			{
				Background = new SolidColorBrush(Colors.Yellow)
			};

			var stackPanel = new StackPanel()
			{
				Orientation = Orientation.Vertical,
				Height = 5000,
			};

			stackPanel.Children.Add(new Border() { Height = 200 });

			var target = new Border()
			{
				Background = new SolidColorBrush(Colors.Lime),
				Height = 50,
			};

			stackPanel.Children.Add(target);

			var scrollChanged = false;
			scroll.ViewChanged += (s, e) =>
			{
				scrollChanged = true;
			};

			scroll.Content = stackPanel;

			try
			{

				var container = new Border() { Child = scroll };

				WindowHelper.WindowContent = container;

				await WindowHelper.WaitForLoaded(scroll);

				_ = scroll.ChangeView(null, offset, null, true);

				await WindowHelper.WaitFor(() => scrollChanged);

				var loc = target.TransformToVisual(scroll).TransformPoint(new Point(0, 0));
				Assert.AreEqual(offset, loc.Y);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(200)]
		[DataRow(10)] // A page is never smaller than a line.
		public async Task When_AutomationPeer_Scroll(double size)
		{
			var sv = new ScrollViewer
			{
				Width = size,
				Height = size,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
				VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
				Content = new Border { Width = 1000, Height = 1000 },
			};

			try
			{
				await UITestHelper.Load(sv);

				var provider = FrameworkElementAutomationPeer.CreatePeerForElement(sv).GetPattern(PatternInterface.Scroll) as IScrollProvider;
				Assert.IsNotNull(provider);

				const double line = 16;
				var page = Math.Max(line, size);

				await ScrollAndAssert(ScrollAmount.SmallIncrement, ScrollAmount.NoAmount, line, 0);
				await ScrollAndAssert(ScrollAmount.NoAmount, ScrollAmount.SmallIncrement, line, line);
				await ScrollAndAssert(ScrollAmount.LargeIncrement, ScrollAmount.LargeIncrement, line + page, line + page);
				await ScrollAndAssert(ScrollAmount.SmallDecrement, ScrollAmount.SmallDecrement, page, page);
				await ScrollAndAssert(ScrollAmount.LargeDecrement, ScrollAmount.LargeDecrement, 0, 0);

				// Offsets are clamped to the scrollable range.
				await ScrollAndAssert(ScrollAmount.LargeDecrement, ScrollAmount.SmallDecrement, 0, 0);

				async Task ScrollAndAssert(ScrollAmount horizontal, ScrollAmount vertical, double expectedHorizontal, double expectedVertical)
				{
					provider.Scroll(horizontal, vertical);
					await WindowHelper.WaitForIdle();

					// WinUI can update the offsets only after the next frame.
					await WindowHelper.WaitForEqual(expectedHorizontal, () => sv.HorizontalOffset);
					await WindowHelper.WaitForEqual(expectedVertical, () => sv.VerticalOffset);
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

#if HAS_UNO // ScrollInDirection and the scroll bar handlers are internal
		[TestMethod]
		[RunsOnUIThread]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		public async Task When_ScrollInDirection(FlowDirection flowDirection)
		{
			var sv = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				FlowDirection = flowDirection,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
				VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
				Content = new Border { Width = 1000, Height = 1000 },
			};

			try
			{
				await UITestHelper.Load(sv);

				sv.ChangeView(300, 300, null, disableAnimation: true);
				await WindowHelper.WaitForIdle();

				var right = flowDirection == FlowDirection.RightToLeft ? -16 : 16;

				await ScrollAndAssert(VirtualKey.Right, 300 + right, 300);
				await ScrollAndAssert(VirtualKey.Left, 300, 300);
				await ScrollAndAssert(VirtualKey.Down, 300, 316);
				await ScrollAndAssert(VirtualKey.Up, 300, 300);
				await ScrollAndAssert(VirtualKey.PageDown, 300, 500);
				await ScrollAndAssert(VirtualKey.PageUp, 300, 300);

				// Home and End scroll horizontally, as in WinUI (ScrollViewer::PageHome and PageEnd).
				await ScrollAndAssert(VirtualKey.End, sv.ScrollableWidth, 300);
				await ScrollAndAssert(VirtualKey.Home, 0, 300);

				async Task ScrollAndAssert(VirtualKey key, double expectedHorizontal, double expectedVertical)
				{
					sv.ScrollInDirection(key, animate: false);
					await WindowHelper.WaitForIdle();
					sv.HorizontalOffset.Should().BeApproximately(expectedHorizontal, 1, $"{key} was pressed");
					sv.VerticalOffset.Should().BeApproximately(expectedVertical, 1, $"{key} was pressed");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ScrollBar_Page_Then_Scrolls_By_Viewport()
		{
			// The padding makes the viewport smaller than the ScrollViewer.
			var sv = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				Padding = new Thickness(0, 30, 0, 30),
				Content = new Border { Width = 100, Height = 1000 },
			};

			try
			{
				await UITestHelper.Load(sv);
				sv.ViewportHeight.Should().BeApproximately(140, 1);

				sv.OnVerticalScrollBarScrolled(sv, new ScrollEventArgs { ScrollEventType = ScrollEventType.LargeIncrement });
				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
				sv.VerticalOffset.Should().BeApproximately(140, 1);

				sv.OnVerticalScrollBarScrolled(sv, new ScrollEventArgs { ScrollEventType = ScrollEventType.LargeDecrement });
				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
				sv.VerticalOffset.Should().BeApproximately(0, 1);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(Windows.System.VirtualKey.PageDown, 175)]
		[DataRow(Windows.System.VirtualKey.Down, 26)]
		[DataRow(Windows.System.VirtualKey.End, 1825)]
		public async Task When_ScrollInDirection_Animated(Windows.System.VirtualKey key, double expectedOffset)
		{
			await RunKeyboardScrollTest(async (sut, viewChanges) =>
			{
				sut.ScrollInDirection(key, animate: true);

				await AssertAnimatedScroll(sut, viewChanges, expectedOffset);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(Windows.System.VirtualKey.PageDown, 0, 175)]
		[DataRow(Windows.System.VirtualKey.Down, 0, 16)]
		[DataRow(Windows.System.VirtualKey.End, 1825, 0)] // PageEnd scrolls horizontally
		public async Task When_ScrollInDirection_Not_Animated(Windows.System.VirtualKey key, double expectedHorizontalOffset, double expectedVerticalOffset)
		{
			await RunKeyboardScrollTest(async (sut, viewChanges) =>
			{
				sut.ScrollInDirection(key, animate: false);

				await AssertInstantScroll(sut, viewChanges, expectedVerticalOffset);
				sut.HorizontalOffset.Should().BeApproximately(expectedHorizontalOffset, 1);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ScrollInDirection_Animated_And_Animations_Disabled()
		{
			await RunKeyboardScrollTest(async (sut, viewChanges) =>
			{
				ScrollViewer.IsAnimationEnabledOverride = false;

				sut.ScrollInDirection(Windows.System.VirtualKey.PageDown, animate: true);

				await AssertInstantScroll(sut, viewChanges, 175);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("ItemsStackPanel", true)]
		[DataRow("StackPanel", false)]
		public async Task When_Selector_ScrollInDirection_Then_Animated_For_Modern_Panels(string panel, bool expectAnimated)
		{
			var sut = new ScrollInDirectionListView
			{
				Width = 200,
				Height = 200,
				ItemsSource = Enumerable.Range(0, 100).ToList(),
				ItemsPanel = (ItemsPanelTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load($"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><{panel} /></ItemsPanelTemplate>"),
			};

			try
			{
				await UITestHelper.Load(sut);
				var scrollViewer = sut.FindFirstDescendant<ScrollViewer>();
				var viewChanges = new List<bool>();
				scrollViewer.ViewChanged += (_, e) => viewChanges.Add(e.IsIntermediate);

				sut.Scroll(Windows.System.VirtualKey.PageDown, animate: true);
				await UITestHelper.WaitFor(() => viewChanges is [.., false], timeoutMS: 3000);

				scrollViewer.VerticalOffset.Should().BeGreaterThan(0);
				viewChanges.Contains(true).Should().Be(expectAnimated);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		private sealed partial class ScrollInDirectionListView : ListView
		{
			public void Scroll(Windows.System.VirtualKey key, bool animate) => ElementScrollViewerScrollInDirection(key, animate);
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_ScrollInDirection_Animated_Reversed(bool inFlight)
		{
			await RunKeyboardScrollTest(async (sut, viewChanges) =>
			{
				sut.ScrollInDirection(Windows.System.VirtualKey.PageDown, animate: true);

				if (inFlight)
				{
					await UITestHelper.WaitFor(() => sut.VerticalOffset > 0, timeoutMS: 3000);
					sut.VerticalOffset.Should().BeLessThan(175);
				}

				var changesBeforeReversing = viewChanges.Count;
				sut.ScrollInDirection(Windows.System.VirtualKey.PageUp, animate: true);

				if (inFlight)
				{
					// Reversed before the first frame there may be no change to report, so only the animation can be waited for.
					await UITestHelper.WaitFor(() => viewChanges.Skip(changesBeforeReversing).Any(c => !c.IsIntermediate), timeoutMS: 3000);
				}

				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

				sut.VerticalOffset.Should().BeApproximately(0, 1);
				viewChanges.Should().NotContain(c => c.Offset > 174, "the first scroll should be replaced before it gets to its target");
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_ScrollInDirection_RightToLeft(bool animate)
		{
			await RunKeyboardScrollTest(async (sut, _) =>
			{
				sut.FlowDirection = FlowDirection.RightToLeft;
				await WindowHelper.WaitForIdle();

				// Left moves towards the visual left, which is the far end of a mirrored ScrollViewer.
				sut.ScrollInDirection(Windows.System.VirtualKey.Left, animate);
				await WaitForOffsets(sut, animate ? 26 : 16, 0);

				sut.ScrollInDirection(Windows.System.VirtualKey.Right, animate);
				await WaitForOffsets(sut, 0, 0);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		// WinAppSDK: KeyboardHelper is a no-op there.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Keyboard_Scroll_RightToLeft()
		{
			await RunKeyboardScrollTest(async (sut, _) =>
			{
				sut.FlowDirection = FlowDirection.RightToLeft;
				sut.FindVisualChildByType<ItemsControl>().Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				await KeyboardHelper.Left();
				await WaitForOffsets(sut, 26, 0);

				await KeyboardHelper.Right();
				await WaitForOffsets(sut, 0, 0);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("$d$_pagedown#$u$_pagedown", 175)]
		[DataRow("$d$_down#$u$_down", 26)]
		[DataRow("$d$_end#$u$_end", 1825)]
		// WinAppSDK: KeyboardHelper is a no-op there.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Keyboard_Scroll_Animated(string keySequence, double expectedOffset)
		{
			await RunKeyboardScrollTest(async (sut, viewChanges) =>
			{
				sut.FindVisualChildByType<ItemsControl>().Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				await KeyboardHelper.PressKeySequence(keySequence);

				await AssertAnimatedScroll(sut, viewChanges, expectedOffset);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		// WinAppSDK: KeyboardHelper is a no-op there.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Keyboard_Scroll_And_Animations_Disabled()
		{
			await RunKeyboardScrollTest(async (sut, viewChanges) =>
			{
				sut.FindVisualChildByType<ItemsControl>().Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				ScrollViewer.IsAnimationEnabledOverride = false;

				await KeyboardHelper.PageDown();

				await AssertInstantScroll(sut, viewChanges, 175);
			});
		}

		private static async Task RunKeyboardScrollTest(Func<ScrollViewer, List<(double Offset, bool IsIntermediate)>, Task> test)
		{
			var sut = new ScrollViewer
			{
				Width = 175,
				Height = 175,
				VerticalScrollMode = ScrollMode.Enabled,
				HorizontalScrollMode = ScrollMode.Enabled,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
				Content = new Border
				{
					Width = 2000,
					Height = 2000,
					Child = new ItemsControl() // any focusable element
				}
			};

			try
			{
				await UITestHelper.Load(sut);

				var viewChanges = new List<(double Offset, bool IsIntermediate)>();
				sut.ViewChanged += (_, e) => viewChanges.Add((sut.VerticalOffset, e.IsIntermediate));

				await test(sut, viewChanges);
			}
			finally
			{
				ScrollViewer.IsAnimationEnabledOverride = null;
				WindowHelper.WindowContent = null;
			}
		}

		private static async Task AssertAnimatedScroll(ScrollViewer sut, List<(double Offset, bool IsIntermediate)> viewChanges, double expectedOffset)
		{
			await UITestHelper.WaitFor(() => viewChanges is [.., (_, false)], timeoutMS: 3000);

			sut.VerticalOffset.Should().BeApproximately(expectedOffset, 1);
			viewChanges.Should().Contain(
				c => c.IsIntermediate && c.Offset > 0 && c.Offset < expectedOffset,
				"the offset should reach its target over multiple frames");
		}

		private static async Task AssertInstantScroll(ScrollViewer sut, List<(double Offset, bool IsIntermediate)> viewChanges, double expectedOffset)
		{
			await WindowHelper.WaitForIdle();

			sut.VerticalOffset.Should().BeApproximately(expectedOffset, 1);
			viewChanges.Should().NotContain(c => c.IsIntermediate);
		}
#endif


		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
#if RUNTIME_NATIVE_AOT
		[Ignore(".BeEquivalentTo() unsupported under NativeAOT; see: https://github.com/AwesomeAssertions/AwesomeAssertions/issues/290")]
#endif  // RUNTIME_NATIVE_AOT
		public async Task When_TouchScroll_Then_NestedElementReceivePointerEvents()
		{
			var nested = new Border
			{
				Height = 4192,
				Width = 256,
				Background = new SolidColorBrush(Colors.DeepPink)
			};
			var sut = new ScrollViewer
			{
				Height = 512,
				Width = 256,
				Content = nested
			};

			var events = new List<string>();
			nested.PointerEntered += (snd, e) => events.Add("enter");
			nested.PointerExited += (snd, e) => events.Add("exited");
			nested.PointerPressed += (snd, e) => events.Add("pressed");
			nested.PointerReleased += (snd, e) => events.Add("release");
			nested.PointerCaptureLost += (snd, e) => events.Add("capturelost");
			nested.PointerCanceled += (snd, e) => events.Add("cancel");

			WindowHelper.WindowContent = new Grid { Children = { sut } };
			await WindowHelper.WaitForLoaded(nested);
			await WindowHelper.WaitForIdle();

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var finger = input.GetFinger();

			var sutLocation = sut.GetAbsoluteBounds().GetLocation();
			finger.Drag(sutLocation.Offset(5, 480), sutLocation.Offset(5, 5));

			// This is the proper sequence when all sub-elements are ManipulationMode=System ("Enter", "Pressed", "PointerCaptureLost").
			// This is caused by the Windows' Direct Manipulation.
			// The important thing is to not get Released as it can cause a click on the nested element while it's being scrolled.
			events.Should().BeEquivalentTo("enter", "pressed", "capturelost");
		}

		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
#if RUNTIME_NATIVE_AOT
		[Ignore(".BeEquivalentTo() unsupported under NativeAOT; see: https://github.com/AwesomeAssertions/AwesomeAssertions/issues/290")]
#endif  // RUNTIME_NATIVE_AOT
		public async Task When_TouchTap_Then_NestedElementReceivePointerEvents()
		{
			var nested = new Border
			{
				Height = 4192,
				Width = 256,
				Background = new SolidColorBrush(Colors.DeepPink)
			};
			var sut = new ScrollViewer
			{
				Height = 512,
				Width = 256,
				Content = nested
			};

			var events = new List<string>();
			nested.PointerEntered += (snd, e) => events.Add("enter");
			nested.PointerExited += (snd, e) => events.Add("exited");
			nested.PointerPressed += (snd, e) => events.Add("pressed");
			nested.PointerReleased += (snd, e) => events.Add("release");
			nested.PointerCaptureLost += (snd, e) => events.Add("capturelost");
			nested.PointerCanceled += (snd, e) => events.Add("cancel");

			WindowHelper.WindowContent = new Grid { Children = { sut } };
			await WindowHelper.WaitForLoaded(nested);
			await WindowHelper.WaitForIdle();

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var finger = input.GetFinger();

			var sutLocation = sut.GetAbsoluteBounds().GetLocation();
			finger.Press(sutLocation.Offset(5, 5));
			finger.Release();

			events.Should().BeEquivalentTo("enter", "pressed", "release", "exited");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.X11)] // Flaky on Skia X11 #9080
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformSensitive]
		public async Task When_ReversedMouseWheel_Then_ScrollInReversedDirection()
		{
#if WINAPPSDK
			Assert.Inconclusive("Mouse pointer helper not supported on UWP.");
#else
			var sut = new ScrollViewer
			{
				Height = 512,
				Width = 256,
				Content = new Border
				{
					Height = 4192,
					Width = 256,
					Background = new SolidColorBrush(Colors.DeepPink)
				}
			};

			var sutBounds = await UITestHelper.Load(sut);

			Uno.UI.Xaml.Controls.ScrollContentPresenter.SetIsPointerWheelReversed(sut.Presenter, isReversed: true);
			await WindowHelper.WaitForIdle();

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var mouse = input.GetMouse();

			sut.VerticalOffset.Should().Be(0);

			mouse.MoveTo(sutBounds.GetCenter());
			mouse.WheelDown();

			sut.VerticalOffset.Should().Be(0);

			mouse.WheelUp();

			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

			sut.VerticalOffset.Should().BeGreaterThan(0);

			mouse.WheelDown();

			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

			sut.VerticalOffset.Should().BeApproximately(0, 0.5);
#endif
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22007")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.X11)] // Flaky on Skia X11 #9080
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformSensitive]
		public async Task When_Shift_MouseWheel_Then_ScrollHorizontally()
		{
#if WINAPPSDK
			Assert.Inconclusive("Mouse pointer helper not supported on WinAppSDK.");
#else
			// Shift + vertical mouse wheel must scroll horizontally: wheel-down scrolls right,
			// wheel-up scrolls left (matching WinUI / standard desktop behavior). See #22007.
			var sut = new ScrollViewer
			{
				Height = 256,
				Width = 256,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
				HorizontalScrollMode = ScrollMode.Enabled,
				VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
				Content = new Border
				{
					Height = 256,
					Width = 4192,
					Background = new SolidColorBrush(Colors.DeepPink)
				}
			};

			var sutBounds = await UITestHelper.Load(sut);

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var mouse = input.GetMouse();

			sut.HorizontalOffset.Should().Be(0);

			mouse.MoveTo(sutBounds.GetCenter());

			// Wheel down + Shift => scroll right (increasing horizontal offset).
			mouse.Wheel(-120, Windows.System.VirtualKeyModifiers.Shift);

			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

			sut.HorizontalOffset.Should().BeGreaterThan(0);
			var afterWheelDown = sut.HorizontalOffset;

			// Wheel up + Shift => scroll left (decreasing horizontal offset).
			mouse.Wheel(120, Windows.System.VirtualKeyModifiers.Shift);

			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

			sut.HorizontalOffset.Should().BeLessThan(afterWheelDown);
#endif
		}

		[TestMethod]
		// WinUI: after ScrollToVerticalOffset(50) and WaitForIdle, the content's TransformToVisual still reports no offset.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_SizeChanged_Offsets_Adjusted()
		{
			Rectangle rect;
			var SUT = new ScrollViewer
			{
				Height = 100,
				Content = rect = new Rectangle
				{
					Fill = new LinearGradientBrush
					{
						StartPoint = new Point(0.5, 0),
						EndPoint = new Point(0.5, 1),
						GradientStops = new GradientStopCollection()
							.Apply(stops => stops.AddRange(new[]
							{
								new GradientStop { Color = Microsoft.UI.Colors.Yellow, Offset = 0.0 },
								new GradientStop { Color = Microsoft.UI.Colors.Red, Offset = 0.25 },
								new GradientStop { Color = Microsoft.UI.Colors.Blue, Offset = 0.75 },
								new GradientStop { Color = Microsoft.UI.Colors.LimeGreen, Offset = 1.0 },
							}))
					},
					Height = 200,
					Width = 100
				}
			};

			await UITestHelper.Load(SUT);

			SUT.ScrollToVerticalOffset(50);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(new Point(0, -50), rect.TransformToVisual(SUT).TransformPoint(new Point(0, 0)));

			SUT.Height = 200;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(new Point(0, 0), rect.TransformToVisual(SUT).TransformPoint(new Point(0, 0)));
		}

#if HAS_UNO // uses internal ScrollContentPresenter.Set
		[TestMethod]
#if !UNO_HAS_MANAGED_SCROLL_PRESENTER
		[Ignore("We're only testing managed scrollers.")]
#endif
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24643")]
		public async Task When_Viewport_Resized_During_Touch_Scroll_Then_Offset_Not_Reverted()
		{
			Border content;
			var SUT = new ScrollViewer
			{
				Height = 300,
				Width = 100,
				Content = content = new Border { Height = 1000, Width = 100 }
			};

			await UITestHelper.Load(SUT);

			SUT.ChangeView(null, 700, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();

			var scp = SUT.FindVisualChildByType<ScrollContentPresenter>();

			// A touch press drops the offset intent armed by the ChangeView above.
			SUT.ClearOffsetIntents();

			// Touch / inertia moves report intermediate offsets, which are pushed to the SV's VerticalOffset only asynchronously.
			scp.Set(verticalOffset: 100, isIntermediate: true, isTouch: true);

			// A layout pass (e.g. a collapsing header) happens before the deferred update: the content shrinks a bit and the viewport changes.
			SUT.Height = 299;
			content.Height = 998;
			SUT.UpdateLayout();

			Assert.AreEqual(100, scp.VerticalOffset, 0.5);

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(100, SUT.VerticalOffset, 0.5);
		}

		[TestMethod]
#if !UNO_HAS_MANAGED_SCROLL_PRESENTER
		[Ignore("We're only testing managed scrollers.")]
#endif
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24643")]
		public async Task When_Viewport_Resized_During_Touch_Scroll_Then_Overscroll_Trimmed_From_Presenter_Offset_Vertical()
		{
			Border content;
			var SUT = new ScrollViewer
			{
				Height = 300,
				Width = 100,
				Content = content = new Border { Height = 1000, Width = 100 }
			};

			await UITestHelper.Load(SUT);

			SUT.ChangeView(null, 600, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();

			var scp = SUT.FindVisualChildByType<ScrollContentPresenter>();
			SUT.ClearOffsetIntents();

			// The touch move runs ahead of the (deferred) committed VerticalOffset of 600.
			scp.Set(verticalOffset: 650, isIntermediate: true, isTouch: true);
			Assert.AreEqual(600, SUT.VerticalOffset, 0.5);

			// 650 + 299 overflows the new 939 extent by 10, so the trim must land on 640 (a trim from the committed 600 lands on 590).
			SUT.Height = 299;
			content.Height = 939;
			SUT.UpdateLayout();

			Assert.AreEqual(640, scp.VerticalOffset, 0.5);

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(640, SUT.VerticalOffset, 0.5);
		}

		[TestMethod]
#if !UNO_HAS_MANAGED_SCROLL_PRESENTER
		[Ignore("We're only testing managed scrollers.")]
#endif
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24643")]
		public async Task When_Viewport_Resized_During_Touch_Scroll_Then_Overscroll_Trimmed_From_Presenter_Offset_Horizontal()
		{
			Border content;
			var SUT = new ScrollViewer
			{
				Height = 100,
				Width = 300,
				HorizontalScrollMode = ScrollMode.Enabled,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
				VerticalScrollMode = ScrollMode.Disabled,
				VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
				Content = content = new Border { Height = 100, Width = 1000 }
			};

			await UITestHelper.Load(SUT);

			SUT.ChangeView(600, null, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();

			var scp = SUT.FindVisualChildByType<ScrollContentPresenter>();
			SUT.ClearOffsetIntents();

			scp.Set(horizontalOffset: 650, isIntermediate: true, isTouch: true);
			Assert.AreEqual(600, SUT.HorizontalOffset, 0.5);

			SUT.Width = 299;
			content.Width = 939;
			SUT.UpdateLayout();

			Assert.AreEqual(640, scp.HorizontalOffset, 0.5);

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(640, SUT.HorizontalOffset, 0.5);
		}
#endif

#if HAS_UNO // uses internal ToMatrix
		[TestMethod]
		public async Task When_SCP_TransformToVisual()
		{
			var SUT = new ScrollViewer
			{
				Height = 512,
				Width = 256,
				Content = new Border
				{
					Height = 4192,
					Width = 256,
					Background = new SolidColorBrush(Colors.DeepPink)
				}
			};

			await UITestHelper.Load(SUT);

			var scp = SUT.FindVisualChildByType<ScrollContentPresenter>();
			var ttv = ((MatrixTransform)scp.TransformToVisual(null)).ToMatrix(Point.Zero);
			var childTtvMatrix = ((MatrixTransform)((UIElement)scp.Content).TransformToVisual(null)).ToMatrix(Point.Zero);

			SUT.ScrollToVerticalOffset(100);
			await WindowHelper.WaitForIdle();

			// The content inside the SCP should move, not the SCP itself
#if __SKIA__
			// "Only skia uses Visuals for TransformToVisual. The visual-less implementation adjusts the offset on the SCP itself instead of the child."
			Assert.AreEqual(ttv, ((MatrixTransform)scp.TransformToVisual(null)).ToMatrix(Point.Zero));
#else
			Assert.AreEqual(ttv * new Matrix3x2(1, 0, 0, 1, 0, -100), ((MatrixTransform)scp.TransformToVisual(null)).ToMatrix(Point.Zero));
#endif

			Assert.AreEqual(childTtvMatrix * new Matrix3x2(1, 0, 0, 1, 0, -100), ((MatrixTransform)((UIElement)scp.Content).TransformToVisual(null)).ToMatrix(Point.Zero));
		}
#endif

		[TestMethod]
		public async Task When_SCP_Content_EmptySized_WithMargin_LayoutCycle()
		{
			var content = new Border
			{
				Margin = new(0, 4, 0, 4),
				// using alignment to force empty size, without explicitly setting width/height
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top
			};
			var SUT = new ScrollViewer
			{
				Content = content,
				// a width is required here to not, because SV will drop the update
				// if either viewport's width or height is 0.
				Width = 100,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
				HorizontalScrollMode = ScrollMode.Auto,
				VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
				VerticalScrollMode = ScrollMode.Auto,
			};

			await UITestHelper.Load(SUT, x => x.IsLoaded);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_ScrollViewer_Touch_Scrolled()
		{
			var stackPanel = new StackPanel();
			var random = Random.Shared;
			for (int i = 0; i < 10; i++)
			{
				stackPanel.Children.Add(
					new Rectangle()
					{
						Width = 50,
						Height = 50,
						Fill = new SolidColorBrush(Color.FromArgb(255, (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)))
					});
			}

			var SUT = new ScrollViewer
			{
				Height = 300,
				Content = stackPanel,
				IsScrollInertiaEnabled = false
			};

			await UITestHelper.Load(SUT);

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var finger = input.GetFinger();
			var bounds = SUT.GetAbsoluteBounds();
			const double drag = 50;
#if HAS_UNO
			var threshold = Microsoft.UI.Input.GestureRecognizer.Manipulation.StartTouch.TranslateY;
#else
			// Not reachable: the test is [Ignore]d on WinAppSDK, where the threshold type is internal to Uno.
			const double threshold = 10;
#endif

			finger.Press(bounds.GetCenter());
			// Moves of exactly one threshold: the manipulation is recognized on the first one, and that
			// distance is absorbed rather than replayed as a delta (#20473).
			finger.MoveTo(bounds.GetCenter().Offset(0, -drag), steps: (uint)(drag / threshold) - 1);
			finger.Release();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(drag - threshold, SUT.VerticalOffset);
		}

		[TestMethod]
		public async Task When_Zero_Size_With_Margin()
		{
			var SUT = new ScrollViewer()
			{
				Width = 100,
				Height = 100,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
				VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
				HorizontalScrollMode = ScrollMode.Auto,
				VerticalScrollMode = ScrollMode.Auto,
				Content = new Grid()
				{
					Margin = new Thickness(150)
				}
			};

			await UITestHelper.Load(SUT);

			Assert.AreEqual(300, SUT.ExtentWidth);
			Assert.AreEqual(300, SUT.ExtentHeight);
			Assert.AreEqual(100, SUT.ViewportWidth);
			Assert.AreEqual(100, SUT.ViewportHeight);
			Assert.AreEqual(200, SUT.ScrollableWidth);
			Assert.AreEqual(200, SUT.ScrollableHeight);

		}

#if HAS_UNO // ScrollViewerUpdatesMode is Uno-specific
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_ContentHasNoBackground_Then_StillTouchScrollable()
		{
			var sut = new ScrollViewer()
			{
				UpdatesMode = Uno.UI.Xaml.Controls.ScrollViewerUpdatesMode.Synchronous, // Make sure the VerticalOffset is being updated without any delay
				Width = 100,
				Height = 100,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
				VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
				HorizontalScrollMode = ScrollMode.Auto,
				VerticalScrollMode = ScrollMode.Auto,
				Content = new Grid()
				{
					Background = null,
					Width = 100,
					Height = 200
				}
			};

			await UITestHelper.Load(sut);

			Assert.AreEqual(0, sut.VerticalOffset);

			// Scroll using touch
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();
			finger.Press(sut.GetAbsoluteBounds().GetCenter());
			finger.MoveBy(0, -50, steps: 50);
			finger.Release();

			Assert.AreNotEqual(0, sut.VerticalOffset);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_TouchScrollDown_Then_Chain()
		{
			ScrollViewer parent, child;
			var sut = parent = new ScrollViewer
			{
				Width = 100,
				Height = 250,
				IsScrollInertiaEnabled = false,
				Content = child = new ScrollViewer
				{
					Height = 500,
					Width = 100,
					IsScrollInertiaEnabled = false,
					BorderBrush = new SolidColorBrush(Colors.Chartreuse),
					BorderThickness = new Thickness(5),
					Content = new Border
					{
						Height = 1000,
						Width = 90,
						Background = new SolidColorBrush(Colors.DeepPink),
						BorderBrush = new SolidColorBrush(Colors.DeepSkyBlue),
						BorderThickness = new Thickness(5)
					}
				}
			};

			var center = (await UITestHelper.Load(sut)).GetCenter();

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var finger = input.GetFinger();

			Assert.AreEqual(0, parent.VerticalOffset);
			Assert.AreEqual(0, child.VerticalOffset);
			var parentEndOffset = parent.ScrollableHeight;
			var childEndOffset = child.ScrollableHeight;

			finger.Drag(
				from: center,
				to: new(center.X, center.Y - 1000));

			// Wait for the drag-induced scroll (and chaining to the parent) to settle at the end,
			// instead of a fixed delay that was too short on slower runtimes (e.g. WASM) and flaked CI.
			await TestServices.WindowHelper.WaitFor(
				() => (parent.VerticalOffset, child.VerticalOffset),
				(parentEndOffset, childEndOffset),
				messageBuilder: actual => $"Scroll did not chain to the end: parent {actual.Item1}/{parentEndOffset}, child {actual.Item2}/{childEndOffset}",
				comparer: (actual, end) => Math.Abs(end.Item1 - actual.Item1) < 1d && Math.Abs(end.Item2 - actual.Item2) < 1d,
				timeoutMS: 3000);

			Assert.IsLessThan(1d, Math.Abs(parentEndOffset - parent.VerticalOffset), $"parentEndOffset {parentEndOffset} minus parent.VerticalOffset {parent.VerticalOffset} is not lower than 1");
			Assert.IsLessThan(1d, Math.Abs(childEndOffset - child.VerticalOffset), $"childEndOffset {childEndOffset} minus parent.VerticalOffset {child.VerticalOffset} is not lower than 1");
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_TouchScrollDownWithInertia_Then_DoNotChainInertia()
		{
			ScrollViewer parent, child;
			var sut = parent = new ScrollViewer
			{
				Width = 100,
				Height = 250,
				IsScrollInertiaEnabled = true,
				Content = child = new ScrollViewer
				{
					Height = 500,
					Width = 100,
					IsScrollInertiaEnabled = true,
					BorderBrush = new SolidColorBrush(Colors.Chartreuse),
					BorderThickness = new Thickness(5),
					Content = new Border
					{
						Height = 1000,
						Width = 90,
						Background = new SolidColorBrush(Colors.DeepPink),
						BorderBrush = new SolidColorBrush(Colors.DeepSkyBlue),
						BorderThickness = new Thickness(5)
					}
				}
			};

			var center = (await UITestHelper.Load(sut)).GetCenter();

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var finger = input.GetFinger();

			Assert.AreEqual(0, parent.VerticalOffset);
			Assert.AreEqual(0, child.VerticalOffset);
			var parentEndOffset = parent.ScrollableHeight;
			var childEndOffset = child.ScrollableHeight;

			finger.Drag(
				from: center,
				to: new(center.X, center.Y - 300),
				steps: 1,
				stepOffsetInMilliseconds: 1);

			// Polled rather than a single render: launch velocity is capped, so an injected flick this fast
			// coasts to the edge over several frames instead of arriving within one.
			await WindowHelper.WaitFor(
				() => Math.Abs(childEndOffset - child.VerticalOffset) < 1,
				timeoutMS: 3000,
				message: $"the child should coast to its end, got {child.VerticalOffset} of {childEndOffset}");

			Assert.AreEqual(0, parent.VerticalOffset);
		}

		[TestMethod]
		// Disabled on all platforms: the chained inertia is not reliably forwarded from the (clamped)
		// child ScrollViewer to the parent under injected pointer input, so the parent does not converge
		// on its scrollable end (it stays at the drag distance). This reproduces deterministically on
		// both Skia WASM and Skia Win32 Desktop and is a product/injection-environment behavior, not a
		// test-timing race (the parent does not advance even when waiting for the inertia to settle), so
		// it cannot be stabilized by waiting alone. Re-enable once child->parent inertia chaining is
		// reliable under injected pointers.
		[Ignore("Chained inertia is not forwarded from a clamped non-scrollable child ScrollViewer to its parent under injected pointer input (deterministic on Skia WASM and Skia Desktop). Tracked in #9080. Re-enable when child->parent inertia chaining is reliable.")]
		public async Task When_TouchScrollDownWithInertiaOnNonScrollable_Then_ParentReceiveInertia()
		{
			ScrollViewer parent, child;
			StackPanel content;
			var sut = parent = new ScrollViewer
			{
				Width = 100,
				Height = 250,
				IsScrollInertiaEnabled = true,
				UpdatesMode = Uno.UI.Xaml.Controls.ScrollViewerUpdatesMode.Synchronous, // Make sure to get the VerticalOffset updated immediately while dragging
				Content = child = new ScrollViewer
				{
					Height = 500,
					Width = 100,
					IsScrollInertiaEnabled = true,
					BorderBrush = new SolidColorBrush(Colors.Chartreuse),
					BorderThickness = new Thickness(5),
					Content = new Border
					{
						Height = 1000,
						Width = 90,
						Background = new SolidColorBrush(Colors.DeepPink),
						BorderBrush = new SolidColorBrush(Colors.DeepSkyBlue),
						BorderThickness = new Thickness(5),
						Child = content = new StackPanel()
					}
				}
			};
			content.Children.AddRange(Enumerable.Range(0, 100).Select(i => new TextBlock { Text = $"#{i:D3}" }));

			var center = (await UITestHelper.Load(sut)).GetCenter();

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var finger = input.GetFinger();

			Assert.AreEqual(0, parent.VerticalOffset);
			Assert.AreEqual(0, child.VerticalOffset);
			var parentEndOffset = parent.ScrollableHeight;
			var childEndOffset = child.ScrollableHeight;

			// Prevent child SV to accept scrolling
			child.ChangeView(null, child.ScrollableHeight, null, disableAnimation: true);
			await UITestHelper.WaitForIdle();

			// Scroll down with inertia, but less than the prent scrollable height
			finger.Press(center);
			finger.MoveBy(0, -100, steps: 1, stepOffsetInMilliseconds: 1);

			// At this point inertia not kicked-in yet
			Assert.IsLessThan(1d, Math.Abs(100 - parent.VerticalOffset));

			finger.Release();

			// Wait for the inertia to run
			await UITestHelper.WaitForRender();
			Assert.IsLessThan(1d, Math.Abs(parentEndOffset - parent.VerticalOffset));
		}
#endif

		[TestMethod]
		public async Task When_Hosting_TextBlock_With_Margin()
		{
			// test built specifically to verify that a SV nesting a TextBlock with Margin
			// doesnt includes that Margin twice when calculating its Extent.

			ScrollViewer sv;
			var setup = new Border()
			{
				Height = 100,
				Child = sv = new ScrollViewer
				{
					HorizontalAlignment = HorizontalAlignment.Left,
					VerticalAlignment = VerticalAlignment.Top,
					Content = new TextBlock
					{
						Text = "Hello",
						Margin = new Thickness(8, 8, 8, 8),
					},
				},
			};

			await UITestHelper.Load(setup);

			// shouldnt happen, sanity check. if it ever did, we have other problem(s), and the entire test is invalid.
			Assert.IsLessThan(setup.ActualHeight, sv.ActualHeight, $"ScrollViewer (ActualHeight={sv.ActualHeight}) should be shorter than its parent (ActualHeight={setup.Height}).");

			// double Margin inclusion would cause the Extent to "overflow" the Viewport, into the Scrollable
			Assert.AreEqual(sv.ViewportHeight, sv.ExtentHeight, delta: 1.0, "In a free expanding SV, the Viewport should the same as the Extend.");
			Assert.AreEqual(0, sv.ScrollableHeight, delta: 1.0, "In a free expanding SV, it should never be scrollable.");
		}

#if HAS_UNO // ScrollViewer.UpdatesMode is Uno-specific
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		// Both iOS and macOS animation were disabled and will be fixed under uno-private#1788
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.IOS | RuntimeTestPlatforms.MacOS)] // uno-private#1740 changed the way mouse wheel events are processed on iOS and macOS: Not processing them as discrete events
		[PlatformSensitive]
		public async Task When_ViewChanged_From_MouseWheel()
		{
			// setup is a 100x100 ScrollViewer with a 2000px tall Border
			var content = new Border
			{
				Height = 2000,
				Background = new SolidColorBrush(Colors.Red)
			};
			var sut = new ScrollViewer
			{
				Height = 100,
				Width = 100,
				Content = content,
				UpdatesMode = Xaml.Controls.ScrollViewerUpdatesMode.Synchronous,
			};

			var bounds = await UITestHelper.Load(sut);
			var visual = ElementCompositionPreview.GetElementVisual(sut);

			var records = new List<bool?>(); // using <bool?>, so LastOrDefault doesnt return false if empty
			sut.ViewChanged += (s, e) =>
			{
				records.Add(e.IsIntermediate);
			};

			const int LongWaitForMouseEvent = 5000;
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// move to center
			mouse.MoveTo(bounds.GetCenter());

			// scroll
			mouse.Wheel(-400, steps: 1);
			var a = records.ToArray();
			await WindowHelper.WaitFor(() => records.LastOrDefault() is false, timeoutMS: LongWaitForMouseEvent);
			var count0 = records.Count;

			// scroll again
			mouse.Wheel(-200, steps: 1);
			var b = records.ToArray();
			await WindowHelper.WaitFor(() => records.Skip(count0).LastOrDefault() is false, timeoutMS: LongWaitForMouseEvent);

			// with each scrolling, we should expect ViewChanged\e.IsIntermediate to be a sequence of [true, true..., false]
			var sequence = records.OfType<bool>().DistinctUntilChanged().ToArray();
			CollectionAssert.AreEqual(new bool[] { true, false, true, false }, sequence);
		}
#endif

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_TouchFlickOnNonScrollable_Then_InertiaDoesNotAssert()
		{
			// Repro: flicking on a ScrollViewer that has nothing to scroll
			// triggers inertia in the GestureRecognizer, but no handler claims it.
			// This used to cause a Debug.Assert failure.
			var sut = new ScrollViewer
			{
				Width = 200,
				Height = 400,
				IsScrollInertiaEnabled = true,
				Content = new Border
				{
					Width = 180,
					Height = 100, // Smaller than SV → nothing to scroll
					Background = new SolidColorBrush(Colors.DeepPink),
				}
			};

			var center = (await UITestHelper.Load(sut)).GetCenter();

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var finger = input.GetFinger();

			Assert.AreEqual(0d, sut.VerticalOffset);
			Assert.AreEqual(0d, sut.ScrollableHeight, "Content is smaller than viewport, nothing to scroll");

			// Fast flick down (drag upward) — should trigger inertia in the gesture recognizer
			finger.Drag(
				from: center,
				to: new(center.X, center.Y - 200),
				steps: 1,
				stepOffsetInMilliseconds: 1);

			// Wait for inertia to run and complete (or be stopped)
			await UITestHelper.WaitForIdle();

			// The scroll offset should remain 0 — there's nothing to scroll
			Assert.AreEqual(0d, sut.VerticalOffset, "Should not have scrolled");
		}

		[TestMethod]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_ChangeView_Past_Extent_Then_Extent_Growth_Does_Not_Chase_It(bool disableAnimation)
		{
			// WinUI validates the requested offset against the range at request time: growing the extent
			// afterwards leaves the offset where the request was clamped, rather than chasing the raw value
			// (which, with incremental loading, loads batch after batch).
			var content = new Border { Width = 180, Height = 1000, Background = new SolidColorBrush(Colors.DeepPink) };
			var SUT = new ScrollViewer { Width = 200, Height = 600, VerticalAlignment = VerticalAlignment.Top, Content = content };
			await UITestHelper.Load(SUT);

			SUT.ChangeView(null, 10000, null, disableAnimation);
			await WindowHelper.WaitForEqual(400, () => SUT.VerticalOffset);

			content.Height = 3000;
			await WindowHelper.WaitForEqual(2400, () => SUT.ScrollableHeight);
			await WindowHelper.WaitForIdle();
			await Task.Delay(500);

			Assert.AreEqual(400, SUT.VerticalOffset, "The offset chased the request past the extent it was clamped to.");
		}

		[TestMethod]
#if __WASM__
		[Ignore("Scrolling is handled by native code and InputInjector is not yet able to inject native pointers.")]
#elif !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformSensitive]
		public async Task When_Fling_Then_DistanceMatchesTheGesture()
		{
			// Inertia distance grows with the square of the launch velocity, so a velocity taken from the
			// last two samples — which can catch one short interval — sends the content orders of magnitude
			// too far. Fitting over the recent gesture keeps the fling proportionate to the flick.
			var content = new Border { Width = 380, Height = 60000, Background = new SolidColorBrush(Colors.DeepPink) };
			var SUT = new ScrollViewer { Width = 400, Height = 600, Content = content, IsScrollInertiaEnabled = true };
			var bounds = await UITestHelper.Load(SUT);

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			double dragDistance;
			using (var finger = input.GetFinger())
			{
				var c = bounds.GetCenter();
				finger.Press(c);
				for (var i = 1; i <= 12; i++)
				{
					finger.MoveTo(c.Offset(0, -i * 22d), steps: 1);
					await Task.Delay(8);
				}

				dragDistance = SUT.VerticalOffset;
				finger.Release();
			}

			await Task.Delay(3000);
			await WindowHelper.WaitForIdle();

			var inertiaDistance = SUT.VerticalOffset - dragDistance;

			inertiaDistance.Should().BeGreaterThan(0, because: "a flick must produce a fling");
			inertiaDistance.Should().BeLessThan(
				dragDistance * 30,
				because: $"the fling must stay proportionate to the {dragDistance:F0}px flick that launched it");
		}

		[TestMethod]
#if __WASM__
		[Ignore("Scrolling is handled by native code and InputInjector is not yet able to inject native pointers.")]
#elif !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // ScrollViewer.UpdatesMode is Uno-specific
		[PlatformSensitive]
		public async Task When_SlowTouchDrag_Then_ScrollAdvancesEveryMove()
		{
#if HAS_UNO
			// The manipulation delta threshold that bounds public ManipulationDelta volume must not reach
			// the scroll path, where it acts as a motion quantizer: below 2 logical px the content would not
			// move at all, then jump the whole accumulated amount, so a slow drag advances every other frame.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				IsScrollInertiaEnabled = false,
				UpdatesMode = Xaml.Controls.ScrollViewerUpdatesMode.Synchronous,
				Content = new Border { Width = 180, Height = 2000, Background = new SolidColorBrush(Colors.DeepPink) },
			};

			await UITestHelper.Load(SUT);

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var finger = input.GetFinger();

			var start = SUT.GetAbsoluteBounds().GetCenter();
			finger.Press(start);

			// Cross the manipulation start threshold first; only then are deltas fed to the scroll.
			var current = start.Offset(0, -30);
			finger.MoveTo(current, steps: 1);
			await WindowHelper.WaitForIdle();

			const int Moves = 6;
			var offsets = new List<double>();
			for (var i = 0; i < Moves; i++)
			{
				current = current.Offset(0, -1);
				finger.MoveTo(current, steps: 1);
				await WindowHelper.WaitForIdle();
				offsets.Add(SUT.VerticalOffset);
			}

			finger.Release();

			var advanced = 0;
			for (var i = 1; i < offsets.Count; i++)
			{
				if (offsets[i] > offsets[i - 1])
				{
					advanced++;
				}
			}

			Assert.AreEqual(
				Moves - 1,
				advanced,
				$"Every 1px move should advance the offset, got [{string.Join(", ", offsets)}].");
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if __WASM__
		[Ignore("Scrolling is handled by native code and InputInjector is not yet able to inject native pointers.")]
#elif !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // ScrollViewer.UpdatesMode is Uno-specific
		[PlatformSensitive]
		public async Task When_Flick_Released_Past_Last_Move_Then_Release_Delta_Is_Applied()
		{
#if HAS_UNO
			// The recognizer commits the release's own delta without raising Updated for it, so the
			// fling hand-off is the only place that can apply it before the coast starts.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				IsScrollInertiaEnabled = true,
				UpdatesMode = Xaml.Controls.ScrollViewerUpdatesMode.Synchronous,
				Content = new Border { Width = 180, Height = 20000, Background = new SolidColorBrush(Colors.DeepPink) },
			};

			var bounds = await UITestHelper.Load(SUT);

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var finger = input.GetFinger();

			var current = bounds.GetCenter().Offset(0, 70);
			finger.Press(current);
			for (var i = 0; i < 8; i++)
			{
				current = current.Offset(0, -10);
				finger.MoveTo(current, steps: 1);
				await Task.Delay(8);
			}

			var dragged = SUT.VerticalOffset;

			// No await between the release and the read: the fling has not ticked a single frame yet.
			const double ReleaseDelta = 60;
			finger.Release(current.Offset(0, -ReleaseDelta));
			var released = SUT.VerticalOffset;

			Assert.AreEqual(
				dragged + ReleaseDelta,
				released,
				delta: 1,
				$"The release moved the finger {ReleaseDelta}px further, but the content only followed by {released - dragged}px.");
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if __WASM__
		[Ignore("Scrolling is handled by native code and InputInjector is not yet able to inject native pointers.")]
#elif !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformSensitive]
		public async Task When_Railed_Flick_Drifts_Sideways_Then_Fling_Stays_On_Its_Axis()
		{
#if HAS_INPUT_INJECTOR
			// The rail locks the drag to its axis, so the fling launched by it must stay there too, even though the
			// finger itself drifted sideways.
			var SUT = new ScrollViewer
			{
				Width = 300,
				Height = 300,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
				HorizontalScrollMode = ScrollMode.Enabled,
				IsHorizontalRailEnabled = true,
				IsVerticalRailEnabled = true,
				IsScrollInertiaEnabled = true,
				Content = new Border { Width = 3000, Height = 20000, Background = new SolidColorBrush(Colors.DeepPink) },
			};

			try
			{
				var bounds = await UITestHelper.Load(SUT);

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				using (var finger = input.GetFinger())
				{
					var current = bounds.GetCenter().Offset(0, 100);
					finger.Press(current);
					for (var i = 0; i < 10; i++)
					{
						current = current.Offset(-2, -15);
						finger.MoveTo(current, steps: 1);
						await Task.Delay(8);
					}

					finger.Release();
				}

				await WaitForOffsetToSettle(SUT);

				Assert.IsGreaterThan(100d, SUT.VerticalOffset, "The flick did not fling.");
				Assert.AreEqual(0d, SUT.HorizontalOffset, "The fling left the rail the drag was locked to.");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if __WASM__
		[Ignore("Scrolling is handled by native code and InputInjector is not yet able to inject native pointers.")]
#elif !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Finger_Rests_Before_Lifting_Then_It_Does_Not_Fling_At_Drag_Speed()
		{
#if HAS_INPUT_INJECTOR
			// A finger held still sends no moves, so only the release reveals the pause: the samples of the fast drag
			// before it are stale, and launching at their velocity would throw the content.
			var SUT = new ScrollViewer
			{
				Width = 300,
				Height = 300,
				IsScrollInertiaEnabled = true,
				Content = new Border { Width = 280, Height = 20000, Background = new SolidColorBrush(Colors.DeepPink) },
			};

			try
			{
				var bounds = await UITestHelper.Load(SUT);

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				var finger = input.GetFinger();
				var current = bounds.GetCenter().Offset(0, 100);
				finger.Press(current);
				for (var i = 0; i < 10; i++)
				{
					current = current.Offset(0, -15);
					finger.MoveTo(current, steps: 1);
				}

				var dragged = SUT.VerticalOffset;

				// Released 150ms after the last move, where it was.
				var release = Uno.UI.DevTools.Input.Finger.GetRelease(42, current);
				var info = release.PointerInfo;
				info.TimeOffsetInMilliseconds = 150;
				release.PointerInfo = info;
				input.InjectTouchInput(new[] { release });

				await WaitForOffsetToSettle(SUT);

				// The drag ran at 15px/ms: a fling at that speed would coast thousands of pixels.
				Assert.IsLessThan(200d, SUT.VerticalOffset - dragged, $"The content coasted {SUT.VerticalOffset - dragged:F0}px after a finger that had come to rest.");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR || !__SKIA__
		[Ignore("Frame drivers are specific to the Skia compositor, and the flick needs the input injector.")]
#endif
		public async Task When_Unloaded_Mid_Fling_Then_Frame_Driver_Is_Released()
		{
#if HAS_INPUT_INJECTOR && __SKIA__
			// A fling hooks a frame driver onto the target it resolved through its visual, and the compositor
			// reports the count for the whole process. Unloading mid-fling is the case with no net under it: the
			// window stays registered, so nothing else ever drops a driver left behind here, and it re-requests a
			// frame for the rest of the process' life.
			var content = new Border { Width = 380, Height = 60000, Background = new SolidColorBrush(Colors.DeepPink) };
			var SUT = new ScrollViewer { Width = 400, Height = 600, Content = content, IsScrollInertiaEnabled = true };

			try
			{
				var bounds = await UITestHelper.Load(SUT);

				await WindowHelper.WaitFor(
					() => !IsAnimating(),
					timeoutMS: 3000,
					message: "the compositor was already animating before the flick, so this test cannot measure anything");

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				await FlickUp(input, bounds.GetCenter());

				await WindowHelper.WaitFor(() => IsAnimating(), timeoutMS: 2000, message: "the flick did not start a fling");

				// Torn down while it coasts: the presenter has to unhook from the target it hooked to, which its
				// visual no longer resolves once unloaded.
				WindowHelper.WindowContent = null;

				await WindowHelper.WaitFor(
					() => !IsAnimating(),
					timeoutMS: 5000,
					message: "a frame driver outlived the ScrollViewer that was unloaded mid-fling");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}

			static bool IsAnimating() => Compositor.GetSharedCompositor().IsAnimating;
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformSensitive]
		public async Task When_Wheel_During_Fling_Then_Offset_Never_Goes_Backwards()
		{
#if HAS_INPUT_INJECTOR
			// The wheel decay and the touch fling write the same offsets from the same frame clock, so a notch
			// arriving mid-fling has to take the motion over. Two live drivers alternate their own positions and
			// the content steps backwards on every other frame.
			var content = new Border { Width = 380, Height = 60000, Background = new SolidColorBrush(Colors.DeepPink) };
			var SUT = new ScrollViewer { Width = 400, Height = 600, Content = content, IsScrollInertiaEnabled = true };

			try
			{
				var bounds = await UITestHelper.Load(SUT);

				var published = new List<double>();
				SUT.ViewChanged += (_, _) => published.Add(SUT.VerticalOffset);

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				await FlickUp(input, bounds.GetCenter());

				var afterDrag = SUT.VerticalOffset;
				await WindowHelper.WaitFor(
					() => SUT.VerticalOffset > afterDrag + 20,
					timeoutMS: 2000,
					message: "the flick did not produce a fling");

				// Same direction as the fling, while it is still coasting.
				using var mouse = input.GetMouse();
				mouse.MoveTo(bounds.GetCenter());
				mouse.WheelDown();

				// Sampled across real time rather than idle round-trips, which can both land inside one frame.
				var settled = false;
				for (var i = 0; i < 40 && !settled; i++)
				{
					var previous = SUT.VerticalOffset;
					await Task.Delay(100);
					await WindowHelper.WaitForIdle();
					settled = SUT.VerticalOffset == previous;
				}

				Assert.IsTrue(settled, "The scroll never came to rest.");

				for (var i = 1; i < published.Count; i++)
				{
					Assert.IsTrue(
						published[i] >= published[i - 1] - 0.5,
						$"The offset went backwards from {published[i - 1]:F1} to {published[i]:F1} " +
						$"(published: [{string.Join(", ", published.Select(o => o.ToString("F1")))}]).");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Tap_During_Fling_Then_It_Stops_And_Is_Not_Delivered()
		{
#if HAS_INPUT_INJECTOR
			// Like WinUI, a press on coasting content stops it and is consumed: delivering it would invoke
			// whatever is under the finger, when the user was only trying to stop the list.
			var content = new Border { Width = 380, Height = 60000, Background = new SolidColorBrush(Colors.DeepPink) };
			var SUT = new ScrollViewer { Width = 400, Height = 600, Content = content, IsScrollInertiaEnabled = true };

			var events = new List<string>();
			content.PointerPressed += (_, _) => events.Add("pressed");
			content.PointerReleased += (_, _) => events.Add("released");

			try
			{
				var bounds = await UITestHelper.Load(SUT);
				var centre = bounds.GetCenter();

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				await FlickUp(input, centre);

				var afterDrag = SUT.VerticalOffset;
				await WindowHelper.WaitFor(
					() => SUT.VerticalOffset > afterDrag + 20,
					timeoutMS: 2000,
					message: "the flick did not produce a fling");

				events.Clear();

				using (var finger = input.GetFinger())
				{
					finger.Press(centre);
					finger.Release();
				}

				var stopped = SUT.VerticalOffset;

				// Long enough that a fling still coasting at flick speed would have moved tens of pixels.
				await Task.Delay(250);
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(stopped, SUT.VerticalOffset, delta: 1, "The tap did not stop the coasting content.");

				// The press is redirected to the inertial manipulation before it is even hit-tested
				// (BeforePressTryRedirectToManipulations), so nothing under the finger sees it.
				Assert.AreEqual(
					0,
					events.Count,
					$"The stopping press was delivered to the content under the finger (got [{string.Join(", ", events)}]).");

				// Positive control: once nothing is coasting, the same tap must reach the content — otherwise
				// the assertion above would also hold for a presenter that swallowed every press.
				events.Clear();
				using (var finger = input.GetFinger())
				{
					finger.Press(centre);
					finger.Release();
				}

				await WindowHelper.WaitForIdle();

				CollectionAssert.Contains(events, "pressed", "A tap on settled content must still reach it.");
				CollectionAssert.Contains(events, "released", "A tap on settled content must still reach it.");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformSensitive]
		public async Task When_Fling_Is_Interrupted_Then_Final_Offset_Is_Published()
		{
#if HAS_INPUT_INJECTOR
			// Every scroll has to end on ViewChanged(IsIntermediate: false) — that is what consumers commit on.
			// A fling cut short by a press is the case with no frame left to publish it.
			var content = new Border { Width = 380, Height = 60000, Background = new SolidColorBrush(Colors.DeepPink) };
			var SUT = new ScrollViewer { Width = 400, Height = 600, Content = content, IsScrollInertiaEnabled = true };

			var records = new List<bool>();
			SUT.ViewChanged += (_, e) => records.Add(e.IsIntermediate);

			try
			{
				var bounds = await UITestHelper.Load(SUT);
				var centre = bounds.GetCenter();

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				await FlickUp(input, centre);

				var afterDrag = SUT.VerticalOffset;
				await WindowHelper.WaitFor(
					() => SUT.VerticalOffset > afterDrag + 20,
					timeoutMS: 2000,
					message: "the flick did not produce a fling");

				using (var finger = input.GetFinger())
				{
					finger.Press(centre);
					finger.Release();
				}

				await WindowHelper.WaitFor(
					() => records.Count > 0 && !records[^1],
					timeoutMS: 2000,
					message: "the interrupted fling never published a final, non-intermediate offset");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if !HAS_UNO
		[Ignore("The scroll simulations are internal to Uno.")]
#endif
		public void When_Fling_Launch_Velocity_Is_Absurd_Then_Distance_Is_Bounded()
		{
#if HAS_UNO
			// A UI stall drops the velocity tracker's pre-stall samples, so the fit sees a drained input burst
			// and reports a launch orders of magnitude too fast. Clamping it is what keeps a flick from
			// teleporting to the end of the extent.
			var clamped = ScrollFlingSimulation.Create(0, 5000);
			var absurd = ScrollFlingSimulation.Create(0, 5_000_000);

			Assert.AreEqual(
				clamped.FinalPosition,
				absurd.FinalPosition,
				delta: 0.001,
				$"An absurd launch travelled {absurd.FinalPosition:F0}px, not the clamped {clamped.FinalPosition:F0}px.");

			Assert.IsTrue(
				Math.Abs(absurd.FinalPosition) < 10_000,
				$"An absurd launch is still unbounded, it travelled {absurd.FinalPosition:F0}px.");

			// Symmetric, so a flick in either direction is capped the same way.
			var backwards = ScrollFlingSimulation.Create(0, -5_000_000);
			Assert.AreEqual(-clamped.FinalPosition, backwards.FinalPosition, delta: 0.001);
#endif
		}

		[TestMethod]
#if !HAS_UNO
		[Ignore("The scroll simulations are internal to Uno.")]
#endif
		public void When_Fling_Starts_Then_It_Leaves_From_Its_Launch()
		{
#if HAS_UNO
			// Create picks the platform's own curve, so this runs against whichever family this runner is; both
			// have to agree with the gesture at t=0, or the first inertial frame jumps away from the finger.
			const double Start = 120;
			const double Velocity = 2000;

			var fling = ScrollFlingSimulation.Create(Start, Velocity);

			Assert.AreEqual(Start, fling.GetPosition(0), delta: 0.001, "The fling did not start where the drag ended.");
			Assert.AreEqual(Velocity, fling.GetVelocity(0), delta: 0.001, "The fling did not start at its launch velocity.");

			// The reported velocity must be the curve's own slope, not a separate number.
			const double H = 1e-4;
			var slope = (fling.GetPosition(H) - fling.GetPosition(0)) / H;
			Assert.AreEqual(
				Velocity,
				slope,
				delta: Velocity * 0.01,
				$"The curve leaves at {slope:F0}px/s while reporting {Velocity:F0}px/s.");
#endif
		}

		[TestMethod]
#if !HAS_UNO
		[Ignore("The scroll simulations are internal to Uno.")]
#endif
		[DataRow(300d)]
		[DataRow(2000d)]
		[DataRow(-4500d)]
		public void When_Android_Fling_Then_It_Follows_OverScroller(double velocity)
		{
#if HAS_UNO
			// Reference values from AOSP OverScroller.SplineOverScroller, in dp: Uno's logical pixel on Android.
			const double DecelerationRate = 2.3582017;
			const double Inflexion = 0.35;
			const double FlingFriction = 0.015;
			const double PhysicalCoefficient = 9.80665 * 39.37 * 160.0 * 0.84; // SplineOverScroller.computeDeceleration, per dp

			var l = Math.Log(Inflexion * Math.Abs(velocity) / (FlingFriction * PhysicalCoefficient));
			var expectedDuration = Math.Exp(l / (DecelerationRate - 1.0)); // getSplineFlingDuration, in seconds
			var expectedDistance = Math.Sign(velocity) * FlingFriction * PhysicalCoefficient * Math.Exp(DecelerationRate / (DecelerationRate - 1.0) * l); // getSplineFlingDistance

			var fling = ScrollFlingSimulation.Create(0, velocity, isApple: false, logicalPixelsPerInch: 160);

			Assert.AreEqual(expectedDuration, fling.Duration, delta: expectedDuration * 1e-6, "The fling does not last as long as OverScroller's.");
			Assert.AreEqual(expectedDistance, fling.FinalPosition, delta: Math.Abs(expectedDistance) * 1e-6, "The fling does not travel as far as OverScroller's.");
			Assert.AreEqual(expectedDistance, fling.GetPosition(fling.Duration), delta: 1e-6, "The fling does not end at its final position.");
			Assert.AreEqual(0, fling.GetVelocity(fling.Duration), delta: 1e-6, "The fling is still moving when its duration is over.");
			Assert.AreEqual(velocity, fling.GetVelocity(0), delta: Math.Abs(velocity) * 1e-6, "The fling did not start at its launch velocity.");

			// OverScroller samples the spline into SPLINE_POSITION (NB_SAMPLES = 100) with this exact loop.
			var splinePosition = new double[101];
			float xMin = 0;
			for (var i = 0; i < 100; i++)
			{
				var alpha = (float)i / 100;
				float xMax = 1, x, coef;
				while (true)
				{
					x = xMin + (xMax - xMin) / 2.0f;
					coef = 3.0f * x * (1.0f - x);
					var tx = coef * ((1.0f - x) * 0.175f + x * 0.35f) + x * x * x;
					if (Math.Abs(tx - alpha) < 1E-5)
					{
						break;
					}

					if (tx > alpha)
					{
						xMax = x;
					}
					else
					{
						xMin = x;
					}
				}

				splinePosition[i] = coef * ((1.0f - x) * 0.5f + x) + x * x * x;
			}

			splinePosition[100] = 1;

			for (var i = 0; i <= 100; i++)
			{
				var t = i / 100.0 * expectedDuration;
				Assert.AreEqual(
					splinePosition[i] * expectedDistance,
					fling.GetPosition(t),
					delta: Math.Abs(expectedDistance) * 1e-4,
					$"The fling leaves OverScroller's spline at {i}% of its duration.");
			}
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.UIKit | RuntimeTestPlatforms.MacOS)] // Apple wheels apply each event immediately
		[PlatformSensitive]
		public async Task When_Wheel_Notches_In_A_Row_Then_One_Final_ViewChanged()
		{
#if HAS_INPUT_INJECTOR
			// A notch adds to the motion in flight rather than restarting it, so the scroll only ends, and
			// reports a final offset, once after the last one.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				Content = new Border { Width = 180, Height = 20000, Background = new SolidColorBrush(Colors.DeepPink) },
			};
			var bounds = await UITestHelper.Load(SUT);

			var finals = 0;
			SUT.ViewChanged += (_, e) =>
			{
				if (!e.IsIntermediate)
				{
					finals++;
				}
			};

			var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
			using var mouse = input.GetMouse();
			mouse.MoveTo(bounds.GetCenter());

			for (var i = 0; i < 5; i++)
			{
				mouse.WheelDown();
				await Task.Delay(30);
			}

			await WindowHelper.WaitFor(() => finals > 0, timeoutMS: 3000, message: "the wheel scroll never completed");
			await Task.Delay(200);

			Assert.AreEqual(1, finals, "Each notch ended the scroll in flight instead of adding to it.");
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.UIKit | RuntimeTestPlatforms.MacOS)] // Apple wheels apply each event immediately
		[PlatformSensitive]
		public async Task When_Wheel_Delta_Too_Fine_To_Scroll_Then_It_Does_Not_Chain()
		{
#if HAS_INPUT_INJECTOR
			// A precision delta moves the inner ScrollViewer by a fraction of a pixel (15% of 100 per 120 units):
			// it still owns it, so the page around it must not move.
			var inner = new ScrollViewer
			{
				Width = 200,
				Height = 100,
				Content = new Border { Width = 180, Height = 2000, Background = new SolidColorBrush(Colors.DeepPink) },
			};
			var outer = new ScrollViewer
			{
				Width = 300,
				Height = 450,
				VerticalAlignment = VerticalAlignment.Top,
				Content = new StackPanel { Children = { inner, new Border { Height = 4000 } } },
			};

			try
			{
				await UITestHelper.Load(outer);

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				using var mouse = input.GetMouse();
				mouse.MoveTo(inner.GetAbsoluteBounds().GetCenter());
				mouse.Wheel(-1);

				await Task.Delay(300);
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(0, outer.VerticalOffset, $"A precision wheel delta on the inner ScrollViewer scrolled the outer one (inner moved {inner.VerticalOffset}).");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.UIKit | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.WinAppSDK)] // Apple wheels apply each event immediately; UpdatesMode is Uno-specific
		[PlatformSensitive]
		public async Task When_Wheel_During_Animated_ChangeView_Then_It_Continues_From_The_Drawn_Offset()
		{
#if HAS_INPUT_INJECTOR && HAS_UNO
			// An animated ChangeView moves the offsets to its target up front and lets the content catch up. A notch
			// in flight takes over from where the content is drawn; starting from the target would jump there.
			const double Target = 5000;
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				UpdatesMode = Xaml.Controls.ScrollViewerUpdatesMode.Synchronous,
				Content = new Border { Width = 180, Height = 20000, Background = new SolidColorBrush(Colors.DeepPink) },
			};

			try
			{
				var bounds = await UITestHelper.Load(SUT);

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				using var mouse = input.GetMouse();
				mouse.MoveTo(bounds.GetCenter());

				SUT.ChangeView(null, Target, null, disableAnimation: false);
				await WindowHelper.WaitFor(() => SUT.VerticalOffset > 0, timeoutMS: 2000, message: "the animated ChangeView never started");

				// No await from the read to the notch, so no frame moves the content in between.
				var drawn = SUT.VerticalOffset;
				if (drawn >= Target * 0.9)
				{
					Assert.Inconclusive($"The animation had almost completed ({drawn}) before the notch could be injected.");
				}

				// The animation the notch takes over from ends without having reached its target: only the wheel's
				// own motion may report the scroll as finished.
				var finals = 0;
				SUT.ViewChanged += (_, e) => finals += e.IsIntermediate ? 0 : 1;

				mouse.WheelDown();

				await WaitForOffsetToSettle(SUT);
				await WindowHelper.WaitForIdle();

				// One notch on a 200px viewport scrolls 15% of 200 = 30px.
				Assert.AreEqual(drawn + 30, SUT.VerticalOffset, delta: 2, $"The notch did not continue from the drawn offset {drawn}.");
				Assert.AreEqual(1, finals, "The scroll was reported as finished before the wheel motion ended.");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

#if HAS_INPUT_INJECTOR // only the injected wheel and fling tests use it
		// A slow agent can go 150ms without a frame, so a single unchanged read is not the end of the motion.
		private static async Task WaitForOffsetToSettle(ScrollViewer sv)
		{
			var last = double.NaN;
			var stableReads = 0;
			for (var i = 0; i < 60 && stableReads < 3; i++)
			{
				stableReads = sv.VerticalOffset == last ? stableReads + 1 : 0;
				last = sv.VerticalOffset;
				await Task.Delay(150);
			}
		}
#endif

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.UIKit | RuntimeTestPlatforms.MacOS)] // Apple wheels apply each event immediately
		[PlatformSensitive]
		public async Task When_Unloaded_Mid_Wheel_Decay_Then_Final_Offset_Is_Published()
		{
#if HAS_INPUT_INJECTOR
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				Content = new Border { Width = 180, Height = 20000, Background = new SolidColorBrush(Colors.DeepPink) },
			};

			var events = new List<bool>();
			SUT.ViewChanged += (_, e) => events.Add(e.IsIntermediate);

			try
			{
				var bounds = await UITestHelper.Load(SUT);

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				using var mouse = input.GetMouse();
				mouse.MoveTo(bounds.GetCenter());
				for (var i = 0; i < 5; i++)
				{
					mouse.WheelDown();
				}

				await WindowHelper.WaitFor(() => events.Count > 0, timeoutMS: 2000, message: "the wheel decay never started");
				if (!events[^1])
				{
					Assert.Inconclusive("The wheel decay ended before it could be cut short.");
				}

				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();

				Assert.IsFalse(events[^1], "Unloading cut the wheel decay short without publishing a final offset.");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if !HAS_UNO
		[Ignore("The scroll simulations are internal to Uno.")]
#endif
		public void When_Wheel_Notch_Then_Follows_The_WinUI_Curve()
		{
#if HAS_UNO
			// Measured on WinUI 3's ScrollViewer: a fixed 220ms ease-out whose first frame covers 22% of the distance,
			// half-way at ~47ms and 90% at ~145ms, landing exactly on the target.
			const double Distance = 100;
			const long Frame = TimeSpan.TicksPerSecond / 120;

			ScrollWheelSimulation wheel = new();
			wheel.Start(0);
			wheel.AddDistance(Distance);
			Assert.AreEqual(Distance, wheel.ProjectedEnd, "the notch should target the distance it carries");

			var timestamp = TimeSpan.TicksPerSecond;
			var positions = new List<(double Ms, double Position)>();
			while (wheel.Tick(timestamp, 0, 10_000))
			{
				positions.Add(((timestamp - TimeSpan.TicksPerSecond) / (double)TimeSpan.TicksPerMillisecond, wheel.Position));
				timestamp += Frame;
			}

			var frameMs = Frame / (double)TimeSpan.TicksPerMillisecond;
			Assert.AreEqual(0.22 * Distance, positions[0].Position, 0.001, "the first frame should cover 22% of the distance");
			Assert.AreEqual(47, positions.First(p => p.Position >= Distance / 2).Ms, frameMs, "half-way time");
			Assert.AreEqual(145, positions.First(p => p.Position >= Distance * 0.9).Ms, frameMs, "90% time");
			Assert.IsTrue(positions.Count * frameMs <= 225, $"the curve took {positions.Count * frameMs:F0}ms to settle");
			Assert.AreEqual(Distance, wheel.Position, "the curve should land exactly on the target");
#endif
		}

		[TestMethod]
#if !HAS_UNO
		[Ignore("The scroll simulations are internal to Uno.")]
#endif
		public void When_Wheel_Notch_Mid_Motion_Then_Restarts_From_The_Current_Position()
		{
#if HAS_UNO
			const long Frame = TimeSpan.TicksPerSecond / 120;

			ScrollWheelSimulation wheel = new();
			wheel.Start(0);
			wheel.AddDistance(100);

			var timestamp = TimeSpan.TicksPerSecond;
			for (var i = 0; i < 5; i++, timestamp += Frame)
			{
				wheel.Tick(timestamp, 0, 10_000);
			}

			var before = wheel.Position;
			wheel.AddDistance(100);
			wheel.Tick(timestamp, 0, 10_000);

			Assert.AreEqual(200, wheel.ProjectedEnd, "the second notch should add to the target");
			Assert.AreEqual(before + 0.22 * (200 - before), wheel.Position, 0.001, "the curve should restart from where the motion was");
#endif
		}

		[TestMethod]
#if !HAS_UNO
		[Ignore("The scroll simulations are internal to Uno.")]
#endif
		public void When_Wheel_First_Frame_At_Zero_Timestamp_Then_Progresses()
		{
#if HAS_UNO
			const long Frame = TimeSpan.TicksPerSecond / 120;

			ScrollWheelSimulation wheel = new();
			wheel.Start(0);
			wheel.AddDistance(100);

			wheel.Tick(0, 0, 10_000);
			wheel.Tick(Frame, 0, 10_000);

			Assert.IsTrue(wheel.Position > 0.22 * 100, $"the curve did not advance past its first frame (at {wheel.Position})");
#endif
		}

		[TestMethod]
#if !HAS_UNO
		[Ignore("The scroll simulations are internal to Uno.")]
#endif
		[DataRow(30)]
		[DataRow(60)]
		[DataRow(144)]
		public void When_Wheel_Notches_Then_Land_On_Whole_Pixels(int framesPerSecond)
		{
#if HAS_UNO
			// Whole-pixel notches must land on whole pixels, and exactly on the extent's end: an offset a hair short
			// of ScrollableHeight still reports room left, and is not the end the user scrolled to.
			var interval = TimeSpan.TicksPerSecond / framesPerSecond;
			var timestamp = 0L;

			ScrollWheelSimulation wheel = new();
			wheel.Start(0);
			for (var i = 0; i < 5; i++)
			{
				wheel.AddDistance(4);
			}

			Settle(ref wheel, max: 1000);
			Assert.AreEqual(20, wheel.Position, "Five 4px notches did not land on 20.");

			wheel.Start(wheel.Position);
			for (var i = 0; i < 3; i++)
			{
				wheel.AddDistance(20);
			}

			Assert.AreEqual(80, wheel.ProjectedEnd, "Three 20px notches from 20 do not project to 80.");
			Settle(ref wheel, max: 80);
			Assert.AreEqual(80, wheel.Position, "The notches that reach the end of the extent did not land on it.");

			void Settle(ref ScrollWheelSimulation wheel, double max)
			{
				var frames = 0;
				while (wheel.Tick(timestamp += interval, 0, max) && ++frames < 1000)
				{
				}
			}
#endif
		}

		[TestMethod]
		public async Task When_ChangeView_Animated_Short_Distance_Then_Settles_Quickly()
		{
			// Like WinUI's ScrollViewer, the animation lasts 1.4ms per physical pixel within [175ms, 475ms], so a
			// short hop settles quickly.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				Content = new Border { Width = 180, Height = 2000, Background = new SolidColorBrush(Colors.DeepPink) },
			};
			await UITestHelper.Load(SUT);

			var completed = new TaskCompletionSource();
			SUT.ViewChanged += (_, e) =>
			{
				if (!e.IsIntermediate)
				{
					completed.TrySetResult();
				}
			};

			var stopwatch = System.Diagnostics.Stopwatch.StartNew();
			SUT.ChangeView(null, 20, null, disableAnimation: false);
			await Task.WhenAny(completed.Task, Task.Delay(3000));
			stopwatch.Stop();

			Assert.IsTrue(completed.Task.IsCompleted, "The animated scroll never completed.");
			Assert.AreEqual(20, SUT.VerticalOffset, 0.5);
			// Well under the full second a fixed-duration animation would take, with room for slow agents' frames.
			Assert.IsTrue(stopwatch.ElapsedMilliseconds < 800, $"A 20px animated scroll took {stopwatch.ElapsedMilliseconds}ms.");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ChangeView_Animated_Then_Eases_Like_WinUI()
		{
			// Measured on WinUI's ScrollViewer: a quartic ease-out over 475ms for a long scroll. It leaves fast: 89% of
			// the distance 200ms in, where a gentle cubic bezier (the composition default) is at 41%.
			const double Distance = 1500;
			var content = new Border { Width = 180, Height = 2000, Background = new SolidColorBrush(Colors.DeepPink) };
			var SUT = new ScrollViewer { Width = 200, Height = 200, Content = content };
			await UITestHelper.Load(SUT);

			var visual = ElementCompositionPreview.GetElementVisual(content);
			var stopwatch = new System.Diagnostics.Stopwatch();
			var samples = new List<(double Ms, double Offset)>();
			EventHandler<object> onRendering = (_, _) => samples.Add((stopwatch.Elapsed.TotalMilliseconds, -visual.AnchorPoint.Y));

			Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += onRendering;
			try
			{
				stopwatch.Start();
				SUT.ChangeView(null, Distance, null, disableAnimation: false); // far enough for the longest duration
				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			}
			finally
			{
				Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= onRendering;
			}

			const double Duration = 475;
			static double Quartic(double ms) => 1 - Math.Pow(1 - Math.Clamp(ms / Duration, 0, 1), 4);

			// The animation starts on a frame that still draws its origin, and each sample reads the value of the frame
			// before it: it started between two samples before the first one that moved and that one. Timing from
			// there keeps however long the first frame took out of the check.
			var firstMove = samples.FindIndex(sample => sample.Offset > 0);
			Assert.IsGreaterThan(0, firstMove, "The scroll never moved, or moved before it was requested.");
			var earliestStart = firstMove >= 2 ? samples[firstMove - 2].Ms : 0;
			var latestStart = samples[firstMove].Ms;

			for (var i = firstMove; i < samples.Count; i++)
			{
				var progress = samples[i].Offset / Distance;
				var lower = Quartic(samples[i - 1].Ms - latestStart) - 0.02;
				var upper = Quartic(samples[i].Ms - earliestStart) + 0.02;
				Assert.IsTrue(
					progress >= lower && progress <= upper,
					$"{samples[i].Ms - latestStart:F0}ms in, the scroll covered {progress:P0} of its distance, outside [{lower:P0}, {upper:P0}].");
			}

			Assert.AreEqual(Distance, SUT.VerticalOffset);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ChangeView_Animated_Then_Final_Offset_Is_The_Target()
		{
			// The final ViewChanged reports where the animated scroll ended.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				Content = new Border { Width = 180, Height = 2000, Background = new SolidColorBrush(Colors.DeepPink) },
			};
			await UITestHelper.Load(SUT);

			double? final = null;
			SUT.ViewChanged += (_, e) =>
			{
				if (!e.IsIntermediate)
				{
					final = SUT.VerticalOffset;
				}
			};

			SUT.ChangeView(null, 1500, null, disableAnimation: false);
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			await WindowHelper.WaitFor(() => final is not null);

			Assert.AreEqual(1500, final);
			Assert.AreEqual(1500, SUT.VerticalOffset);
		}

		[TestMethod]
		[DataRow(0d, 1000.7)]
		[DataRow(1500d, 500.3)]
		[DataRow(100.3, 100.9)]
		public async Task When_ChangeView_Animated_To_A_Fraction_Then_Offsets_Never_Move_Back(double start, double target)
		{
			// Each frame reports the pixel the content is drawn at, which must not step past a fractional target, or
			// behind a fractional start, only to move back on the next ViewChanged.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				Content = new Border { Width = 180, Height = 2000, Background = new SolidColorBrush(Colors.DeepPink) },
			};
			await UITestHelper.Load(SUT);

			// WinUI animates with float offsets, so it can end on 500.29998779296875 for 500.3. The steps this test catches
			// are 0.1px or more.
			const double Tolerance = 0.001;

			SUT.ChangeView(null, start, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitFor(() => Math.Abs(SUT.VerticalOffset - start) <= Tolerance); // WinUI applies it on a later frame

			var offsets = new List<double> { SUT.VerticalOffset };
			var isFinal = false;
			SUT.ViewChanged += (_, e) =>
			{
				offsets.Add(SUT.VerticalOffset);
				isFinal |= !e.IsIntermediate;
			};

			SUT.ChangeView(null, target, null, disableAnimation: false);
			await WindowHelper.WaitFor(() => isFinal, timeoutMS: 3000);

			var direction = Math.Sign(target - start);
			Assert.IsTrue(
				offsets.Zip(offsets.Skip(1)).All(step => (step.Second - step.First) * direction >= -Tolerance),
				$"The offsets moved back: {string.Join(", ", offsets)}");
			Assert.AreEqual(target, SUT.VerticalOffset, Tolerance);
		}

		[TestMethod]
#if !HAS_UNO
		[Ignore("IsInMotion is internal to Uno.")]
#endif
		public async Task When_ChangeView_Animated_Then_In_Motion_Until_Final_ViewChanged()
		{
#if HAS_UNO
			// Code deferring to a running scroll (FlipView's offset fix) must not see it end before its last frame,
			// which lands after the animation's wall-clock duration whenever that frame is late.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				Content = new Border { Width = 180, Height = 2000, Background = new SolidColorBrush(Colors.DeepPink) },
			};
			await UITestHelper.Load(SUT);
			var presenter = SUT.Presenter!;

			var isStarted = false;
			var isFinal = false;
			SUT.ViewChanged += (_, e) =>
			{
				isStarted = true;
				isFinal |= !e.IsIntermediate;
			};

			SUT.ChangeView(null, 1500, null, disableAnimation: false);
			await WindowHelper.WaitFor(() => isStarted);

			// Outlast the longest scroll animation (475ms) between two of its frames.
			System.Threading.Thread.Sleep(600);

			Assert.IsFalse(isFinal);
			Assert.IsTrue(presenter.IsInMotion, "Out of motion before the animation applied its last frame.");

			await WindowHelper.WaitFor(() => isFinal, timeoutMS: 5000);

			Assert.AreEqual(1500, SUT.VerticalOffset);
			Assert.IsFalse(presenter.IsInMotion, "Still in motion after the final ViewChanged.");
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.UIKit | RuntimeTestPlatforms.MacOS)] // Apple wheels apply small deltas 1:1
		[DataRow(100, 120, 1, 15)]
		[DataRow(200, 120, 1, 30)]
		[DataRow(600, 30, 4, 90)]
		[PlatformSensitive]
		public async Task When_Wheel_Then_Scrolls_A_Share_Of_The_Viewport(int height, int delta, int events, double expected)
		{
#if HAS_INPUT_INJECTOR
			// Measured on WinUI 3: 0.15 * viewport * delta / 120, with no 48px floor and no rounding per event.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = height,
				Content = new Border { Width = 180, Height = 20000, Background = new SolidColorBrush(Colors.DeepPink) },
			};
			try
			{
				var bounds = await UITestHelper.Load(SUT);

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				using var mouse = input.GetMouse();
				mouse.MoveTo(bounds.GetCenter());

				for (var i = 0; i < events; i++)
				{
					mouse.Wheel(-delta);
				}

				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

				Assert.AreEqual(expected, SUT.VerticalOffset, 0.01);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.UIKit | RuntimeTestPlatforms.MacOS)] // Apple wheels apply each event immediately
		[PlatformSensitive]
		public async Task When_Wheel_Notches_Then_Settles_Shortly_After_The_Last()
		{
#if HAS_INPUT_INJECTOR
			// WinUI settles ~215ms after the last notch, however many came before it.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 200,
				Content = new Border { Width = 180, Height = 20000, Background = new SolidColorBrush(Colors.DeepPink) },
			};
			try
			{
				var bounds = await UITestHelper.Load(SUT);

				var stopwatch = new System.Diagnostics.Stopwatch();
				double? settledMs = null;
				SUT.ViewChanged += (_, e) =>
				{
					if (!e.IsIntermediate)
					{
						settledMs = stopwatch.Elapsed.TotalMilliseconds;
					}
				};

				// The frames between the input and the one the curve starts on are as long as the lane renders them:
				// software-rendered lanes run well below 30Hz.
				var frames = 0;
				EventHandler<object> onRendering = (_, _) => frames++;

				var input = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available on this platform.");
				using var mouse = input.GetMouse();
				mouse.MoveTo(bounds.GetCenter());

				for (var i = 0; i < 3; i++)
				{
					mouse.WheelDown();
					await Task.Delay(60);
				}

				settledMs = null;
				stopwatch.Start();
				Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += onRendering;
				try
				{
					mouse.WheelDown();

					await WindowHelper.WaitFor(() => settledMs is not null, timeoutMS: 3000, message: "the wheel scroll never settled");
				}
				finally
				{
					Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= onRendering;
				}

				// 220ms of curve, plus a few frames (counted at no faster than 30Hz) between the input and the frame it
				// starts on. Notches that stacked their curves instead would take about 880ms.
				var frameMs = Math.Max(1000d / 30, settledMs!.Value / Math.Max(frames, 1));
				var boundMs = 220 + 4 * frameMs;
				Assert.IsTrue(settledMs <= boundMs, $"the scroll settled {settledMs:F0}ms after the last notch (bound {boundMs:F0}ms at {frameMs:F0}ms per frame over {frames} frames)");
				Assert.AreEqual(4 * 30, SUT.VerticalOffset, 0.01, "four notches of 15% of the viewport");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		// A flick fast enough to launch a fling: the velocity tracker fits the recent gesture, so it needs
		// several moves spread over real time rather than one long jump.
		private static async Task FlickUp(InputInjector input, Point from)
		{
			using var finger = input.GetFinger();

			finger.Press(from);
			for (var i = 1; i <= 12; i++)
			{
				finger.MoveTo(from.Offset(0, -i * 22d), steps: 1);
				await Task.Delay(8);
			}

			finger.Release();
		}

		// While an animated ChangeView hasn't moved the view yet, a request is compared with its target, as on WinUI
		// (ScrollViewer::ChangeViewInternal compares with the pending target until the scroll's first frame): a request for
		// where the view still is replaces the scroll.
		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_ChangeView_Back_To_Start_Before_Scroll_Moves()
		{
			var (sv, _, _, _) = await LoadRetargetScroller();
			try
			{
				Assert.IsTrue(sv.ChangeView(1000, null, null, false));
				Assert.IsTrue(sv.ChangeView(0, null, null, false), "the request replaces the pending scroll");
				await WaitForScrollToEnd(sv);
				Assert.AreEqual(0, sv.HorizontalOffset, 0.5);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A repeat of a pending scroll's target is not a change (WinUI returns false); the scroll goes on to it.
		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(false)]
		[DataRow(true)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_ChangeView_Repeats_Pending_Target(bool disableAnimation)
		{
			var (sv, _, _, _) = await LoadRetargetScroller();
			try
			{
				Assert.IsTrue(sv.ChangeView(1000, null, null, false));
				Assert.IsFalse(sv.ChangeView(1000, null, null, disableAnimation), "the same target again");
				await WaitForScrollToEnd(sv);
				Assert.AreEqual(1000, sv.HorizontalOffset, 0.5);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// Another target replaces a pending scroll (before and after this comparison changed).
		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_ChangeView_Retargets_Pending_Scroll()
		{
			var (sv, _, _, _) = await LoadRetargetScroller();
			try
			{
				Assert.IsTrue(sv.ChangeView(1000, null, null, false));
				Assert.IsTrue(sv.ChangeView(500, null, null, false));
				await WaitForScrollToEnd(sv);
				Assert.AreEqual(500, sv.HorizontalOffset, 0.5);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// The scroll's first ViewChanged can still report its start: a request for it is compared with the target then, and
		// replaces the scroll (on WinUI the first ViewChanged has moved already, and the start is a change from there too).
		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_ChangeView_Back_To_Start_At_First_ViewChanged()
		{
			var (sv, _, _, _) = await LoadRetargetScroller();
			try
			{
				sv.ChangeView(1000, null, null, true);
				await WaitForScrollToEnd(sv);
				bool? result = null;
				void OnViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
				{
					sv.ViewChanged -= OnViewChanged;
					result = sv.ChangeView(1000, null, null, false);
				}
				sv.ViewChanged += OnViewChanged;
				Assert.IsTrue(sv.ChangeView(0, null, null, false));
				await WindowHelper.WaitFor(() => result is not null, 2000, "the scroll's first ViewChanged");
				Assert.IsTrue(result, "back to the start, at the first ViewChanged");
				await WaitForScrollEndingAt(sv, 1000);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// Once the scroll has moved, a request is compared with the current offset, as on WinUI: asking for it is not a
		// change, and the scroll goes on to its target.
		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_ChangeView_To_Current_Offset_While_Scrolling()
		{
			var (sv, _, _, _) = await LoadRetargetScroller();
			try
			{
				sv.ChangeView(1000, null, null, true);
				await WaitForScrollToEnd(sv);
				Assert.IsTrue(sv.ChangeView(0, null, null, false));
				await WindowHelper.WaitFor(() => sv.HorizontalOffset < 1000, 2000, "the scroll has moved");
				var at = sv.HorizontalOffset;
				Assert.IsTrue(at > 0 && at < 1000, $"the request is made mid-scroll (offset {at})");
				Assert.IsFalse(sv.ChangeView(sv.HorizontalOffset, null, null, false), "the current offset, mid-scroll");
				await WaitForScrollToEnd(sv);
				Assert.AreEqual(0, sv.HorizontalOffset, 0.5);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A request for the current offset on a viewer that isn't scrolling replaces the intent of an earlier request: once
		// the content has shrunk (clamping the offset) and grown back, the view stays where it was (WinUI).
		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(false, true)]
		[DataRow(false, false)]
		[DataRow(true, true)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_ChangeView_To_Current_Offset_Then_Content_Regrows(bool vertical, bool disableAnimation)
		{
			var panel = new Canvas { Width = vertical ? 100 : 3000, Height = vertical ? 3000 : 100, Background = new SolidColorBrush(Microsoft.UI.Colors.LightGray) };
			var sv = new ScrollViewer
			{
				Width = vertical ? 100 : 200,
				Height = vertical ? 200 : 100,
				HorizontalScrollMode = vertical ? ScrollMode.Disabled : ScrollMode.Enabled,
				HorizontalScrollBarVisibility = vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Visible,
				VerticalScrollMode = vertical ? ScrollMode.Enabled : ScrollMode.Disabled,
				VerticalScrollBarVisibility = vertical ? ScrollBarVisibility.Visible : ScrollBarVisibility.Disabled,
				Content = panel,
			};
			double Offset() => vertical ? sv.VerticalOffset : sv.HorizontalOffset;
			bool ChangeView(double offset, bool noAnimation) => vertical ? sv.ChangeView(null, offset, null, noAnimation) : sv.ChangeView(offset, null, null, noAnimation);
			void Resize(double length)
			{
				if (vertical)
				{
					panel.Height = length;
				}
				else
				{
					panel.Width = length;
				}
			}
			try
			{
				await UITestHelper.Load(sv);
				ChangeView(2800, true);
				await WaitForScrollToEnd(sv);
				Resize(2000);
				await WindowHelper.WaitFor(() => Offset() == 1800, 2000, "clamped by the shrink");
				Assert.IsFalse(ChangeView(Offset(), disableAnimation), "the current offset");
				await WaitForScrollToEnd(sv);
				Resize(3000);
				await WindowHelper.WaitForIdle();
				await WaitForScrollToEnd(sv);
				Assert.AreEqual(1800, Offset(), 0.5);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A bring-into-view request before a pending scroll moves computes its minimal change from the scroll's target, as on
		// WinUI: the element at x 20 lands at the left edge of the target view (20), rather than keeping the view at 1000.
		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_BringIntoView_Before_Scroll_Moves()
		{
			var (sv, near, _, _) = await LoadRetargetScroller();
			try
			{
				Assert.IsTrue(sv.ChangeView(1000, null, null, false));
				near.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true });
				await WaitForScrollToEnd(sv);
				Assert.AreEqual(20, sv.HorizontalOffset, 0.5);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// An element already visible at the pending scroll's target needs no change: the scroll goes on to it (WinUI).
		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_BringIntoView_Visible_At_Pending_Target()
		{
			var (sv, _, middle, _) = await LoadRetargetScroller();
			try
			{
				Assert.IsTrue(sv.ChangeView(1000, null, null, false));
				middle.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true });
				await WaitForScrollToEnd(sv);
				Assert.AreEqual(1000, sv.HorizontalOffset, 0.5);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A bring-into-view without animation starts from the current offsets, as on WinUI (ScrollContentPresenter::MakeVisibleImpl):
		// the element at x 20 is visible at offset 0, so nothing is requested and the pending scroll goes on to 1000.
		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_BringIntoView_Without_Animation_Before_Scroll_Moves()
		{
			var (sv, near, _, _) = await LoadRetargetScroller();
			try
			{
				Assert.IsTrue(sv.ChangeView(1000, null, null, false));
				near.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
				await WaitForScrollToEnd(sv);
				Assert.AreEqual(1000, sv.HorizontalOffset, 0.5);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// And during a scroll that has moved: the element is brought into view (before and after this change).
		[TestMethod]
		[RequiresScaling(1f)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_BringIntoView_While_Scrolling()
		{
			var (sv, _, _, far) = await LoadRetargetScroller();
			try
			{
				sv.ChangeView(1000, null, null, true);
				await WaitForScrollToEnd(sv);
				sv.ChangeView(0, null, null, false);
				await WindowHelper.WaitFor(() => sv.HorizontalOffset < 1000, 2000, "the scroll has moved");
				var at = sv.HorizontalOffset;
				Assert.IsTrue(at > 0 && at < 1000, $"the request is made mid-scroll (offset {at})");
				far.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true });
				await WaitForScrollEndingAt(sv, 2350);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// Selecting the end of a long line, then its start, in the same tick: the box ends at the start (WinUI). The second
		// scroll asks for offset 0, where the view still is while the first scroll hasn't moved it.
		[TestMethod]
		[RequiresScaling(1f)]
		// Native WinUI's text editor can crash the app when this box gets focus (a freed object read in WinUIEdit's
		// ShowGrippersCore, twice in CI), which ends the rest of the run.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27044")]
		public async Task When_TextBox_Selects_End_Then_Start()
		{
			const string text = "The quick brown fox jumps over the lazy dog, again and again, until the end";
			var box = new TextBox { Text = text, Width = 200, FontSize = 20 };
			try
			{
				await UITestHelper.Load(box);
				var sv = box.FindVisualChildByType<ScrollViewer>();
				box.Focus(FocusState.Programmatic);
				await WaitForScrollToEnd(sv);
				box.Select(text.Length, 0);
				box.Select(0, 0);
				await WaitForScrollToEnd(sv);
				Assert.AreEqual(0, sv.HorizontalOffset, 0.5, $"the caret at the start is in view (scrollable {sv.ScrollableWidth})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A 200-wide ScrollViewer over 3000 px, with elements at x 20 (visible at offset 0), 1100 (visible at 1000) and 2500.
		// It returns once the viewer animates a ChangeView: WinUI applies the requests on a viewer that has just loaded at
		// once, without the animation whose pending target these tests are about.
		private static async Task<(ScrollViewer sv, Border near, Border middle, Border far)> LoadRetargetScroller()
		{
#if WINAPPSDK
			// WinUI never animates a ChangeView while Windows has animations turned off (ScrollViewer::ChangeViewInternal).
			if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
			{
				Assert.Inconclusive("Windows has animations turned off: WinUI doesn't animate a ChangeView.");
			}
#endif

			var panel = new Canvas { Width = 3000, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.LightGray) };
			var near = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			var middle = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
			var far = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Green) };
			Canvas.SetLeft(near, 20);
			Canvas.SetLeft(middle, 1100);
			Canvas.SetLeft(far, 2500);
			panel.Children.Add(near);
			panel.Children.Add(middle);
			panel.Children.Add(far);
			var sv = new ScrollViewer
			{
				Width = 200,
				Height = 100,
				HorizontalScrollMode = ScrollMode.Enabled,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
				VerticalScrollMode = ScrollMode.Disabled,
				VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
				Content = panel,
			};
			await UITestHelper.Load(sv);
			await WindowHelper.WaitForIdle();

			for (var attempt = 1; ; attempt++)
			{
				var animated = false;
				void OnViewChanged(object sender, ScrollViewerViewChangedEventArgs e) => animated |= e.IsIntermediate;
				sv.ViewChanged += OnViewChanged;
				sv.ChangeView(100, null, null, false);
				await WaitForScrollToEnd(sv);
				sv.ViewChanged -= OnViewChanged;
				sv.ChangeView(0, null, null, true);
				await WaitForScrollToEnd(sv);
				if (animated)
				{
					return (sv, near, middle, far);
				}
				Assert.IsTrue(attempt < 20, "the viewer never animated a ChangeView");
			}
		}

		// Until the offset reaches the expected end, then until the scroll has ended there. For a request that replaces a scroll
		// that has moved: WinUI can raise the replaced scroll's final ViewChanged a few frames before the new scroll's first one.
		private static async Task WaitForScrollEndingAt(ScrollViewer scrollViewer, double expected)
		{
			await WindowHelper.WaitFor(() => scrollViewer.HorizontalOffset, expected, offset => $"the scroll ends at {expected} (offset {offset})", (offset, end) => Math.Abs(offset - end) < 0.5, 3000);
			await WaitForScrollToEnd(scrollViewer);
			Assert.AreEqual(expected, scrollViewer.HorizontalOffset, 0.5);
		}

		// Until the scroll that has started, if any, has ended: the viewer's final ViewChanged, not followed by another
		// scroll. When nothing scrolls within a second, nothing was going to.
		private static async Task WaitForScrollToEnd(ScrollViewer scrollViewer)
		{
			var (any, ended) = (false, false);
			void OnViewChanged(object sender, ScrollViewerViewChangedEventArgs e) => (any, ended) = (true, !e.IsIntermediate);
			scrollViewer.ViewChanged += OnViewChanged;
			try
			{
				var started = DateTime.UtcNow;
				while (DateTime.UtcNow - started < TimeSpan.FromSeconds(5))
				{
					await WindowHelper.WaitForIdle();
					if (ended || (!any && DateTime.UtcNow - started > TimeSpan.FromSeconds(1)))
					{
						await UITestHelper.WaitForRender();
						await WindowHelper.WaitForIdle();
						if (ended || !any)
						{
							return;
						}
					}
					await Task.Delay(16);
				}
				Assert.Fail($"the scroll didn't end (offset {scrollViewer.HorizontalOffset})");
			}
			finally
			{
				scrollViewer.ViewChanged -= OnViewChanged;
			}
		}
	}
}
