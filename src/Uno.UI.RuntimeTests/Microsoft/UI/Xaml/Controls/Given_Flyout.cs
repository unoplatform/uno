using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.Extensions;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.FlyoutPages;
using Uno.UI.RuntimeTests.FramePages;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

using MenuBar = Microsoft.UI.Xaml.Controls.MenuBar;
using MenuBarItem = Microsoft.UI.Xaml.Controls.MenuBarItem;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Combinatorial.MSTest;
using Microsoft.UI.Xaml.Tests.Enterprise;
using Microsoft.UI.Xaml.Markup;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public partial class Given_Flyout
	{
		private string GetAllIsOpens() => string.Join(" ", VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).Select(p => p.IsOpen));

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Default_ShowMode()
		{
			var flyout = new Flyout();
			Assert.AreEqual(FlyoutShowMode.Standard, flyout.ShowMode);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Unloaded_Before_Shown()
		{
			var button = new Button()
			{
				Flyout = new Flyout
				{
					Content = new Border { Width = 50, Height = 30 }
				}
			};

			TestServices.WindowHelper.WindowContent = button;

			await TestServices.WindowHelper.WaitForIdle();

			TestServices.WindowHelper.WindowContent = null;

			await TestServices.WindowHelper.WaitForIdle();
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_LoadedAndUnloaded_Check_Binding()
		{

			var (flyout, content) = CreateFlyoutWithBindingMultipleChildren();

			var border = new Border()
			{
				DataContext = "My Data Context"
			};

			var buttonA = new Button()
			{
				Content = "Main Button",
				Flyout = flyout,
			};

			border.Child = buttonA;

			TestServices.WindowHelper.WindowContent = border;

			await TestServices.WindowHelper.WaitForLoaded(buttonA);

			await TestServices.WindowHelper.WaitForIdle();

			buttonA.RaiseClick();

			await TestServices.WindowHelper.WaitForIdle();

			await TestServices.WindowHelper.WaitForLoaded(content);

			flyout.Hide();

			await TestServices.WindowHelper.WaitForIdle();

			border.Child = null;

			await TestServices.WindowHelper.WaitForIdle();

			border.DataContext = "A New Context";
			border.Child = buttonA;

			await TestServices.WindowHelper.WaitForIdle();

			await TestServices.WindowHelper.WaitForLoaded(buttonA);

			buttonA.RaiseClick();

			await TestServices.WindowHelper.WaitForLoaded(content);

			var stackPanel = content as StackPanel;

			Assert.AreEqual("A New Context", (stackPanel.Children[0] as TextBlock).Text);

			flyout.Hide();

		}
#endif

		[TestMethod]
		public async Task When_Attached_To_Border_Check_Placement()
		{
			var (flyout, content) = CreateFlyout();

			const double MarginValue = 105;
			const int TargetWidth = 88;
			var target = new Border
			{
				Margin = new Thickness(MarginValue),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Width = TargetWidth,
				Height = 23,
				Background = new SolidColorBrush(Colors.Red)
			};

			TestServices.WindowHelper.WindowContent = target;

			await TestServices.WindowHelper.WaitForLoaded(target);

			await TestServices.WindowHelper.WaitFor(() => target.ActualWidth == TargetWidth); // For some reason target is initially stretched on iOS

			try
			{
				FlyoutBase.SetAttachedFlyout(target, flyout);
				FlyoutBase.ShowAttachedFlyout(target);

				await TestServices.WindowHelper.WaitForLoaded(content);

				var contentCenter = content.GetOnScreenBounds().GetCenter();
				var targetCenter = target.GetOnScreenBounds().GetCenter();

				Assert.IsGreaterThan(MarginValue, targetCenter.X);
				Assert.AreEqual(targetCenter.X, contentCenter.X, delta: 2);
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		public async Task When_Attached_To_TextBlock_Check_Placement()
		{
			var (flyout, content) = CreateFlyout();

			const double MarginValue = 105;
			var target = new TextBlock
			{
				Margin = new Thickness(MarginValue),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Text = "Tweetle beetle battle"
			};

			TestServices.WindowHelper.WindowContent = target;

			await TestServices.WindowHelper.WaitForLoaded(target);

			try
			{
				FlyoutBase.SetAttachedFlyout(target, flyout);
				FlyoutBase.ShowAttachedFlyout(target);

				await TestServices.WindowHelper.WaitForLoaded(content);

				var contentCenter = content.GetOnScreenBounds().GetCenter();
				var targetCenter = target.GetOnScreenBounds().GetCenter();

				Assert.IsGreaterThan(MarginValue, targetCenter.X);
				Assert.AreEqual(targetCenter.X, contentCenter.X, delta: 2);
			}
			finally
			{
				flyout.Hide();
			}
		}

#if HAS_UNO
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task BackButtonIntegration()
		{
			Button button = null;
			Flyout flyout = null;

			(flyout, button) = await SetupBasicFlyoutTest();

			var flyoutOpenedEvent = new Event();
			var flyoutClosedEvent = new Event();
			var openedRegistration = TestServices.CreateSafeEventRegistration<Flyout, EventHandler<object>>("Opened");
			var closedRegistration = TestServices.CreateSafeEventRegistration<Flyout, EventHandler<object>>("Closed");

			await TestServices.RunOnUIThread(() =>
			{
				openedRegistration.Attach(flyout, (s, e) =>
				{
					flyoutOpenedEvent.Set();
				});

				closedRegistration.Attach(flyout, (s, e) =>
				{
					flyoutClosedEvent.Set();
				});
			});

			await TestServices.RunOnUIThread(() =>
			{
				TestServices.LOG_OUTPUT("Show flyout");
				flyout.ShowAt(button);
			});
			await flyoutOpenedEvent.WaitForDefault();
			await TestServices.WindowHelper.WaitForIdle();

			bool handled = false;
			TestServices.LOG_OUTPUT("Dismiss flyout using Back button");
			handled = await TestServices.Utilities.InjectBackButtonPress();
			TestServices.VERIFY_IS_TRUE(handled);

			TestServices.LOG_OUTPUT("Waiting for flyout to close");
			await flyoutClosedEvent.WaitForDefault();
			await TestServices.WindowHelper.WaitForIdle();

			TestServices.LOG_OUTPUT("After closing a flyout, further back button presses should not get handled");
			handled = await TestServices.Utilities.InjectBackButtonPress();
			TestServices.VERIFY_IS_FALSE(handled);
		}
#endif

		private async Task<(Flyout flyout, Button button)> SetupBasicFlyoutTest()
		{
			Button button = null;
			Flyout flyout = null;
			var loadedEvent = new Event();
			var loadedRegistration = TestServices.CreateSafeEventRegistration<Grid, RoutedEventHandler>("Loaded");

			await TestServices.RunOnUIThread(() =>
			{
				var rootPanel = (Grid)(XamlReader.Load(
					"<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
					"      x:Name='root' Background='SlateBlue' Width='400' Height='200' VerticalAlignment='Top' HorizontalAlignment='Left'> " +
					"  <Button x:Name='button' Content='button.flyout' HorizontalAlignment='Left' FontSize='25' > " +
					"    <Button.Flyout> " +
					"      <Flyout Placement='Top'> " +
					"        <TextBlock FontSize='30' Text='BUTTON.FLYOUT' Margin='30' Foreground='DarkRed' x:Name='button_flyout_content'/> " +
					"      </Flyout> " +
					"    </Button.Flyout> " +
					"  </Button> " +
					"</Grid>"));

				TestServices.VERIFY_IS_NOT_NULL(rootPanel);
				loadedRegistration.Attach(rootPanel, (s, e) => { loadedEvent.Set(); });
				TestServices.WindowHelper.WindowContent = rootPanel;

				button = (Button)(rootPanel.FindName("button"));
				TestServices.VERIFY_IS_NOT_NULL(button);
				flyout = (Flyout)(button.Flyout);
				TestServices.VERIFY_IS_NOT_NULL(flyout);
			});

			await loadedEvent.WaitForDefault();
			await TestServices.WindowHelper.WaitForIdle();
			return (flyout, button);
		}

		[TestMethod]
		[DataRow(FlyoutPlacementMode.Top, HorizontalPosition.Center, VerticalPosition.BeyondTop)]
		[DataRow(FlyoutPlacementMode.Bottom, HorizontalPosition.Center, VerticalPosition.BeyondBottom)]
		[DataRow(FlyoutPlacementMode.Left, HorizontalPosition.BeyondLeft, VerticalPosition.Center)]
		[DataRow(FlyoutPlacementMode.Right, HorizontalPosition.BeyondRight, VerticalPosition.Center)]
		[DataRow(FlyoutPlacementMode.TopEdgeAlignedLeft, HorizontalPosition.LeftFlush, VerticalPosition.BeyondTop)]
		[DataRow(FlyoutPlacementMode.TopEdgeAlignedRight, HorizontalPosition.RightFlush, VerticalPosition.BeyondTop)]
		[DataRow(FlyoutPlacementMode.BottomEdgeAlignedLeft, HorizontalPosition.LeftFlush, VerticalPosition.BeyondBottom)]
		[DataRow(FlyoutPlacementMode.BottomEdgeAlignedRight, HorizontalPosition.RightFlush, VerticalPosition.BeyondBottom)]
		[DataRow(FlyoutPlacementMode.LeftEdgeAlignedTop, HorizontalPosition.BeyondLeft, VerticalPosition.TopFlush)]
		[DataRow(FlyoutPlacementMode.LeftEdgeAlignedBottom, HorizontalPosition.BeyondLeft, VerticalPosition.BottomFlush)]
		[DataRow(FlyoutPlacementMode.RightEdgeAlignedTop, HorizontalPosition.BeyondRight, VerticalPosition.TopFlush)]
		[DataRow(FlyoutPlacementMode.RightEdgeAlignedBottom, HorizontalPosition.BeyondRight, VerticalPosition.BottomFlush)]
		public async Task Check_Placement_All(
			FlyoutPlacementMode placementMode,
			HorizontalPosition horizontalPosition,
			VerticalPosition verticalPosition)
		{
			var (flyout, content) = CreateFlyout();

			flyout.Placement = placementMode;

			const double MarginValue = 97;
			const int TargetWidth = 88;
			var target = new Border
			{
				Margin = new Thickness(MarginValue),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Width = TargetWidth,
				Height = 23,
				Background = new SolidColorBrush(Colors.Red)
			};

			TestServices.WindowHelper.WindowContent = target;

			await TestServices.WindowHelper.WaitForLoaded(target);
			await TestServices.WindowHelper.WaitFor(() => target.ActualWidth == TargetWidth); // For some reason target is initially stretched on iOS

			try
			{
				FlyoutBase.SetAttachedFlyout(target, flyout);
				FlyoutBase.ShowAttachedFlyout(target);

				await TestServices.WindowHelper.WaitForLoaded(content);

				VerifyRelativeContentPosition(horizontalPosition, verticalPosition, content, MarginValue, target);
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(FlyoutPlacementMode.Top, HorizontalPosition.Center, VerticalPosition.BeyondTop)]
		[DataRow(FlyoutPlacementMode.Bottom, HorizontalPosition.Center, VerticalPosition.BeyondBottom)]
		[DataRow(FlyoutPlacementMode.Left, HorizontalPosition.BeyondLeft, VerticalPosition.Center)]
		[DataRow(FlyoutPlacementMode.Right, HorizontalPosition.BeyondRight, VerticalPosition.Center)]
		[DataRow(FlyoutPlacementMode.TopEdgeAlignedLeft, HorizontalPosition.LeftFlush, VerticalPosition.BeyondTop)]
		[DataRow(FlyoutPlacementMode.TopEdgeAlignedRight, HorizontalPosition.RightFlush, VerticalPosition.BeyondTop)]
		[DataRow(FlyoutPlacementMode.BottomEdgeAlignedLeft, HorizontalPosition.LeftFlush, VerticalPosition.BeyondBottom)]
		[DataRow(FlyoutPlacementMode.BottomEdgeAlignedRight, HorizontalPosition.RightFlush, VerticalPosition.BeyondBottom)]
		[DataRow(FlyoutPlacementMode.LeftEdgeAlignedTop, HorizontalPosition.BeyondLeft, VerticalPosition.TopFlush)]
		[DataRow(FlyoutPlacementMode.LeftEdgeAlignedBottom, HorizontalPosition.BeyondLeft, VerticalPosition.BottomFlush)]
		[DataRow(FlyoutPlacementMode.RightEdgeAlignedTop, HorizontalPosition.BeyondRight, VerticalPosition.TopFlush)]
		[DataRow(FlyoutPlacementMode.RightEdgeAlignedBottom, HorizontalPosition.BeyondRight, VerticalPosition.BottomFlush)]
		public async Task Check_Placement_All_WithPosition(
			FlyoutPlacementMode placementMode,
			HorizontalPosition horizontalPosition,
			VerticalPosition verticalPosition)
		{
			var (flyout, content) = CreateFlyout();
			var position = new Windows.Foundation.Point(50, 50);
			var options = new FlyoutShowOptions
			{
				Placement = placementMode,
				Position = position,
			};

			const double MarginValue = 97;
			const int TargetWidth = 88;
			var target = new Border
			{
				Margin = new Thickness(MarginValue),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Width = TargetWidth,
				Height = 23,
				Background = new SolidColorBrush(Colors.Red)
			};

			TestServices.WindowHelper.WindowContent = target;

			await TestServices.WindowHelper.WaitForLoaded(target);
			await TestServices.WindowHelper.WaitFor(() => target.ActualWidth == TargetWidth); // For some reason target is initially stretched on iOS

			try
			{
				flyout.ShowAt(target, options);

				await TestServices.WindowHelper.WaitForLoaded(content);

				VerifyRelativeContentPosition(position, horizontalPosition, verticalPosition, content, MarginValue, target);
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27357")]
		public async Task When_Shown_At_Point_Near_Left_Edge_Then_Nudged_Into_Window()
		{
			var content = new Border
			{
				Width = 200,
				Height = 40,
				Background = new SolidColorBrush(Colors.Tomato),
			};
			var flyout = new Flyout { Content = content };
#if WINAPPSDK
			flyout.ShouldConstrainToRootBounds = true;
#endif
			var target = new Border
			{
				Width = 100,
				Height = 100,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Background = new SolidColorBrush(Colors.Red),
			};

			TestServices.WindowHelper.WindowContent = target;
			await TestServices.WindowHelper.WaitForLoaded(target);

			try
			{
				// The test content isn't at the window's origin, so the point is made relative to the target to land 10px from the window's left edge.
				var targetOrigin = target.TransformToVisual(null).TransformPoint(default);
				flyout.ShowAt(target, new FlyoutShowOptions { Position = new Point(10 - targetOrigin.X, 200 - targetOrigin.Y) });
				await TestServices.WindowHelper.WaitForLoaded(content);

				FlyoutPresenter presenter = null;
				for (DependencyObject current = content; current is not null && presenter is null; current = VisualTreeHelper.GetParent(current))
				{
					presenter = current as FlyoutPresenter;
				}
				Assert.IsNotNull(presenter, "The flyout presenter was not found.");

				// The centered presenter would start about 90px before the left edge, WinUI nudges it into the window.
				await TestServices.WindowHelper.WaitFor(() => presenter.GetOnScreenBounds().Left >= -0.5, message: "The flyout was placed outside the window's left edge.");
			}
			finally
			{
				flyout.Hide();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		// WinUI's ResizeToFit: a flyout that fits on no side of its target is shrunk to the side with more room, inside the
		// window, and its content scrolls.
		[TestMethod]
		public async Task When_Flyout_Fits_On_No_Side_Then_Resized_Inside_Window()
		{
			var windowSize = TestServices.WindowHelper.XamlRoot.Size;
			var content = new Border
			{
				Width = 200,
				Height = windowSize.Height * 1.5,
				Background = new SolidColorBrush(Colors.Tomato),
			};
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.Top,
				Content = content,
				FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
				{
					Setters = { new Setter(FrameworkElement.MaxHeightProperty, windowSize.Height * 2) },
				},
			};
#if WINAPPSDK
			// Uno keeps flyouts inside the window. An unconstrained WinUI flyout gets its own window and is placed within the monitor.
			flyout.ShouldConstrainToRootBounds = true;

			// WinUI adds its FlyoutMargin once ResizeToFit filled the room below the target, so the flyout overflows the window's
			// bottom edge by that margin (only X and Y are clamped). Uno's ResizeToFit leaves room for the margin.
			const double overflow = 4;
#else
			const double overflow = 0;
#endif
			var button = new Button
			{
				Content = "Open",
				HorizontalAlignment = HorizontalAlignment.Stretch,
				VerticalAlignment = VerticalAlignment.Center,
			};

			TestServices.WindowHelper.WindowContent = button;
			await TestServices.WindowHelper.WaitForLoaded(button);

			try
			{
				flyout.ShowAt(button);
				await TestServices.WindowHelper.WaitForLoaded(content);

				FlyoutPresenter presenter = null;
				for (DependencyObject current = content; current is not null && presenter is null; current = VisualTreeHelper.GetParent(current))
				{
					presenter = current as FlyoutPresenter;
				}
				Assert.IsNotNull(presenter, "The flyout presenter was not found.");

				var buttonBounds = button.GetOnScreenBounds();
				try
				{
					await TestServices.WindowHelper.WaitFor(() =>
					{
						var bounds = presenter.GetOnScreenBounds();
						return bounds.Top >= -0.5
							&& bounds.Bottom <= windowSize.Height + overflow + 0.5
							&& bounds.Left >= -0.5
							&& bounds.Right <= windowSize.Width + 0.5
							&& (bounds.Bottom <= buttonBounds.Top + 0.5 || bounds.Top >= buttonBounds.Bottom - 0.5);
					});
				}
				catch (AssertFailedException)
				{
					Assert.Fail($"The flyout ({presenter.GetOnScreenBounds()}) was not shrunk inside the window ({windowSize}) next to its button ({buttonBounds}).");
				}

				var scrollViewer = FindDescendant<ScrollViewer>(presenter);
				Assert.IsNotNull(scrollViewer, "The presenter's ScrollViewer was not found.");
				await TestServices.WindowHelper.WaitFor(
					() => scrollViewer.ExtentHeight > scrollViewer.ViewportHeight + 1,
					message: "The flyout content must scroll once shrunk.");
			}
			finally
			{
				flyout.Hide();
			}

			static T FindDescendant<T>(DependencyObject element) where T : DependencyObject
			{
				for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
				{
					var child = VisualTreeHelper.GetChild(element, i);
					var found = child as T ?? FindDescendant<T>(child);
					if (found is not null)
					{
						return found;
					}
				}

				return null;
			}
		}

#if HAS_UNO
		// DisablePresenterResizing is internal, and CalendarDatePicker is the only control that calls it, as in WinUI.
		[TestMethod]
		[RequiresFullWindow]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23608")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Mobile)] // The presenter is measured against the window, which is larger than the visible area there.
		public async Task When_Resizing_Disabled_And_Taller_Than_Window_Then_Kept_Inside_Window()
		{
			var target = new Border { Width = 120, Height = 30, Background = new SolidColorBrush(Colors.Red) };
			TestServices.WindowHelper.WindowContent = target;
			await TestServices.WindowHelper.WaitForLoaded(target);

			var (flyout, lastItem) = CreateTallFlyout();
			flyout.DisablePresenterResizing();

			try
			{
				flyout.ShowAt(target);

				await TestServices.WindowHelper.WaitForLoaded(lastItem);
				await TestServices.WindowHelper.WaitForIdle();

				// Without resizing, the presenter isn't made smaller to fit next to its target. As in WinUI's TestAgainstLimitsAndPlace,
				// its position is kept within the available area, covering its target.
				var presenter = lastItem.FindFirstParent<FlyoutPresenter>();
				var visibleBounds = TestServices.WindowHelper.XamlRoot.VisualTree.VisibleBounds;
				NumberAssert.GreaterOrEqual(presenter.ActualHeight, visibleBounds.Height - 1);
				VerifyWithin(LayoutInformation.GetLayoutSlot(presenter), visibleBounds);
				VerifyArrangedAtMeasuredSize(presenter);
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23608")]
		public async Task When_CalendarDatePicker_Fits_On_No_Side_Then_Kept_Inside_Window()
		{
			// The calendar fits neither below the picker, beside it, nor above it, where there is no room at all.
			var xamlRoot = TestServices.WindowHelper.XamlRoot;
			var picker = new CalendarDatePicker
			{
				Width = xamlRoot.Size.Width,
				Height = xamlRoot.Size.Height - 100,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};
			TestServices.WindowHelper.WindowContent = picker;
			await TestServices.WindowHelper.WaitForLoaded(picker);

			try
			{
				picker.IsCalendarOpen = true;
				await TestServices.WindowHelper.WaitForIdle();

				var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot).FirstOrDefault(p => p.Child is FlyoutPresenter);
				Assert.IsNotNull(popup, "The calendar's flyout should be open.");
				var presenter = (FlyoutPresenter)popup.Child;
				await TestServices.WindowHelper.WaitForLoaded(presenter);
				await TestServices.WindowHelper.WaitForIdle();

				var visibleBounds = xamlRoot.VisualTree.VisibleBounds;
				if (presenter.ActualHeight > visibleBounds.Height)
				{
					Assert.Fail($"Test setup: the visible area ({visibleBounds.Height} tall) is shorter than the calendar ({presenter.ActualHeight} tall).");
				}

				// As in WinUI, the calendar isn't made smaller to fit the room below the picker. WinUI's calendar flyout isn't constrained to the
				// window, so it's placed within the monitor; a WinUI flyout constrained to the window is moved up into it, covering the picker.
				NumberAssert.Greater(presenter.ActualHeight, 100);
				VerifyArrangedAtMeasuredSize(presenter);
				VerifyWithin(presenter.GetOnScreenBounds(), visibleBounds);
			}
			finally
			{
				picker.IsCalendarOpen = false;
				await TestServices.WindowHelper.WaitForIdle();
			}
		}

		// A flyout whose presenter has no maximum height and whose content is half again as tall as the window.
		private static (Flyout Flyout, FrameworkElement LastItem) CreateTallFlyout()
		{
			const double ItemHeight = 40;
			var itemCount = (int)Math.Ceiling(TestServices.WindowHelper.XamlRoot.Size.Height * 1.5 / ItemHeight);
			var panel = new StackPanel();

			for (var i = 0; i < itemCount; i++)
			{
				panel.Children.Add(new Border
				{
					Width = 100,
					Height = ItemHeight,
					Background = new SolidColorBrush(i % 2 == 0 ? Colors.Green : Colors.Blue),
				});
			}

			var flyout = new Flyout
			{
				Content = panel,
				FlyoutPresenterStyle = new Style
				{
					TargetType = typeof(FlyoutPresenter),
					Setters = { new Setter(FrameworkElement.MaxHeightProperty, double.PositiveInfinity) },
				},
			};

			return (flyout, (FrameworkElement)panel.Children[itemCount - 1]);
		}

		// Checks that the bounds are within the area, give or take a physical pixel of rounding.
		private static void VerifyWithin(Rect bounds, Rect area)
		{
			var tolerance = 1 / TestServices.WindowHelper.XamlRoot.RasterizationScale;
			NumberAssert.GreaterOrEqual(bounds.Top, area.Top - tolerance);
			NumberAssert.GreaterOrEqual(bounds.Left, area.Left - tolerance);
			NumberAssert.LessOrEqual(bounds.Bottom, area.Bottom + tolerance);
			NumberAssert.LessOrEqual(bounds.Right, area.Right + tolerance);
		}

		// A presenter measured larger than the size it is arranged at is cut off instead of scrolling.
		private static void VerifyArrangedAtMeasuredSize(FrameworkElement presenter)
		{
			var slot = LayoutInformation.GetLayoutSlot(presenter);
			Assert.AreEqual(slot.Height, presenter.ActualHeight, delta: 1, $"Height arranged in slot {slot}");
			Assert.AreEqual(slot.Width, presenter.ActualWidth, delta: 1, $"Width arranged in slot {slot}");
		}
#endif

		// "Popup successfully fits left-aligned on Android - possibly because the status bar offset changes the layouting?"
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Android | RuntimeTestPlatforms.IOS | RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.TvOS)]
		public async Task When_Too_Large_For_Any_Fallback()
		{
			var target = new TextBlock
			{
				Text = "Anchor",
				VerticalAlignment = VerticalAlignment.Bottom
			};

			var stretchedTargetWrapper = new Border
			{
				MinHeight = 600,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Child = target
			};

			var windowHeight = ApplicationView.GetForCurrentView().VisibleBounds.Height;
			if (TestServices.WindowHelper.IsXamlIsland)
			{
				windowHeight = TestServices.WindowHelper.XamlRoot.Size.Height;
			}

			var flyoutContent = new Ellipse
			{
				Width = 90,
				Height = windowHeight * 1.5,
				Fill = new SolidColorBrush(Colors.Tomato)
			};

			var presenterStyle = new Style
			{
				TargetType = typeof(FlyoutPresenter),
				Setters =
				{
					new Setter(FrameworkElement.MaxHeightProperty, windowHeight*1.7)
				}
			};

			var flyout = new Flyout
			{
				FlyoutPresenterStyle = presenterStyle,
				Content = flyoutContent,
				Placement = FlyoutPlacementMode.Top
			};

			TestServices.WindowHelper.WindowContent = stretchedTargetWrapper;

			await TestServices.WindowHelper.WaitForLoaded(target);

			try
			{
				FlyoutBase.SetAttachedFlyout(target, flyout);
				FlyoutBase.ShowAttachedFlyout(target);

				await TestServices.WindowHelper.WaitForLoaded(flyoutContent);

				var contentScreenBounds = flyoutContent.GetOnScreenBounds();
				var contentCenter = contentScreenBounds.GetCenter();
				var targetScreenBounds = target.GetOnScreenBounds();
				var targetCenter = targetScreenBounds.GetCenter();

				var presenter = await TestServices.WindowHelper.WaitForNonNull(() => flyoutContent.FindFirstParent<FlyoutPresenter>());

				VerifyRelativeContentPosition(HorizontalPosition.Center,
					VerticalPosition.BeyondTop,
					presenter, // The content itself is in a ScrollViewer and its bounds will exceed the visible area
					0,
					target
				);
			}
			finally
			{
				flyout.Hide();
			}

		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(FlyoutPlacementMode.Top, HorizontalPosition.Center, VerticalPosition.BeyondTop)]
		[DataRow(FlyoutPlacementMode.Bottom, HorizontalPosition.Center, VerticalPosition.BeyondBottom)]
		[DataRow(FlyoutPlacementMode.Left, HorizontalPosition.BeyondLeft, VerticalPosition.Center)]
		[DataRow(FlyoutPlacementMode.Right, HorizontalPosition.BeyondRight, VerticalPosition.Center)]
		[DataRow(FlyoutPlacementMode.TopEdgeAlignedLeft, HorizontalPosition.LeftFlush, VerticalPosition.BeyondTop)]
		[DataRow(FlyoutPlacementMode.TopEdgeAlignedRight, HorizontalPosition.RightFlush, VerticalPosition.BeyondTop)]
		[DataRow(FlyoutPlacementMode.BottomEdgeAlignedLeft, HorizontalPosition.LeftFlush, VerticalPosition.BeyondBottom)]
		[DataRow(FlyoutPlacementMode.BottomEdgeAlignedRight, HorizontalPosition.RightFlush, VerticalPosition.BeyondBottom)]
		[DataRow(FlyoutPlacementMode.LeftEdgeAlignedTop, HorizontalPosition.BeyondLeft, VerticalPosition.TopFlush)]
		[DataRow(FlyoutPlacementMode.LeftEdgeAlignedBottom, HorizontalPosition.BeyondLeft, VerticalPosition.BottomFlush)]
		[DataRow(FlyoutPlacementMode.RightEdgeAlignedTop, HorizontalPosition.BeyondRight, VerticalPosition.TopFlush)]
		[DataRow(FlyoutPlacementMode.RightEdgeAlignedBottom, HorizontalPosition.BeyondRight, VerticalPosition.BottomFlush)]
		public async Task Check_Placement_All_MenuFlyout(
			FlyoutPlacementMode placementMode,
			HorizontalPosition horizontalPosition,
			VerticalPosition verticalPosition)
		{
			var flyout = CreateBasicMenuFlyout();

			flyout.Placement = placementMode;

			const double MarginValue = 97;
			const int TargetWidth = 88;
			var target = new Border
			{
				Margin = new Thickness(MarginValue),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Width = TargetWidth,
				Height = 23,
				Background = new SolidColorBrush(Colors.Red)
			};

			TestServices.WindowHelper.WindowContent = target;

			await TestServices.WindowHelper.WaitForLoaded(target);
			await TestServices.WindowHelper.WaitFor(() => target.ActualWidth == TargetWidth); // For some reason target is initially stretched on iOS

			try
			{
				FlyoutBase.SetAttachedFlyout(target, flyout);
				FlyoutBase.ShowAttachedFlyout(target);

				var presenter = flyout.Presenter;

				await TestServices.WindowHelper.WaitForLoaded(presenter);

				var content = presenter.FindFirstDescendant<ScrollViewer>();

				VerifyRelativeContentPosition(horizontalPosition, verticalPosition, content, MarginValue, target);
			}
			finally
			{
				flyout.Hide();
			}
		}

#if HAS_UNO // For macOS, see https://github.com/unoplatform/uno/issues/626 
		[TestMethod]
		[RunsOnUIThread]
		public async Task Test_Flyout_Binding()
		{

			var (flyout, content) = CreateFlyoutWithBinding();

			var buttonA = new Button()
			{
				Content = "Button A",
				Flyout = flyout,
				DataContext = "My Data Context",
			};

			TestServices.WindowHelper.WindowContent = buttonA;

			await TestServices.WindowHelper.WaitForLoaded(buttonA);

			buttonA.RaiseClick();

			await TestServices.WindowHelper.WaitForLoaded(content);

			var stackPanel = content as StackPanel;
			Assert.AreEqual("My Data Context", (stackPanel.Children[0] as TextBlock).Text);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task Test_Flyout_Binding_In_MenuFlyoutItem()
		{
			var menuBar = new MenuBar();
			var menuBarItem = new MenuBarItem();
			var menuFlyoutItem = new MenuFlyoutItem();

			menuFlyoutItem.SetBinding(MenuFlyoutItem.TextProperty, new Binding { Path = "." });

			menuBar.Items.Add(menuBarItem);
			menuBarItem.Items.Add(menuFlyoutItem);

			menuBar.DataContext = "42";

			TestServices.WindowHelper.WindowContent = menuBar;

			await TestServices.WindowHelper.WaitForLoaded(menuBar);

			menuBarItem.Invoke();

			await TestServices.WindowHelper.WaitForLoaded(menuFlyoutItem);

			Assert.AreEqual("42", menuFlyoutItem.Text);

			menuBarItem.CloseMenuFlyout();
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task Test_Flyout_Binding_With_SetAttachedFlyout()
		{
			Border b1 = new()
			{
				DataContext = "41",
				Width = 10,
				Height = 10,
			};
			Border b2 = new()
			{
				DataContext = "42",
				Width = 10,
				Height = 10,
			};

			var stackPanel = new StackPanel()
			{
				Children = { b1, b2 }
			};

			TestServices.WindowHelper.WindowContent = stackPanel;
			await TestServices.WindowHelper.WaitForLoaded(stackPanel);

			var tb = new TextBlock() { Tag = "SUT" };
			const string EmptyPath =
#if HAS_UNO
				".";
#else
				"";
#endif
			tb.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath(EmptyPath) });
			var SUT = new Flyout
			{
				Content = tb
			};

			FlyoutBase.SetAttachedFlyout(b1, SUT);
			FlyoutBase.SetAttachedFlyout(b2, SUT);

			FlyoutBase.ShowAttachedFlyout(b1);
			await TestServices.WindowHelper.WaitForLoaded(tb);
			Assert.AreEqual("41", tb.Text);
			SUT.Hide();

			await TestServices.WindowHelper.WaitForIdle();

			FlyoutBase.ShowAttachedFlyout(b2);
			await TestServices.WindowHelper.WaitForLoaded(tb);
			Assert.AreEqual("42", tb.Text);
			SUT.Hide();
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Flyout_Content_Takes_Focus()
		{
			var stackPanel = new StackPanel();
			var button = new Button() { Content = "Flyout owner" };
			stackPanel.Children.Add(button);
			TestServices.WindowHelper.WindowContent = stackPanel;
			await TestServices.WindowHelper.WaitForIdle();

			var flyout = new Flyout();
			var flyoutButton = new Button() { Content = "Flyout content" };
			flyout.Content = flyoutButton;
			FlyoutBase.SetAttachedFlyout(button, flyout);
			button.Focus(FocusState.Pointer);

			Assert.AreEqual(button, FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot));

			FlyoutBase.ShowAttachedFlyout(button);
			flyoutButton.Focus(FocusState.Pointer);
			await TestServices.WindowHelper.WaitForIdle();

			var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(flyoutButton.XamlRoot)[0];

			Assert.AreEqual(Visibility.Visible, popup.Visibility);
			Assert.AreNotEqual(button, FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot));

			flyout.Hide();
			await TestServices.WindowHelper.WaitForIdle();

			// The visibility of the popup remains on, but it's closed.
			Assert.AreEqual(Visibility.Visible, popup.Visibility);
			Assert.AreEqual(button, FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot));

			TestServices.WindowHelper.WindowContent = null;
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Flyout_Has_Focusable_Child()
		{
			var stackPanel = new StackPanel();
			var button = new Button() { Content = "Flyout owner" };
			stackPanel.Children.Add(button);
			TestServices.WindowHelper.WindowContent = stackPanel;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitForLoaded(button);

			var flyout = new Flyout();
			var flyoutButton = new Button() { Content = "Flyout content" };
			flyout.Content = flyoutButton;
			FlyoutBase.SetAttachedFlyout(button, flyout);
			button.Focus(FocusState.Pointer);

			Assert.AreEqual(button, FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot));

			FlyoutBase.ShowAttachedFlyout(button);
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitForLoaded(flyoutButton);

			Assert.AreEqual(flyoutButton, FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot));

			flyout.Hide();
			await TestServices.WindowHelper.WaitForIdle();

			TestServices.WindowHelper.WindowContent = null;
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_PlacementTarget_Binding()
		{
			if (TestServices.WindowHelper.IsXamlIsland)
			{
				Assert.Inconclusive($"Not supported under XAML islands yet https://github.com/unoplatform/uno/issues/8978");
			}

			var SUT = new When_PlacementTarget_Binding();
			TestServices.WindowHelper.WindowContent = SUT;
			await TestServices.WindowHelper.WaitForLoaded(SUT);

			try
			{
				SUT.DataContext = 42;

				Assert.AreEqual(SUT.DataContext, SUT.myButton.Content);

				SUT.contextFlyout.ShowAt(SUT.myButton);

				await TestServices.WindowHelper.WaitForIdle();

				Assert.AreEqual(SUT.DataContext, SUT.myButton.Content);
			}
			finally
			{
#if HAS_UNO
				SUT.contextFlyout.Hide();
#endif
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public void When_Hide_Always_Closing()
		{
			Flyout flyout = new Flyout();
			var closingCalled = false;
			flyout.Closing += (sender, args) => closingCalled = true;

			flyout.Hide();
			Assert.IsTrue(closingCalled);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Opening_Canceled()
		{

			Flyout flyout = new Flyout();
			try
			{
				var button = new Button()
				{
					Content = "Test"
				};
				TestServices.WindowHelper.WindowContent = button;
				await TestServices.WindowHelper.WaitForIdle();


				var innerBorder = new Border()
				{
					Width = 100,
					Height = 100
				};
				flyout.Content = innerBorder;
				flyout.Opening += (sender, args) => ((Flyout)sender).Hide();
				flyout.ShowAt(button);

				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsFalse(flyout.IsOpen);
				Assert.IsFalse(innerBorder.IsLoaded);
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Opening_And_Closing_Canceled()
		{
			Flyout flyout = new Flyout();
			bool cancelClosing = true;
			try
			{
				var button = new Button()
				{
					Content = "Test"
				};
				TestServices.WindowHelper.WindowContent = button;
				await TestServices.WindowHelper.WaitForIdle();


				var innerBorder = new Border()
				{
					Width = 100,
					Height = 100
				};
				flyout.Content = innerBorder;
				flyout.Opening += (sender, args) => ((Flyout)sender).Hide();

				void OnClosing(object sender, FlyoutBaseClosingEventArgs args)
				{
					args.Cancel = cancelClosing;
				}
				flyout.Closing += OnClosing;
				flyout.ShowAt(button);

				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsTrue(flyout.IsOpen);
				Assert.IsTrue(innerBorder.IsLoaded);
			}
			finally
			{
				cancelClosing = false;
				flyout.Hide();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Opening_And_Closing_Nested_Flyouts()
		{
			var flyout1 = new Flyout();
			var flyout2 = new Flyout();
			var flyout3 = new Flyout();
			var flyout4 = new Flyout();
			var flyout5 = new Flyout();
			try
			{
				var button1 = new Button
				{
					Content = "button1",
					Flyout = flyout1
				};

				var button2 = new Button
				{
					Content = "button2",
					Flyout = flyout2
				};

				var button3 = new Button
				{
					Content = "button3",
					Flyout = flyout3
				};

				var button4 = new Button
				{
					Content = "button4",
					Flyout = flyout4
				};

				var button5 = new Button
				{
					Content = "button5",
					Flyout = flyout5
				};

				flyout1.Content = button2;
				flyout2.Content = button3;
				flyout3.Content = button4;
				flyout4.Content = button5;
				flyout5.Content = new TextBox { Text = "text" };

				var output = "";

				flyout1.Closing += (_, args) => output += $"closing1 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";
				flyout2.Closing += (_, args) => output += $"closing2 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";
				flyout3.Closing += (_, args) => output += $"closing3 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";
				flyout4.Closing += (_, args) => output += $"closing4 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";
				flyout5.Closing += (_, args) => output += $"closing5 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";

				flyout1.Closed += (_, _) => output += $"closed1 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()}\n";
				flyout2.Closed += (_, _) => output += $"closed2 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()}\n";
				flyout3.Closed += (_, _) => output += $"closed3 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()}\n";
				flyout4.Closed += (_, _) => output += $"closed4 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()}\n";
				flyout5.Closed += (_, _) => output += $"closed5 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()}\n";

				await UITestHelper.Load(button1);

				var xamlRoot = button1.XamlRoot;
				Assert.IsNotNull(xamlRoot);
				Assert.AreEqual(TestServices.WindowHelper.XamlRoot, xamlRoot);
				flyout1.XamlRoot = xamlRoot;
				flyout2.XamlRoot = xamlRoot;
				flyout3.XamlRoot = xamlRoot;
				flyout4.XamlRoot = xamlRoot;
				flyout5.XamlRoot = xamlRoot;

				flyout1.ShowAt(button1);
				await TestServices.WindowHelper.WaitForLoaded(button2);
				flyout2.ShowAt(button2);
				await TestServices.WindowHelper.WaitForLoaded(button3);
				flyout3.ShowAt(button3);
				await TestServices.WindowHelper.WaitForLoaded(button4);
				flyout4.ShowAt(button4);
				await TestServices.WindowHelper.WaitForLoaded(button5);
				flyout5.ShowAt(button5);
				await TestServices.WindowHelper.WaitForIdle();

				flyout1.Hide();
				await TestServices.WindowHelper.WaitForIdle();

#if UNO_HAS_ENHANCED_LIFECYCLE
				var expected =
				"""
				closing1 True True True True True True True True True True False
				closing2 True True True True True True True True True True False
				closing3 True True True True True True True True True True False
				closing4 True True True True True True True True True True False
				closing5 True True True True True True True True True True False
				closed1 False False False False False 
				closing3 False False False False False  False
				closing4 False False False False False  False
				closing5 False False False False False  False
				closed2 False False False False False 
				closing4 False False False False False  False
				closing5 False False False False False  False
				closed3 False False False False False 
				closing5 False False False False False  False
				closed4 False False False False False 
				closed5 False False False False False 

				""";
#elif HAS_UNO
				var expected =
				"""
				closing1 True True True True True True True True True True False
				closing2 True True True True True True True True True True False
				closing3 True True True True True True True True True True False
				closing4 True True True True True True True True True True False
				closing5 True True True True True True True True True True False
				closed1 False False False False False 
				closing2 False False False False False  False
				closing3 False False False False False  False
				closing4 False False False False False  False
				closing5 False False False False False  False
				closed2 False False False False False 
				closing3 False False False False False  False
				closing4 False False False False False  False
				closing5 False False False False False  False
				closed3 False False False False False 
				closing4 False False False False False  False
				closing5 False False False False False  False
				closed4 False False False False False 
				closing5 False False False False False  False
				closed5 False False False False False 

				""";
#else
				var expected =
				"""
				closing1 True True True True True True True True True True False
				closing2 True True True True True True True True True True False
				closing3 True True True True True True True True True True False
				closing4 True True True True True True True True True True False
				closing5 True True True True True True True True True True False
				closed5 False False False False False 

				""";
#endif

				Assert.AreEqual(expected.Replace("\r\n", "\n"), output);
			}
			finally
			{
				flyout1.Hide();
				flyout2.Hide();
				flyout3.Hide();
				flyout4.Hide();
				flyout5.Hide();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Opening_And_Closing_Nested_Flyouts_Not_Open()
		{
			var flyout1 = new Flyout();
			var flyout2 = new Flyout();
			try
			{
				var button1 = new Button
				{
					Content = "button1",
					Flyout = flyout1
				};

				var button2 = new Button
				{
					Content = "button2",
					Flyout = flyout2
				};

				flyout1.Content = button2;
				flyout2.Content = new TextBox { Text = "text" };

				var output = "";

				flyout1.Closing += (_, args) => output += $"closing1 {flyout1.IsOpen} {flyout2.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";
				flyout2.Closing += (_, args) => output += $"closing2 {flyout1.IsOpen} {flyout2.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";

				flyout1.Closed += (_, _) => output += $"closed1 {flyout1.IsOpen} {flyout2.IsOpen} {GetAllIsOpens()}\n";
				flyout2.Closed += (_, _) => output += $"closed2 {flyout1.IsOpen} {flyout2.IsOpen} {GetAllIsOpens()}\n";

				TestServices.WindowHelper.WindowContent = button1;
				await TestServices.WindowHelper.WaitForIdle();

				var xamlRoot = button1.XamlRoot;
				Assert.IsNotNull(xamlRoot);
				Assert.AreEqual(TestServices.WindowHelper.XamlRoot, xamlRoot);
				flyout1.XamlRoot = xamlRoot;
				flyout2.XamlRoot = xamlRoot;

				flyout1.ShowAt(button1);
				await TestServices.WindowHelper.WaitForIdle();

				// flyout2 is not open, so Closing should NOT be invoked.

				flyout1.Hide();
				await TestServices.WindowHelper.WaitForIdle();

				var expected =
				"""
				closing1 True False True False
				closed1 False False 

				""";

				Assert.AreEqual(expected.Replace("\r\n", "\n"), output);
			}
			finally
			{
				flyout1.Hide();
				flyout2.Hide();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[Ignore("Fails")]
		public async Task When_Opening_And_Closing_Nested_Flyouts_Canceled()
		{
			var flyout1 = new Flyout();
			var flyout2 = new Flyout();
			var flyout3 = new Flyout();
			var flyout4 = new Flyout();
			var flyout5 = new Flyout();
			var cancel = true;
			try
			{
				var button1 = new Button
				{
					Content = "button1",
					Flyout = flyout1
				};

				var button2 = new Button
				{
					Content = "button2",
					Flyout = flyout2
				};

				var button3 = new Button
				{
					Content = "button3",
					Flyout = flyout3
				};

				var button4 = new Button
				{
					Content = "button4",
					Flyout = flyout4
				};

				var button5 = new Button
				{
					Content = "button5",
					Flyout = flyout5
				};

				flyout1.Content = button2;
				flyout2.Content = button3;
				flyout3.Content = button4;
				flyout4.Content = button5;
				flyout5.Content = new TextBox { Text = "text" };

				var output = "";

				flyout1.Closing += (_, args) => output += $"closing1 {flyout1.IsOpen} {flyout1.IsOpen} {flyout1.IsOpen} {flyout1.IsOpen} {flyout1.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";
				flyout2.Closing += (_, args) => output += $"closing2 {flyout2.IsOpen} {flyout2.IsOpen} {flyout2.IsOpen} {flyout2.IsOpen} {flyout2.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";
				flyout3.Closing += (_, args) =>
				{
					output += $"closing3 {flyout3.IsOpen} {flyout3.IsOpen} {flyout3.IsOpen} {flyout3.IsOpen} {flyout3.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";
					args.Cancel = cancel;
				};
				flyout4.Closing += (_, args) => output += $"closing4 {flyout4.IsOpen} {flyout4.IsOpen} {flyout4.IsOpen} {flyout4.IsOpen} {flyout4.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";
				flyout5.Closing += (_, args) => output += $"closing5 {flyout5.IsOpen} {flyout5.IsOpen} {flyout5.IsOpen} {flyout5.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()} {args.Cancel}\n";

				flyout1.Closed += (_, _) => output += $"closed1 {flyout1.IsOpen} {flyout1.IsOpen} {flyout1.IsOpen} {flyout1.IsOpen} {flyout1.IsOpen} {GetAllIsOpens()}\n";
				flyout2.Closed += (_, _) => output += $"closed2 {flyout2.IsOpen} {flyout2.IsOpen} {flyout2.IsOpen} {flyout2.IsOpen} {flyout2.IsOpen} {GetAllIsOpens()}\n";
				flyout3.Closed += (_, _) => output += $"closed3 {flyout3.IsOpen} {flyout3.IsOpen} {flyout3.IsOpen} {flyout3.IsOpen} {flyout3.IsOpen} {GetAllIsOpens()}\n";
				flyout4.Closed += (_, _) => output += $"closed4 {flyout4.IsOpen} {flyout4.IsOpen} {flyout4.IsOpen} {flyout4.IsOpen} {flyout4.IsOpen} {GetAllIsOpens()}\n";
				flyout5.Closed += (_, _) => output += $"closed5 {flyout5.IsOpen} {flyout5.IsOpen} {flyout5.IsOpen} {flyout5.IsOpen} {flyout5.IsOpen} {GetAllIsOpens()}\n";

				TestServices.WindowHelper.WindowContent = button1;
				await TestServices.WindowHelper.WaitForIdle();

				var xamlRoot = button1.XamlRoot;
				Assert.IsNotNull(xamlRoot);
				Assert.AreEqual(TestServices.WindowHelper.XamlRoot, xamlRoot);
				flyout1.XamlRoot = xamlRoot;
				flyout2.XamlRoot = xamlRoot;
				flyout3.XamlRoot = xamlRoot;
				flyout4.XamlRoot = xamlRoot;
				flyout5.XamlRoot = xamlRoot;

				flyout1.ShowAt(button1);
				await TestServices.WindowHelper.WaitForIdle();
				flyout2.ShowAt(button2);
				await TestServices.WindowHelper.WaitForIdle();
				flyout3.ShowAt(button3);
				await TestServices.WindowHelper.WaitForIdle();
				flyout4.ShowAt(button4);
				await TestServices.WindowHelper.WaitForIdle();
				flyout5.ShowAt(button5);
				await TestServices.WindowHelper.WaitForIdle();

				flyout1.Hide();
				await TestServices.WindowHelper.WaitForIdle();

				var expected =
				"""
				closing1 True True True True True True True True True True False
				closing2 True True True True True True True True True True False
				closing3 True True True True True True True True True True False
				closed1 False False False False False True True True
				closing2 False False False False False True True True False
				closing3 True True True True True True True True False
				closed2 False False False False False True True True
				closing3 True True True True True True True True False

				""";

				Assert.AreEqual(expected.Replace("\r\n", "\n"), output);
			}
			finally
			{
				cancel = false;
				flyout1.Hide();
				flyout2.Hide();
				flyout3.Hide();
				flyout4.Hide();
				flyout5.Hide();
			}
		}

		//#if HAS_UNO
		//		[TestMethod]
		//		[RunsOnUIThread]
		//		public async Task When_Window_Unfocused()
		//		{
		//			var flyout1 = new Flyout();
		//			try
		//			{
		//				var button1 = new Button
		//				{
		//					Content = "button1",
		//					Flyout = flyout1
		//				};

		//				flyout1.Content = new TextBox { Text = "text" };

		//				var output = "";

		//				flyout1.Closing += (_, args) => output += $"closing1 {flyout1.IsOpen} {args.Cancel}\n";
		//				flyout1.Closed += (_, _) => output += $"closed1 {flyout1.IsOpen}\n";

		//				TestServices.WindowHelper.WindowContent = button1;
		//				await TestServices.WindowHelper.WaitForIdle();

		//				flyout1.ShowAt(button1);
		//				await TestServices.WindowHelper.WaitForIdle();

		//				Window.Current.OnNativeActivated(CoreWindowActivationState.Deactivated);
		//				await TestServices.WindowHelper.WaitForIdle();

		//				var expected =
		//				"""
		//				closing1 True False
		//				closed1 False

		//				""";

		//				Assert.AreEqual(expected.Replace("\r\n", "\n"), output);
		//			}
		//			finally
		//			{
		//				Window.Current.OnNativeActivated(CoreWindowActivationState.CodeActivated);
		//				flyout1.Hide();
		//			}
		//		}

		//#if __SKIA__ || __WASM__
		//		[TestMethod]
		//		[RunsOnUIThread]
		//		public async Task When_Window_Resized()
		//		{
		//			var flyout1 = new Flyout();
		//			try
		//			{
		//				var button1 = new Button
		//				{
		//					Content = "button1",
		//					Flyout = flyout1
		//				};

		//				flyout1.Content = new TextBox { Text = "text" };

		//				var output = "";

		//				flyout1.Closing += (_, args) => output += $"closing1 {flyout1.IsOpen} {args.Cancel}\n";
		//				flyout1.Closed += (_, _) => output += $"closed1 {flyout1.IsOpen}\n";

		//				TestServices.WindowHelper.WindowContent = button1;
		//				await TestServices.WindowHelper.WaitForIdle();

		//				flyout1.ShowAt(button1);
		//				await TestServices.WindowHelper.WaitForIdle();

		//				Window.Current.OnNativeSizeChanged(Window.Current.Bounds.Size.Add(new Size(0.0001, 0)));
		//				await TestServices.WindowHelper.WaitForIdle();

		//				var expected =
		//				"""
		//				closing1 True False
		//				closed1 False

		//				""";

		//				Assert.AreEqual(expected.Replace("\r\n", "\n"), output);
		//			}
		//			finally
		//			{
		//				Window.Current.OnNativeSizeChanged(Window.Current.Bounds.Size.Subtract(new Size(0.0001, 0)));
		//				flyout1.Hide();
		//			}
		//		}
		//#endif

		//		[TestMethod]
		//		[RunsOnUIThread]
		//		public async Task When_Window_Unfocused_Canceled()
		//		{
		//			var flyout1 = new Flyout();
		//			var cancel = true;
		//			try
		//			{
		//				var button1 = new Button
		//				{
		//					Content = "button1",
		//					Flyout = flyout1
		//				};

		//				flyout1.Content = new TextBox { Text = "text" };

		//				var output = "";

		//				flyout1.Closing += (_, args) =>
		//				{
		//					output += $"closing1 {flyout1.IsOpen} {args.Cancel}\n";
		//					args.Cancel = cancel;
		//				};
		//				flyout1.Closed += (_, _) => output += $"closed1 {flyout1.IsOpen}\n";

		//				TestServices.WindowHelper.WindowContent = button1;
		//				await TestServices.WindowHelper.WaitForIdle();

		//				flyout1.ShowAt(button1);
		//				await TestServices.WindowHelper.WaitForIdle();

		//				Window.Current.OnNativeActivated(CoreWindowActivationState.Deactivated);
		//				await TestServices.WindowHelper.WaitForIdle();

		//				var expected =
		//					"""
		//					closing1 True False

		//					""";

		//				Assert.AreEqual(expected.Replace("\r\n", "\n"), output);
		//			}
		//			finally
		//			{
		//				cancel = false;
		//				Window.Current.OnNativeActivated(CoreWindowActivationState.CodeActivated);
		//				flyout1.Hide();
		//			}
		//		}

		//#if __SKIA__ || __WASM__
		//		[TestMethod]
		//		[RunsOnUIThread]
		//		public async Task When_Window_Resized_Canceled()
		//		{
		//			var flyout1 = new Flyout();
		//			var cancel = true;
		//			try
		//			{
		//				var button1 = new Button
		//				{
		//					Content = "button1",
		//					Flyout = flyout1
		//				};

		//				flyout1.Content = new TextBox { Text = "text" };

		//				var output = "";

		//				flyout1.Closing += (_, args) =>
		//				{
		//					output += $"closing1 {flyout1.IsOpen} {args.Cancel}\n";
		//					args.Cancel = cancel;
		//				};
		//				flyout1.Closed += (_, _) => output += $"closed1 {flyout1.IsOpen}\n";

		//				TestServices.WindowHelper.WindowContent = button1;
		//				await TestServices.WindowHelper.WaitForIdle();

		//				flyout1.ShowAt(button1);
		//				await TestServices.WindowHelper.WaitForIdle();

		//				Window.Current.OnNativeSizeChanged(Window.Current.Bounds.Size.Add(new Size(0.0001, 0)));
		//				await TestServices.WindowHelper.WaitForIdle();

		//				var expected =
		//					"""
		//					closing1 True False

		//					""";

		//				Assert.AreEqual(expected.Replace("\r\n", "\n"), output);
		//			}
		//			finally
		//			{
		//				Window.Current.OnNativeSizeChanged(Window.Current.Bounds.Size.Subtract(new Size(0.0001, 0)));
		//				cancel = false;
		//				flyout1.Hide();
		//			}
		//		}
		//#endif

		//		[TestMethod]
		//		[RunsOnUIThread]
		//		public async Task When_Window_Unfocused_Nested_Flyouts()
		//		{
		//			var flyout1 = new Flyout();
		//			var flyout2 = new Flyout();
		//			var flyout3 = new Flyout();
		//			var flyout4 = new Flyout();
		//			var flyout5 = new Flyout();
		//			try
		//			{
		//				var button1 = new Button
		//				{
		//					Content = "button1",
		//					Flyout = flyout1
		//				};

		//				var button2 = new Button
		//				{
		//					Content = "button2",
		//					Flyout = flyout2
		//				};

		//				var button3 = new Button
		//				{
		//					Content = "button3",
		//					Flyout = flyout3
		//				};

		//				var button4 = new Button
		//				{
		//					Content = "button4",
		//					Flyout = flyout4
		//				};

		//				var button5 = new Button
		//				{
		//					Content = "button5",
		//					Flyout = flyout5
		//				};

		//				flyout1.Content = button2;
		//				flyout2.Content = button3;
		//				flyout3.Content = button4;
		//				flyout4.Content = button5;
		//				flyout5.Content = new TextBox { Text = "text" };

		//				var output = "";

		//				flyout1.Closing += (_, args) => output += $"closing1 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout1)} {args.Cancel}\n";
		//				flyout2.Closing += (_, args) => output += $"closing2 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout2)} {args.Cancel}\n";
		//				flyout3.Closing += (_, args) => output += $"closing3 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout3)} {args.Cancel}\n";
		//				flyout4.Closing += (_, args) => output += $"closing4 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout4)} {args.Cancel}\n";
		//				flyout5.Closing += (_, args) => output += $"closing5 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout5)} {args.Cancel}\n";

		//				flyout1.Closed += (_, _) => output += $"closed1 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout1)}\n";
		//				flyout2.Closed += (_, _) => output += $"closed2 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout2)}\n";
		//				flyout3.Closed += (_, _) => output += $"closed3 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout3)}\n";
		//				flyout4.Closed += (_, _) => output += $"closed4 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout4)}\n";
		//				flyout5.Closed += (_, _) => output += $"closed5 {flyout1.IsOpen} {flyout2.IsOpen} {flyout3.IsOpen} {flyout4.IsOpen} {flyout5.IsOpen} {GetAllIsOpens(flyout5)}\n";

		//				TestServices.WindowHelper.WindowContent = button1;
		//				await TestServices.WindowHelper.WaitForIdle();

		//				flyout1.ShowAt(button1);
		//				await TestServices.WindowHelper.WaitForIdle();
		//				flyout2.ShowAt(button2);
		//				await TestServices.WindowHelper.WaitForIdle();
		//				flyout3.ShowAt(button3);
		//				await TestServices.WindowHelper.WaitForIdle();
		//				flyout4.ShowAt(button4);
		//				await TestServices.WindowHelper.WaitForIdle();
		//				flyout5.ShowAt(button5);
		//				await TestServices.WindowHelper.WaitForIdle();

		//				Window.Current.OnNativeActivated(CoreWindowActivationState.Deactivated);
		//				await TestServices.WindowHelper.WaitForIdle();

		//				var expected =
		//				"""
		//				closing5 True True True True True True True True True True False
		//				closing4 True True True True False True True True True False
		//				closing5 True True True True False True True True True False
		//				closing3 True True True False False True True True False
		//				closing4 True True True False False True True True False
		//				closing5 True True True False False True True True False
		//				closing2 True True False False False True True False
		//				closing3 True True False False False True True False
		//				closing4 True True False False False True True False
		//				closing5 True True False False False True True False
		//				closing1 True False False False False True False
		//				closing2 True False False False False True False
		//				closing3 True False False False False True False
		//				closing4 True False False False False True False
		//				closing5 True False False False False True False
		//				closed1 False False False False False 
		//				closing2 False False False False False  False
		//				closing3 False False False False False  False
		//				closing4 False False False False False  False
		//				closing5 False False False False False  False
		//				closed2 False False False False False 
		//				closing3 False False False False False  False
		//				closing4 False False False False False  False
		//				closing5 False False False False False  False
		//				closed3 False False False False False 
		//				closing4 False False False False False  False
		//				closing5 False False False False False  False
		//				closed4 False False False False False 
		//				closing5 False False False False False  False
		//				closed5 False False False False False 

		//				""";

		//				Assert.AreEqual(expected.Replace("\r\n", "\n"), output);
		//			}
		//			finally
		//			{
		//				Window.Current.OnNativeActivated(CoreWindowActivationState.CodeActivated);
		//				flyout1.Hide();
		//				flyout2.Hide();
		//				flyout3.Hide();
		//				flyout4.Hide();
		//				flyout5.Hide();
		//			}
		//		}
		//#endif

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Opening_XamlRootIsSet()
		{
			var flyout = new Flyout();
			try
			{
				var host = new Button() { Content = "Asd" };
				TestServices.WindowHelper.WindowContent = host;
				await TestServices.WindowHelper.WaitForIdle();
				await TestServices.WindowHelper.WaitForLoaded(host);

				var capture = default(XamlRoot);

				flyout.Opening += (s, e) => capture = (s as Flyout).XamlRoot;

				flyout.ShowAt(host);
				await TestServices.WindowHelper.WaitForIdle();
				await TestServices.WindowHelper.WaitForIdle();
				flyout.Hide();

				Assert.AreEqual(host.XamlRoot, capture, "Flyout did not inherit the XamlRoot from its placementTarget.");
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		public async Task When_Button_ContextFlyout_XamlRoot()
		{
			var flyout = new Flyout();
			var host = new Button() { Content = "Asd" };
			host.ContextFlyout = flyout;
			TestServices.WindowHelper.WindowContent = host;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitForLoaded(host);

			Assert.AreEqual(host.XamlRoot, flyout.XamlRoot);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_SplitButton_Flyout_XamlRoot()
		{
			var flyout = new Flyout();
			var host = new Microsoft.UI.Xaml.Controls.SplitButton() { Content = "Asd" };
			host.Flyout = flyout;
			TestServices.WindowHelper.WindowContent = host;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitForLoaded(host);

			Assert.AreEqual(host.XamlRoot, flyout.XamlRoot);
		}

		[TestMethod]
		public async Task When_Button_Flyout_XamlRoot()
		{
			var flyout = new Flyout();
			var host = new Button() { Content = "Asd" };
			host.Flyout = flyout;
			TestServices.WindowHelper.WindowContent = host;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitForLoaded(host);

			Assert.AreEqual(host.XamlRoot, flyout.XamlRoot);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Flyout_Popup_XamlRoot()
		{
			var flyout = new Flyout();
			try
			{
				var host = new Button() { Content = "Asd" };
				flyout.Content = new Button() { Content = "Test" };

				TestServices.WindowHelper.WindowContent = host;
				await TestServices.WindowHelper.WaitForIdle();
				await TestServices.WindowHelper.WaitForLoaded(host);

				flyout.ShowAt(host);
				await TestServices.WindowHelper.WaitForIdle();
				await TestServices.WindowHelper.WaitForIdle();

				var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(host.XamlRoot);
				Assert.AreEqual(host.XamlRoot, flyout.XamlRoot);
				Assert.AreEqual(host.XamlRoot, popups[0].XamlRoot);
				Assert.AreEqual(host.XamlRoot, popups[0].Child.XamlRoot);
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_AttachedFlyout_Popup_XamlRoot()
		{
			var flyout = new Flyout();
			try
			{
				var host = new Button() { Content = "Asd" };
				flyout.Content = new Button() { Content = "Test" };
				FlyoutBase.SetAttachedFlyout(host, flyout);

				TestServices.WindowHelper.WindowContent = host;
				await TestServices.WindowHelper.WaitForIdle();
				await TestServices.WindowHelper.WaitForLoaded(host);

				Assert.IsNull(flyout.XamlRoot);
				FlyoutBase.ShowAttachedFlyout(host);

				await TestServices.WindowHelper.WaitForIdle();
				await TestServices.WindowHelper.WaitForIdle();

				var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(host.XamlRoot);
				Assert.AreEqual(host.XamlRoot, flyout.XamlRoot);
				Assert.AreEqual(host.XamlRoot, popups[0].XamlRoot);
				Assert.AreEqual(host.XamlRoot, popups[0].Child.XamlRoot);
			}
			finally
			{
				flyout.Hide();
			}
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		[CombinatorialData]
		public async Task When_CloseLightDismissablePopups(bool isLightDismissEnabled)
		{
			var flyout = new Flyout()
			{
				Content = new Button() { Content = "Test" }
			};
			bool opened = false;
			flyout.Opened += (s, e) =>
			{
				var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(flyout.XamlRoot).FirstOrDefault(p => p.AssociatedFlyout == flyout);
				Assert.IsNotNull(popup);
				popup.IsLightDismissEnabled = isLightDismissEnabled;
				opened = true;
			};
			try
			{
				var ownerButton = new Button()
				{
					Content = "Owner",
					Flyout = flyout
				};
				TestServices.WindowHelper.WindowContent = ownerButton;
				await TestServices.WindowHelper.WaitForLoaded(ownerButton);
				((IInvokeProvider)ownerButton.GetAutomationPeer()).Invoke();
				await TestServices.WindowHelper.WaitFor(() => opened);
				var popupRoot = ownerButton.XamlRoot.VisualTree.PopupRoot;
				popupRoot.CloseLightDismissablePopups();
				await TestServices.WindowHelper.WaitForIdle();
				Assert.AreEqual(!isLightDismissEnabled, flyout.IsOpen);
			}
			finally
			{
				flyout?.Hide();
			}
		}
#endif

		// MUX Reference FlyoutBase_partial.cpp, tag winui3/release/2.4.0, commit e8442d07a
		// FlyoutBase::Open and PerformPlacement: a full presenter is given the area as its Width and Height. Native WinUI: a
		// stretched presenter without a MaxWidth/MaxHeight gets the window's size.
		[TestMethod]
		public async Task When_Full_Then_Presenter_Is_Given_The_Area_As_Its_Size()
		{
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.Full,
				Content = new Border { Child = new TextBlock { Text = "Full" } },
				FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
				{
					Setters =
					{
						new Setter(FrameworkElement.MaxWidthProperty, double.PositiveInfinity),
						new Setter(FrameworkElement.MaxHeightProperty, double.PositiveInfinity),
						new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
						new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch),
					},
				},
			};

			var presenter = await OpenForPresenter(flyout);
			try
			{
				var area = TestServices.WindowHelper.XamlRoot.Size;
				Assert.AreEqual(area.Width, presenter.Width, 0.01, "Width");
				Assert.AreEqual(area.Height, presenter.Height, 0.01, "Height");
				Assert.AreEqual(area.Width, presenter.ActualWidth, 0.01, "ActualWidth");
				Assert.AreEqual(area.Height, presenter.ActualHeight, 0.01, "ActualHeight");
			}
			finally
			{
				await CloseFlyout(flyout);
			}
		}

		// FlyoutBase::CalculatePlacementPrivate: a full presenter is given the area up to its MaxWidth/MaxHeight, centered.
		[TestMethod]
		public async Task When_Full_With_Max_Size_Then_Presenter_Is_Given_The_Max_Size_Centered()
		{
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.Full,
				Content = new Border { Child = new TextBlock { Text = "Full" } },
				FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
				{
					Setters =
					{
						new Setter(FrameworkElement.MaxWidthProperty, 300.0),
						new Setter(FrameworkElement.MaxHeightProperty, 200.0),
					},
				},
			};

			var presenter = await OpenForPresenter(flyout);
			try
			{
				// Centered in the visible bounds, which leave a phone's status and navigation bars out.
				var area = GetVisibleBounds();
				var scale = TestServices.WindowHelper.XamlRoot.RasterizationScale;
				var position = presenter.TransformToVisual(null).TransformPoint(default);
				Assert.AreEqual(300, presenter.Width, 0.01, "Width");
				Assert.AreEqual(200, presenter.Height, 0.01, "Height");
				Assert.AreEqual(area.X + (area.Width - 300) / 2, position.X, 1 / scale, "X");
				Assert.AreEqual(area.Y + (area.Height - 200) / 2, position.Y, 1 / scale, "Y");
			}
			finally
			{
				await CloseFlyout(flyout);
			}
		}

		// A presenter wider than the window is measured at its own width, so it fits on no side, and PerformPlacement gives it
		// the window's width (native WinUI: Width set to the window's width).
		[TestMethod]
		public async Task When_Content_Wider_Than_Window_Then_Presenter_Width_Is_The_Window_Width()
		{
			var area = TestServices.WindowHelper.XamlRoot.Size;
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.Bottom,
				Content = new Border { Width = area.Width * 1.5, Height = 50 },
				FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
				{
					Setters = { new Setter(FrameworkElement.MaxWidthProperty, double.PositiveInfinity) },
				},
			};

			var presenter = await OpenForPresenter(flyout);
			try
			{
				Assert.AreEqual(area.Width, presenter.Width, 0.01, "Width");
				Assert.AreEqual(area.Width, presenter.ActualWidth, 0.01, "ActualWidth");
			}
			finally
			{
				await CloseFlyout(flyout);
			}
		}

		// The presenter is measured with an infinite size; a virtualizing ItemsRepeater in it must still only realize what its
		// placed size shows (native WinUI: 67 at 100 %, 87 at 125 %, in a window about 730 dip high).
		[TestMethod]
		public async Task When_ItemsRepeater_In_Presenter_Without_MaxHeight_Then_It_Virtualizes()
		{
			var repeater = new ItemsRepeater { ItemsSource = Enumerable.Range(0, 10000).Select(i => $"Item {i}").ToList() };
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.Bottom,
				Content = new ScrollViewer { Content = repeater },
				FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
				{
					Setters = { new Setter(FrameworkElement.MaxHeightProperty, double.PositiveInfinity) },
				},
			};

			var presenter = await OpenForPresenter(flyout);
			try
			{
				var realized = VisualTreeHelper.GetChildrenCount(repeater);
				Assert.IsTrue(realized < 500, $"{realized} items realized in a presenter {presenter.ActualHeight} high");
				Assert.IsTrue(presenter.ActualHeight <= TestServices.WindowHelper.XamlRoot.Size.Height, $"presenter {presenter.ActualHeight} high");
			}
			finally
			{
				await CloseFlyout(flyout);
			}
		}

		// FlyoutBase::Open sets the presenter's Width and Height to NaN, so a size from the presenter style has no effect on an
		// opened flyout, while its MinWidth still does (native WinUI: a 200 x 100 content in a style of 300 x 200 gives 225.6 x 124.8).
		[TestMethod]
		public async Task When_Presenter_Style_Sets_Width_And_Height_Then_The_Opened_Presenter_Ignores_Them()
		{
			var content = new Border { Width = 200, Height = 100 };
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.Bottom,
				Content = content,
				FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
				{
					Setters =
					{
						new Setter(FrameworkElement.WidthProperty, 300.0),
						new Setter(FrameworkElement.HeightProperty, TestServices.WindowHelper.XamlRoot.Size.Height * 2),
						new Setter(FrameworkElement.MinWidthProperty, 250.0),
					},
				},
			};

			var presenter = await OpenForPresenter(flyout);
			try
			{
				Assert.IsTrue(double.IsNaN(presenter.Width), $"Width {presenter.Width}");
				Assert.IsTrue(double.IsNaN(presenter.Height), $"Height {presenter.Height}");
				Assert.AreEqual(250, presenter.ActualWidth, 1 / TestServices.WindowHelper.XamlRoot.RasterizationScale, "ActualWidth (MinWidth)");
				Assert.IsTrue(presenter.ActualHeight < 200, $"ActualHeight {presenter.ActualHeight}");
			}
			finally
			{
				await CloseFlyout(flyout);
			}
		}

		// FlyoutBase::ResizeToFit doesn't shrink a presenter below its MinHeight: when that fits on neither side of the target,
		// the presenter keeps its height, clamped to the visible bounds (native WinUI: the window's height), and its placement settles.
		[TestMethod]
		public async Task When_MinHeight_Fits_On_No_Side_Then_Presenter_Takes_The_Window_Height()
		{
			var area = TestServices.WindowHelper.XamlRoot.Size;
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.Bottom,
				Content = new Border { Width = 200, Height = area.Height * 1.5 },
				FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
				{
					Setters =
					{
						new Setter(FrameworkElement.MaxHeightProperty, double.PositiveInfinity),
						new Setter(FrameworkElement.MinHeightProperty, Math.Round(area.Height * 0.7)),
					},
				},
			};

			// Halfway down the window, so the room on either side is below the MinHeight.
			var presenter = await OpenForPresenter(flyout, area.Height * 0.45);
			try
			{
				// ResizeToFit clamps it to the visible bounds, which leave a phone's status and navigation bars out.
				var tolerance = 1 / TestServices.WindowHelper.XamlRoot.RasterizationScale;
				var visibleHeight = GetVisibleBounds().Height;
				Assert.AreEqual(visibleHeight, presenter.ActualHeight, tolerance, "ActualHeight");

				presenter.UpdateLayout();
				await TestServices.WindowHelper.WaitForIdle();
				Assert.AreEqual(visibleHeight, presenter.ActualHeight, tolerance, "ActualHeight after another layout pass");
			}
			finally
			{
				await CloseFlyout(flyout);
			}
		}

		private static Rect GetVisibleBounds()
#if HAS_UNO
			=> TestServices.WindowHelper.XamlRoot.VisualTree.VisibleBounds;
#else
			=> new Rect(default, TestServices.WindowHelper.XamlRoot.Size);
#endif

		private static async Task<FlyoutPresenter> OpenForPresenter(Flyout flyout, double targetTop = 0)
		{
			var target = new Button
			{
				Content = "Open",
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Top,
				Margin = new Thickness(0, targetTop, 0, 0),
			};
			TestServices.WindowHelper.WindowContent = target;
			await TestServices.WindowHelper.WaitForLoaded(target);

			// Uno keeps flyouts inside the window. An unconstrained WinUI flyout gets its own window and is placed within the monitor.
			flyout.ShouldConstrainToRootBounds = true;
			flyout.ShowAt(target);
			FlyoutPresenter presenter = null;
			await TestServices.WindowHelper.WaitFor(() => (presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(target.XamlRoot).LastOrDefault()?.Child as FlyoutPresenter) is { IsLoaded: true });
			await TestServices.WindowHelper.WaitForIdle();
			return presenter;
		}

		private static async Task CloseFlyout(Flyout flyout)
		{
			flyout.Hide();
			await TestServices.WindowHelper.WaitFor(() => !VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).Any());
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[PlatformSensitive]
		public Task When_Unbound_FullFlyout_Any() =>
			When_Unbound_FullFlyout_Impl(skiaFullScreen: false);

		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Mobile)]
		[RunsOnUIThread]
		public Task When_Unbound_FullFlyout_SkiaMobile() =>
			// canvas for skia mobile is in absolute fullscreen, including area taken by status bar or bottom navigation bar.
			When_Unbound_FullFlyout_Impl(skiaFullScreen: true);

		private async Task When_Unbound_FullFlyout_Impl(bool skiaFullScreen)
		{
			var host = new Button
			{
				Content = "Asd",
				Flyout = new Flyout
				{
					Placement = FlyoutPlacementMode.Full,
					FlyoutPresenterStyle = new Style
					{
						TargetType = typeof(FlyoutPresenter),
						Setters =
						{
							// style reset
							new Setter(FlyoutPresenter.MarginProperty, new Thickness(0)),
							new Setter(FlyoutPresenter.PaddingProperty, new Thickness(0)),
							new Setter(FlyoutPresenter.BorderThicknessProperty, new Thickness(0)),

							// remove limit from default style
							// Note that NaN isn't allowed to be set for MaxWidth and MaxHeight. However,
							// WinUI swallows failure HResults specifically when applying style setters.
							// So, Uno catches the exception as well.
							new Setter(FlyoutPresenter.MaxWidthProperty, double.NaN),
							new Setter(FlyoutPresenter.MaxHeightProperty, double.NaN),

							// full stretch
							new Setter(FlyoutPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
							new Setter(FlyoutPresenter.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
							new Setter(FlyoutPresenter.VerticalAlignmentProperty, VerticalAlignment.Stretch),
							new Setter(FlyoutPresenter.VerticalContentAlignmentProperty, VerticalAlignment.Stretch),
						}
					},
					Content = new Border
					{
						Background = new SolidColorBrush(Colors.SkyBlue),
						Child = new TextBlock { Text = "Asd" },
					},
				},
			};

			TestServices.WindowHelper.WindowContent = host;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitForLoaded(host);

			try
			{
				host.Flyout.ShowAt(host);

				bool AnyPopupIsOpen() => VisualTreeHelper.GetOpenPopupsForXamlRoot(host.XamlRoot).Any();
				await TestServices.WindowHelper.WaitFor(AnyPopupIsOpen, message: "Timeout waiting on flyout to open");

				var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(host.XamlRoot).LastOrDefault();
				var presenter = popup.Child as FlyoutPresenter;
				await TestServices.WindowHelper.WaitForLoaded(presenter);

				var bounds = ApplicationView.GetForCurrentView().VisibleBounds;
				var expected = skiaFullScreen
					? host.XamlRoot.Size
					: new Size(bounds.Width, bounds.Height);

				Assert.IsTrue(
					presenter.ActualWidth >= bounds.Width && presenter.ActualHeight >= bounds.Height,
					$"flyout not taking the full size offered: flyout={presenter.ActualWidth}x{presenter.ActualHeight}, {(skiaFullScreen ? "XamlRoot.Bounds" : "VisibleBounds")}={expected.Width}x{expected.Height}");
			}
			finally
			{
				host.Flyout.Hide();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Open_In_GotFocus()
		{
			bool keepOpening = true;
			var flyout = new Flyout
			{
				Content = new Button { Content = "Test" }
			};
			try
			{
				bool closed = false;

				var container = new StackPanel();
				var host = new Button
				{
					Content = "Asd",
					Flyout = flyout
				};
				var unfocusButton = new Button();
				container.Children.Add(unfocusButton);
				container.Children.Add(host);

				TestServices.WindowHelper.WindowContent = container;
				await TestServices.WindowHelper.WaitForLoaded(container);
				await TestServices.WindowHelper.WaitForIdle();
				unfocusButton.Focus(FocusState.Programmatic);
				await TestServices.WindowHelper.WaitForIdle();
				bool gotFocus = false;
				bool wasClosedWhenHostGotFocus = false;
				host.GotFocus += (s, e) =>
				{
					gotFocus = true;
					if (closed)
					{
						wasClosedWhenHostGotFocus = true;
					}
					if (!host.Flyout.IsOpen && keepOpening)
					{
						host.Flyout.ShowAt(host);
					}
				};

				bool opened = false;
				flyout.Opened += (s, e) => opened = true;

				host.Focus(FocusState.Programmatic);

				await TestServices.WindowHelper.WaitFor(() => opened);
				Assert.AreNotEqual(host, FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot));

				opened = false;
				flyout.Closed += (s, e) => closed = true;

				gotFocus = false;
				flyout.Hide();

				await TestServices.WindowHelper.WaitFor(() => gotFocus);
				await TestServices.WindowHelper.WaitFor(() => closed);
				Assert.IsFalse(wasClosedWhenHostGotFocus);
				Assert.IsFalse(flyout.IsOpen);
			}
			finally
			{
				keepOpening = false;
				flyout.Hide();
			}
		}

		private static void VerifyRelativeContentPosition(HorizontalPosition horizontalPosition, VerticalPosition verticalPosition, FrameworkElement content, double minimumTargetOffset, FrameworkElement target)
		{
			var contentScreenBounds = content.GetOnScreenBounds();
			var contentCenter = contentScreenBounds.GetCenter();
			var targetScreenBounds = target.GetOnScreenBounds();
			var targetCenter = targetScreenBounds.GetCenter();

			Assert.IsGreaterThan(minimumTargetOffset, targetCenter.X);
			Assert.IsGreaterThan(minimumTargetOffset, targetCenter.Y);
			switch (horizontalPosition)
			{
				case HorizontalPosition.BeyondLeft:
					NumberAssert.LessOrEqual(contentScreenBounds.Right, targetScreenBounds.Left);
					break;
				case HorizontalPosition.LeftFlush:
					Assert.AreEqual(targetScreenBounds.Left, contentScreenBounds.Left, delta: 2);
					break;
				case HorizontalPosition.Center:
					Assert.AreEqual(targetCenter.X, contentCenter.X, delta: 2);
					break;
				case HorizontalPosition.RightFlush:
					Assert.AreEqual(targetScreenBounds.Right, contentScreenBounds.Right, delta: 2);
					break;
				case HorizontalPosition.BeyondRight:
					NumberAssert.GreaterOrEqual(contentScreenBounds.Left, targetScreenBounds.Right);
					break;
			}

			switch (verticalPosition)
			{
				case VerticalPosition.BeyondTop:
					NumberAssert.LessOrEqual(contentScreenBounds.Bottom, targetScreenBounds.Top);
					break;
				case VerticalPosition.TopFlush:
					Assert.AreEqual(targetScreenBounds.Top, contentScreenBounds.Top, delta: 3);
					break;
				case VerticalPosition.Center:
					Assert.AreEqual(targetCenter.Y, contentCenter.Y, delta: 2);
					break;
				case VerticalPosition.BottomFlush:
					Assert.AreEqual(targetScreenBounds.Bottom, contentScreenBounds.Bottom, delta: 3);
					break;
				case VerticalPosition.BeyondBottom:
					NumberAssert.GreaterOrEqual(contentScreenBounds.Top, targetScreenBounds.Bottom);
					break;
			}
		}

		private static void VerifyRelativeContentPosition(Windows.Foundation.Point position, HorizontalPosition horizontalPosition, VerticalPosition verticalPosition, FrameworkElement content, double minimumTargetOffset, FrameworkElement target)
		{
			var contentScreenBounds = content.GetOnScreenBounds();
			var contentCenter = contentScreenBounds.GetCenter();
			var targetScreenBounds = target.GetOnScreenBounds();
			var targetCenter = targetScreenBounds.GetCenter();
			var anchorPoint = new Windows.Foundation.Point(targetScreenBounds.X + position.X, targetScreenBounds.Y + position.Y);

			Assert.IsGreaterThan(minimumTargetOffset, targetCenter.X);
			Assert.IsGreaterThan(minimumTargetOffset, targetCenter.Y);
			switch (horizontalPosition)
			{
				case HorizontalPosition.BeyondLeft:
					NumberAssert.GreaterOrEqual(anchorPoint.X, contentScreenBounds.Right);
					break;
				case HorizontalPosition.LeftFlush:
					Assert.AreEqual(anchorPoint.X, contentScreenBounds.Left, delta: 2);
					break;
				case HorizontalPosition.Center:
					Assert.AreEqual(anchorPoint.X, contentCenter.X, delta: 2);
					break;
				case HorizontalPosition.RightFlush:
					Assert.AreEqual(anchorPoint.X, contentScreenBounds.Right, delta: 2);
					break;
				case HorizontalPosition.BeyondRight:
					NumberAssert.LessOrEqual(anchorPoint.X, contentScreenBounds.Left);
					break;
			}

			switch (verticalPosition)
			{
				case VerticalPosition.BeyondTop:
					NumberAssert.GreaterOrEqual(anchorPoint.Y, contentScreenBounds.Bottom);
					break;
				case VerticalPosition.TopFlush:
					Assert.AreEqual(anchorPoint.Y, contentScreenBounds.Top, delta: 2);
					break;
				case VerticalPosition.Center:
					Assert.AreEqual(anchorPoint.Y, contentCenter.Y, delta: 2);
					break;
				case VerticalPosition.BottomFlush:
					Assert.AreEqual(anchorPoint.Y, contentScreenBounds.Bottom, delta: 2);
					break;
				case VerticalPosition.BeyondBottom:
					NumberAssert.LessOrEqual(anchorPoint.Y, contentScreenBounds.Top);
					break;
			}
		}

		private (Flyout Flyout, FrameworkElement Content) CreateFlyout()
		{
			var content = new Grid { Height = 64, Width = 64, Background = new SolidColorBrush(Colors.Green) };
			var flyout = new Flyout
			{
				Content = content,
				FlyoutPresenterStyle = GetSimpleFlyoutPresenterStyle()
			};
			return (flyout, content);
		}

		private (Flyout Flyout, FrameworkElement Content) CreateFlyoutWithBinding()
		{

			var flyout = new Flyout
			{
				FlyoutPresenterStyle = GetSimpleFlyoutPresenterStyle()
			};

			var content = new StackPanel
			{
				Children =
				{
					new TextBlock().Apply(x => x.SetBinding(TextBlock.TextProperty, new Binding())),
					new Button
					{
						Content = "Button B",
					}.Apply(x => x.SetBinding(Button.CommandParameterProperty, new Binding() { Source = flyout }))
				}
			};

			flyout.Content = content;
			return (flyout, content);
		}

		private (Flyout Flyout, FrameworkElement Content) CreateFlyoutWithBindingMultipleChildren()
		{
			var flyout = new Flyout
			{
				FlyoutPresenterStyle = GetSimpleFlyoutPresenterStyle()
			};

			var content = new StackPanel
			{
				Children =
				{
					new TextBlock().Apply(x => x.SetBinding(TextBlock.TextProperty, new Binding())),
					new Button
					{
						Content = "Button A",
					}.Apply(x => x.SetBinding(Button.CommandParameterProperty, new Binding() { Source = flyout })),
					new Button
					{
						Content = "Button B",
					}.Apply(x => x.SetBinding(Button.CommandParameterProperty, new Binding() { Source = flyout })),
					new Button
					{
						Content = "Button C",
					}.Apply(x => x.SetBinding(Button.CommandParameterProperty, new Binding() { Source = flyout })),
					new Button
					{
						Content = "Button D",
					}.Apply(x => x.SetBinding(Button.CommandParameterProperty, new Binding() { Source = flyout }))
				}
			};

			flyout.Content = content;
			return (flyout, content);
		}

		private static Style GetSimpleFlyoutPresenterStyle() => new Style
		{
			TargetType = typeof(FlyoutPresenter),
			Setters =
					{
						new Setter(FlyoutPresenter.PaddingProperty, new Thickness(0)),
						new Setter(FlyoutPresenter.MinWidthProperty, 0d),
						new Setter(FlyoutPresenter.MinHeightProperty, 0d),
						new Setter(FlyoutPresenter.BorderThicknessProperty, new Thickness(0)),
					}
		};

		private MyMenuFlyout CreateBasicMenuFlyout()
		{
			var flyout = new MyMenuFlyout
			{
				Items =
				{
					new MenuFlyoutItem { Text = "Red" },
					new MenuFlyoutItem { Text = "Blue" },
					new MenuFlyoutItem { Text = "Green" },
				}
			};

			return flyout;
		}

		public enum HorizontalPosition
		{
			BeyondLeft,
			LeftFlush,
			Center,
			RightFlush,
			BeyondRight
		}

		public enum VerticalPosition
		{
			BeyondTop,
			TopFlush,
			Center,
			BottomFlush,
			BeyondBottom
		}


#if HAS_UNO
		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
		public async Task When_Shared_ContextFlyout_Opened_In_Second_Window()
		{
			if (!Uno.UI.Xaml.Controls.NativeWindowFactory.SupportsMultipleWindows)
			{
				Assert.Inconclusive("This test can only run in an environment with multiwindow support");
			}

			// Use a single shared flyout instance (simulates the singleton
			// TextControlCommandBarContextFlyout resource in Generic.xaml).
			var sharedFlyout = new Flyout
			{
				Content = new TextBlock { Text = "Shared" }
			};

			// --- Window 1: open and close the flyout ---
			var button1 = new Button { Content = "W1" };
			button1.ContextFlyout = sharedFlyout;
			TestServices.WindowHelper.WindowContent = button1;
			await TestServices.WindowHelper.WaitForLoaded(button1);

			try
			{
				sharedFlyout.ShowAt(button1);
				await TestServices.WindowHelper.WaitForIdle();
				Assert.IsTrue(sharedFlyout.IsOpen, "Flyout should be open in window 1");
			}
			finally
			{
				sharedFlyout.Hide();
				await TestServices.WindowHelper.WaitForIdle();
			}

			// --- Window 2: open the same flyout on a different target ---
			var window2 = new Window();
			try
			{
				var button2 = new Button { Content = "W2" };
				button2.ContextFlyout = sharedFlyout;
				window2.Content = button2;

				bool activated = false;
				window2.Activated += (s, e) => activated = true;
				window2.Activate();
				await TestServices.WindowHelper.WaitFor(() => activated);
				await TestServices.WindowHelper.WaitForLoaded(button2);

				// This must not throw InvalidOperationException("Cannot change XamlRoot for existing element")
				sharedFlyout.ShowAt(button2);
				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsTrue(sharedFlyout.IsOpen, "Flyout should be open in window 2");
			}
			finally
			{
				sharedFlyout.Hide();
				window2.Close();
			}
		}
#endif

		// {ThemeResource} inheritance for popup-hosted (Flyout) content — kahua #475. Flyout content
		// reparented into the PopupRoot must still inherit the placement target's theme. Nested boundaries
		// (OUTER Dark holding an INNER Light button) make the flyout ActualTheme Light, so its theme-keyed
		// {ThemeResource} must resolve Light (Green); Uno regressed to the outer Dark (Red). Runs identically
		// on Skia Desktop and native WinUI.
		private const string ThemeResourceInheritanceRootXaml =
			"""
			<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					RequestedTheme="Dark">
				<Border.Resources>
					<ResourceDictionary>
						<ResourceDictionary.ThemeDictionaries>
							<ResourceDictionary x:Key="Light">
								<SolidColorBrush x:Key="FlyoutContentBrush" Color="Green" />
							</ResourceDictionary>
							<ResourceDictionary x:Key="Dark">
								<SolidColorBrush x:Key="FlyoutContentBrush" Color="Red" />
							</ResourceDictionary>
							<ResourceDictionary x:Key="Default">
								<SolidColorBrush x:Key="FlyoutContentBrush" Color="Red" />
							</ResourceDictionary>
						</ResourceDictionary.ThemeDictionaries>
					</ResourceDictionary>
				</Border.Resources>
				<Border RequestedTheme="Light">
					<Button x:Name="btn" Content="Open">
						<Button.Flyout>
							<Flyout>
								<Border x:Name="flyoutContent"
										Width="50"
										Height="50"
										Background="{ThemeResource FlyoutContentBrush}" />
							</Flyout>
						</Button.Flyout>
					</Button>
				</Border>
			</Border>
			""";

		/// <summary>
		/// A flyout opened from a button inside an inner Light theme boundary (nested in an
		/// outer Dark boundary). The flyout content inherits Light (verified), so its
		/// theme-keyed {ThemeResource} background must resolve to the Light value (Green). On
		/// Uno it resolves against the outer/ambient Dark theme (Red).
		/// </summary>
		[TestMethod]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Owner-subtree theme override is Skia-only; WinUI honors OS/app theme only
		[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/475")]
		public async Task When_Flyout_Opened_From_Inner_Light_Boundary_Resolves_Light_ThemeResource()
		{
#if HAS_UNO
			// Pin the ambient OS theme to Dark so the leak reproduces deterministically regardless of the
			// developer's OS theme (the application follows the system theme since it is not explicitly themed).
			// On WinUI this override is compiled out; the explicit outer-Dark / inner-Light element boundary
			// makes the flyout content Light there regardless of the OS theme.
			using var _ = ThemeHelper.UseSystemThemeOverride(ApplicationTheme.Dark);
			await TestServices.WindowHelper.WaitForIdle();
#endif

			var root = (Border)XamlReader.Load(ThemeResourceInheritanceRootXaml);

			TestServices.WindowHelper.WindowContent = root;
			await TestServices.WindowHelper.WaitForLoaded(root);
			await TestServices.WindowHelper.WaitForIdle();

			var button = (Button)root.FindName("btn");
			var flyout = (Flyout)button.Flyout;
			var flyoutContent = (Border)flyout.Content;

			try
			{
				flyout.ShowAt(button);
				await TestServices.WindowHelper.WaitForIdle();
				await TestServices.WindowHelper.WaitForIdle();

				// The flyout content inherits the inner Light boundary's theme.
				Assert.AreEqual(ElementTheme.Light, flyoutContent.ActualTheme,
					"Flyout content should inherit Light from the inner theme boundary that hosts the button.");

				var brush = flyoutContent.Background as SolidColorBrush;
				Assert.IsNotNull(brush, "Flyout content background should be a SolidColorBrush.");

				// WinUI: resolves {ThemeResource} against the content's inherited Light theme
				// (Green). Uno regression: resolves against the outer/ambient Dark theme (Red).
				Assert.AreEqual(Colors.Green, brush.Color,
					$"Flyout content has ActualTheme=Light, so its {{ThemeResource}} must " +
					$"resolve to the Light value (Green), but it is {brush.Color}. If Red, the " +
					$"{{ThemeResource}} was resolved against the outer/application (Dark) theme " +
					$"instead of the element's own inherited ActualTheme.");
			}
			finally
			{
				flyout.Hide();
				await TestServices.WindowHelper.WaitForIdle();
			}
		}

#if HAS_UNO
		/// <summary>
		/// Application/OS theme is Dark, a content-root subtree pins RequestedTheme=Light, and a
		/// flyout is opened from a button inside it. The flyout content inherits Light, so its
		/// theme-keyed {ThemeResource} must resolve to the Light value (Green), not the
		/// application/OS Dark value (Red).
		/// </summary>
		[TestMethod]
		[RequiresFullWindow]
		[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/475")]
		public async Task When_Flyout_Opened_From_Light_Subtree_Under_Dark_App_Resolves_Light_ThemeResource()
		{
			using var darkApp = ThemeHelper.UseApplicationDarkTheme();
			await TestServices.WindowHelper.WaitForIdle();

			var root = (Border)XamlReader.Load(
				"""
				<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
						RequestedTheme="Light">
					<Border.Resources>
						<ResourceDictionary>
							<ResourceDictionary.ThemeDictionaries>
								<ResourceDictionary x:Key="Light">
									<SolidColorBrush x:Key="FlyoutContentBrush" Color="Green" />
								</ResourceDictionary>
								<ResourceDictionary x:Key="Dark">
									<SolidColorBrush x:Key="FlyoutContentBrush" Color="Red" />
								</ResourceDictionary>
								<ResourceDictionary x:Key="Default">
									<SolidColorBrush x:Key="FlyoutContentBrush" Color="Red" />
								</ResourceDictionary>
							</ResourceDictionary.ThemeDictionaries>
						</ResourceDictionary>
					</Border.Resources>
					<Button x:Name="btn" Content="Open">
						<Button.Flyout>
							<Flyout>
								<Border x:Name="flyoutContent"
										Width="50"
										Height="50"
										Background="{ThemeResource FlyoutContentBrush}" />
							</Flyout>
						</Button.Flyout>
					</Button>
				</Border>
				""");

			TestServices.WindowHelper.WindowContent = root;
			await TestServices.WindowHelper.WaitForLoaded(root);
			await TestServices.WindowHelper.WaitForIdle();

			var button = (Button)root.FindName("btn");
			var flyout = (Flyout)button.Flyout;
			var flyoutContent = (Border)flyout.Content;

			try
			{
				flyout.ShowAt(button);
				await TestServices.WindowHelper.WaitForIdle();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.AreEqual(ElementTheme.Light, flyoutContent.ActualTheme,
					"Flyout content should inherit Light from the host even though the app is Dark.");

				var brush = flyoutContent.Background as SolidColorBrush;
				Assert.IsNotNull(brush, "Flyout content background should be a SolidColorBrush.");

				Assert.AreEqual(Colors.Green, brush.Color,
					$"Flyout content has ActualTheme=Light, so its {{ThemeResource}} must " +
					$"resolve to the Light value (Green), but it is {brush.Color}. If Red, the " +
					$"{{ThemeResource}} was resolved against the application/OS Dark theme " +
					$"instead of the element's own inherited ActualTheme.");
			}
			finally
			{
				flyout.Hide();
				await TestServices.WindowHelper.WaitForIdle();
			}
		}
#endif
	}

	public partial class MyMenuFlyout : MenuFlyout
	{
		public MenuFlyoutPresenter Presenter { get; private set; }

		protected override Control CreatePresenter()
		{
			var presenter = base.CreatePresenter();
			Presenter = presenter as MenuFlyoutPresenter;
			return presenter;
		}
	}
}
