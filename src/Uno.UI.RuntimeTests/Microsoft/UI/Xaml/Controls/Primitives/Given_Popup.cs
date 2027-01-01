using System;
using System.Threading.Tasks;
using Combinatorial.MSTest;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Tests.Enterprise;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls_Primitives.PopupPages;
using Windows.System;
using static Private.Infrastructure.TestServices;

#if HAS_UNO
using Uno.UI.Xaml.Controls;
using CoreWindowActivationState = Windows.UI.Core.CoreWindowActivationState;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls_Primitives
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_Popup
	{
		[TestMethod]
		public async Task Check_Can_Reach_Main_Visual_Tree()
		{
			var page = new ReachMainTreePage();
			WindowHelper.WindowContent = page;

			await WindowHelper.WaitForLoaded(page);

			Assert.IsTrue(CanReach(page.DummyTextBlock, page));

			try
			{
				page.TargetPopup.IsOpen = true;
				await WindowHelper.WaitForLoaded(page.PopupButton);

				Assert.IsTrue(CanReach(page.PopupButton, page));
			}
			finally
			{
				page.TargetPopup.IsOpen = false;
			}
		}

		[TestMethod]
		public void When_IsLightDismissEnabled_Default()
		{
			var popup = new Popup();
			Assert.IsFalse(popup.IsLightDismissEnabled);
		}

		[TestMethod]
		public void When_LightDismissOverlayMode_Default()
		{
			var popup = new Popup();
			Assert.AreEqual(LightDismissOverlayMode.Off, popup.LightDismissOverlayMode);
		}

		[TestMethod]
		public void When_Closed_Immediately()
		{
			var popup = new Popup();
			popup.XamlRoot = TestServices.WindowHelper.XamlRoot;
			popup.IsOpen = true;
			// Should not throw
			popup.IsOpen = false;
		}

		[TestMethod]
		public async Task When_Child_Visual_Parents_Do_Not_Include_Popup()
		{
			var popup = await LoadAndOpenPopupWithButtonAsync();
			bool found = SearchPopupChildAscendants(popup, element => element == popup, element => VisualTreeHelper.GetParent(element));

			Assert.IsFalse(found);

			// Should not throw
			popup.IsOpen = false;
		}

		[TestMethod]
		public async Task When_Child_Logical_Parents_Include_Popup()
		{
			var popup = await LoadAndOpenPopupWithButtonAsync();
			bool found = SearchPopupChildAscendants(popup, element => element == popup, element => (element as FrameworkElement)?.Parent);

			Assert.IsTrue(found);

			// Should not throw
			popup.IsOpen = false;
		}

		[TestMethod]
		public async Task When_Child_Visual_Parent_Is_Canvas()
		{
			var popup = await LoadAndOpenPopupWithButtonAsync();
			var child = (FrameworkElement)popup.Child;
			var parent = VisualTreeHelper.GetParent(child);
			Assert.IsInstanceOfType(parent, typeof(Canvas));
#if HAS_UNO // It is actually a PopupRoot, but it is internal in WinUI
			Assert.IsInstanceOfType(parent, typeof(PopupRoot));
#endif

			// Should not throw
			popup.IsOpen = false;
		}

#if HAS_UNO
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task VerifyBackButtonClosesLightDismissPopup()
		{
			Popup popup1 = null;

			var popupOpenedEvent = new Event();
			var popupClosedEvent = new Event();

			var openedRegistration = CreateSafeEventRegistration<Popup, EventHandler<object>>("Opened");
			var closedRegistration = CreateSafeEventRegistration<Popup, EventHandler<object>>("Closed");

			await RunOnUIThread(() =>
			{
				var rootPanel = (StackPanel)(XamlReader.Load(
					"<StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Width='400' Height='400' >" +
					"  <Popup x:Name='popup1' IsLightDismissEnabled='True' >" +
					"    <Border Background='Red' Width='100' Height='100' />" +
					"  </Popup>" +
					"</StackPanel>"));

				TestServices.WindowHelper.WindowContent = rootPanel;

				popup1 = (Popup)(rootPanel.FindName("popup1"));

				openedRegistration.Attach(popup1, (sender, e) =>
				{
					popupOpenedEvent.Set();
				});

				closedRegistration.Attach(popup1, (sender, e) =>
				{
					popupClosedEvent.Set();
				});

				popup1.IsOpen = true;
			});

			await popupOpenedEvent.WaitForDefault();

			LOG_OUTPUT("Close the Light Dismiss enabled Popup using the Back button.");
			bool backButtonPressHandled = await TestServices.Utilities.InjectBackButtonPress();
			VERIFY_IS_TRUE(backButtonPressHandled);
			await popupClosedEvent.WaitForDefault();

			LOG_OUTPUT("After closing a Popup, further back button presses should not get handled");
			backButtonPressHandled = await TestServices.Utilities.InjectBackButtonPress();
			VERIFY_IS_FALSE(backButtonPressHandled);

			await RunOnUIThread(() =>
			{
				popup1.IsLightDismissEnabled = false;
				popup1.IsOpen = true;
			});
			await popupOpenedEvent.WaitForDefault();

			LOG_OUTPUT("A Back button press should not dismiss a Popup that is not Light Dismiss enabled");
			backButtonPressHandled = await TestServices.Utilities.InjectBackButtonPress();
			VERIFY_IS_FALSE(backButtonPressHandled);
			await TestServices.WindowHelper.WaitForIdle();

			await RunOnUIThread(() =>
			{
				VERIFY_IS_TRUE(popup1.IsOpen);
			});
		}
#endif

#if HAS_UNO
		[TestMethod]
		public async Task When_NonLightDismiss_Popup_Does_Not_Register_BackListener()
		{
			var manager = Windows.UI.Core.SystemNavigationManager.GetForCurrentView();
			bool hadHandlersBefore = manager.HasAnyBackHandlers;

			var popup = new Popup
			{
				IsLightDismissEnabled = false,
				Child = new Border { Width = 100, Height = 100 }
			};
			popup.XamlRoot = TestServices.WindowHelper.XamlRoot;

			try
			{
				popup.IsOpen = true;
				await WindowHelper.WaitForIdle();

				// Non-light-dismiss popup should NOT register as a back listener
				Assert.AreEqual(hadHandlersBefore, manager.HasAnyBackHandlers,
					"HasAnyBackHandlers should not change for non-light-dismiss popup.");

				// Back press should not be handled
				bool handled = await TestServices.Utilities.InjectBackButtonPress();
				Assert.IsFalse(handled, "Back press should not be handled by non-light-dismiss popup.");
				Assert.IsTrue(popup.IsOpen, "Non-light-dismiss popup should remain open after back press.");
			}
			finally
			{
				popup.IsOpen = false;
			}
		}

		[TestMethod]
		public async Task When_LightDismiss_Popup_HasAnyBackHandlers_Transitions()
		{
			var manager = Windows.UI.Core.SystemNavigationManager.GetForCurrentView();

			var popup = new Popup
			{
				IsLightDismissEnabled = true,
				Child = new Border { Width = 100, Height = 100 }
			};
			popup.XamlRoot = TestServices.WindowHelper.XamlRoot;

			try
			{
				var hadHandlersBefore = manager.HasAnyBackHandlers;

				popup.IsOpen = true;
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(manager.HasAnyBackHandlers,
					"Should have handlers after light-dismiss popup opens.");

				popup.IsOpen = false;
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(hadHandlersBefore, manager.HasAnyBackHandlers,
					"Should return to the same state as before the popup was opened.");
			}
			finally
			{
				popup.IsOpen = false;
			}
		}
#endif

		[TestMethod]
		public async Task When_Child_Logical_Parent_Is_Popup()
		{
			var popup = await LoadAndOpenPopupWithButtonAsync();
			var child = (FrameworkElement)popup.Child;

			Assert.AreEqual(popup, child.Parent);

			// Should not throw
			popup.IsOpen = false;
		}

#if HAS_UNO // PopupPanel is Uno-specific
		[TestMethod]
		public async Task When_Child_Visual_Parents_Do_Not_Include_PopupPanel()
		{
			var popup = await LoadAndOpenPopupWithButtonAsync();
			bool found = SearchPopupChildAscendants(popup, element => element is PopupPanel, VisualTreeHelper.GetParent);

			Assert.IsFalse(found);

			// Should not throw
			popup.IsOpen = false;
		}

		[TestMethod]
		public async Task When_Child_Logical_Parents_Do_Not_Include_PopupPanel()
		{
			var popup = await LoadAndOpenPopupWithButtonAsync();
			bool found = SearchPopupChildAscendants(popup, element => element is PopupPanel, element => (element as FrameworkElement)?.Parent);

			Assert.IsFalse(found);

			// Should not throw
			popup.IsOpen = false;
		}
#endif

		private async Task<Popup> LoadAndOpenPopupWithButtonAsync()
		{
			var popup = new Popup();
			popup.XamlRoot = TestServices.WindowHelper.XamlRoot;
			var button = new Button()
			{
				Content = "test"
			};
			popup.Child = button;
			popup.IsOpen = true;
			await WindowHelper.WaitForLoaded(button);
			return popup;
		}

		private bool SearchPopupChildAscendants(Popup popup, Predicate<DependencyObject> predicate, Func<DependencyObject, DependencyObject> getParent)
		{
			DependencyObject current = popup.Child;
			while (current != null)
			{
				if (predicate(current))
				{
					return true;
				}

				current = getParent(current);
			}

			return false;
		}

		[TestMethod]
		public async Task When_Removed_From_VisualTree()
		{
			var stackPanel = new StackPanel();
			var button = new Button() { Content = "Test" };
			var popup = new Popup()
			{
				Child = new Button() { Content = "Test" }
			};
			stackPanel.Children.Add(button);
			stackPanel.Children.Add(popup);
			WindowHelper.WindowContent = stackPanel;
			await WindowHelper.WaitForLoaded(stackPanel);

			Assert.IsFalse(popup.IsOpen);

			popup.IsOpen = true;

			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot));

			stackPanel.Children.Remove(popup);
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(popup.IsOpen);
			Assert.IsEmpty(VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot));

			popup.IsOpen = true;
			await WindowHelper.WaitForIdle();

			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot));

			popup.IsOpen = false;
		}

		[TestMethod]
		[RequiresFullWindow]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/20479")]
		public async Task When_Open_And_Parent_ScrollViewer_Scrolls()
		{
			var child = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			var popup = new Popup { Child = child, VerticalOffset = 20 };
			var anchor = new Border { Height = 10, Margin = new Thickness(0, 200, 0, 0), Child = popup };
			var sv = new Microsoft.UI.Xaml.Controls.ScrollViewer
			{
				Content = new StackPanel { Children = { anchor, new Border { Height = 2000 } } },
			};

			try
			{
				WindowHelper.WindowContent = sv;
				await WindowHelper.WaitForLoaded(anchor);

				double GetOffsetFromAnchor() =>
					child.TransformToVisual(null).TransformPoint(default).Y - anchor.TransformToVisual(null).TransformPoint(default).Y;

				async Task ScrollTo(double offset)
				{
					sv.ChangeView(null, offset, null, disableAnimation: true);
					await WindowHelper.WaitFor(() => Math.Abs(sv.VerticalOffset - offset) < 1, message: $"The ScrollViewer should reach VerticalOffset {offset}.");
					await WindowHelper.WaitForIdle();
				}

				popup.IsOpen = true;
				await WindowHelper.WaitFor(() => child.ActualHeight > 0);
				var expected = GetOffsetFromAnchor();

				await ScrollTo(100);
				Assert.AreEqual(expected, GetOffsetFromAnchor(), 1, "Popup content should follow its parent when scrolled.");

				popup.IsOpen = false;
				await WindowHelper.WaitForIdle();
				popup.IsOpen = true;
				await WindowHelper.WaitForIdle();

				await ScrollTo(0);
				Assert.AreEqual(expected, GetOffsetFromAnchor(), 1, "Popup content should still follow its parent after being reopened.");
			}
			finally
			{
				popup.IsOpen = false;
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Open_And_Nested_ScrollViewer_Scrolled_Out_Of_View()
		{
			var child = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			var popup = new Popup { Child = child, VerticalOffset = 20 };
			var anchor = new Border { Height = 10, Child = popup };
			var inner = new Microsoft.UI.Xaml.Controls.ScrollViewer
			{
				Height = 100,
				Content = new StackPanel { Children = { anchor, new Border { Height = 500 } } },
			};
			var outer = new Microsoft.UI.Xaml.Controls.ScrollViewer
			{
				Content = new StackPanel { Children = { new Border { Height = 200 }, inner, new Border { Height = 2000 } } },
			};

			try
			{
				WindowHelper.WindowContent = outer;
				await WindowHelper.WaitForLoaded(anchor);

				double GetOffsetFromAnchor() =>
					child.TransformToVisual(null).TransformPoint(default).Y - anchor.TransformToVisual(null).TransformPoint(default).Y;

				popup.IsOpen = true;
				await WindowHelper.WaitFor(() => child.ActualHeight > 0);
				var expected = GetOffsetFromAnchor();

				// The inner ScrollViewer (200..300) leaves the outer viewport at 300, then the outer one keeps scrolling.
				foreach (var offset in new[] { 250d, 400, 500 })
				{
					outer.ChangeView(null, offset, null, disableAnimation: true);
					await WindowHelper.WaitFor(() => Math.Abs(outer.VerticalOffset - offset) < 1, message: $"The outer ScrollViewer should reach VerticalOffset {offset}.");
					await WindowHelper.WaitForIdle();

					Assert.AreEqual(expected, GetOffsetFromAnchor(), 1, $"Popup content should follow its parent at outer offset {offset}.");
				}
			}
			finally
			{
				popup.IsOpen = false;
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Open_And_Parent_Moves_Without_Scrolling()
		{
			var child = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			var popup = new Popup { Child = child, VerticalOffset = 20 };
			var anchor = new Border { Height = 10, Child = popup };
			var spacer = new Border { Height = 100 };
			var root = new StackPanel { Children = { spacer, anchor } };

			try
			{
				WindowHelper.WindowContent = root;
				await WindowHelper.WaitForLoaded(anchor);

				double GetAnchorY() => anchor.TransformToVisual(null).TransformPoint(default).Y;
				double GetOffsetFromAnchor() => child.TransformToVisual(null).TransformPoint(default).Y - GetAnchorY();

				popup.IsOpen = true;
				await WindowHelper.WaitFor(() => child.ActualHeight > 0);
				await WindowHelper.WaitForIdle();
				var expected = GetOffsetFromAnchor();
				var anchorYBefore = GetAnchorY();

				spacer.Height = 250;

				// On WinUI the idle queue can be reached before the next layout pass.
				await WindowHelper.WaitFor(() => Math.Abs(GetAnchorY() - (anchorYBefore + 150)) < 1, message: "The anchor itself should have moved down by 150px.");
				await WindowHelper.WaitFor(() => Math.Abs(GetOffsetFromAnchor() - expected) < 1, message: "Popup content should follow its parent when a layout change moves it.");
			}
			finally
			{
				popup.IsOpen = false;
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Open_And_PlacementTarget_Scrolls()
		{
			var target = new Border { Width = 100, Height = 30, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
			var sv = new Microsoft.UI.Xaml.Controls.ScrollViewer
			{
				Content = new StackPanel { Children = { new Border { Height = 200 }, target, new Border { Height = 2000 } } },
			};
			var child = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			// The popup is outside the ScrollViewer: only its placement target scrolls.
			var popup = new Popup { Child = child, PlacementTarget = target, DesiredPlacement = PopupPlacementMode.Bottom };

			try
			{
				WindowHelper.WindowContent = new Grid { Children = { sv, popup } };
				await WindowHelper.WaitForLoaded(target);

				double GetOffsetFromTarget() =>
					child.TransformToVisual(null).TransformPoint(default).Y - target.TransformToVisual(null).TransformPoint(default).Y;

				popup.IsOpen = true;
				await WindowHelper.WaitFor(() => child.ActualHeight > 0);
				await WindowHelper.WaitForIdle();
				var expected = GetOffsetFromTarget();

				sv.ChangeView(null, 100, null, disableAnimation: true);
				await WindowHelper.WaitFor(() => Math.Abs(sv.VerticalOffset - 100) < 1, message: "The ScrollViewer should reach VerticalOffset 100.");
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(expected, GetOffsetFromTarget(), 1, "Popup content should follow its placement target when it scrolls.");
			}
			finally
			{
				popup.IsOpen = false;
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Open_And_PlacementTarget_Scrolls_To_Window_Edge_Then_Keeps_Side()
		{
			var target = new Border { Width = 100, Height = 30, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
			var spacer = new Border();
			var sv = new Microsoft.UI.Xaml.Controls.ScrollViewer
			{
				Content = new StackPanel { Children = { spacer, target, new Border { Height = 2000 } } },
			};
			var child = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			var popup = new Popup { Child = child, PlacementTarget = target, DesiredPlacement = PopupPlacementMode.Bottom };

			try
			{
				// The system bars may still be up while the window enters full screen, and a popup is kept out of them.
				using var _ = ScreenHelper.OverrideVisibleBounds(default, skipIfHasNativeUnsafeArea: false);
				WindowHelper.WindowContent = new Grid { Children = { sv, popup } };
				await WindowHelper.WaitForLoaded(target);

				// The target starts near the top, so the popup fits below it; scrolling back up then moves it to the bottom edge.
				var viewportHeight = sv.ActualHeight;
				spacer.Height = viewportHeight;
				await ScrollTo(viewportHeight - 50);

				double GetY(UIElement element) => element.TransformToVisual(null).TransformPoint(default).Y;

				popup.IsOpen = true;
				await WindowHelper.WaitFor(() => child.ActualHeight > 0);
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(GetY(child) >= GetY(target) + 30 - 1, "The popup should open below its target.");

				await ScrollTo(60);
				Assert.IsTrue(GetY(target) + 30 + 100 > viewportHeight, "The popup should no longer fit below its target.");

				await WindowHelper.WaitFor(
					() => Math.Abs(GetY(child) - (GetY(target) + 30)) < 1,
					message: "An open popup should keep the side it was placed on and stay below its target.");
			}
			finally
			{
				popup.IsOpen = false;
				WindowHelper.WindowContent = null;
			}

			async Task ScrollTo(double offset)
			{
				await WindowHelper.WaitForIdle();
				sv.ChangeView(null, offset, null, disableAnimation: true);
				await WindowHelper.WaitFor(() => Math.Abs(sv.VerticalOffset - offset) < 1, message: $"The ScrollViewer should reach VerticalOffset {offset}.");
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Flyout_Open_And_Target_Scrolls()
		{
			var target = new Border { Width = 100, Height = 30, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
			var sv = new Microsoft.UI.Xaml.Controls.ScrollViewer
			{
				Content = new StackPanel { Children = { new Border { Height = 200 }, target, new Border { Height = 2000 } } },
			};
			var content = new Border { Width = 80, Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			var flyout = new Flyout { Content = content };

			try
			{
				WindowHelper.WindowContent = sv;
				await WindowHelper.WaitForLoaded(target);

				flyout.ShowAt(target);
				await WindowHelper.WaitFor(() => content.ActualHeight > 0);
				await WindowHelper.WaitForIdle();

				double GetY(UIElement element) => element.TransformToVisual(null).TransformPoint(default).Y;
				var targetYBefore = GetY(target);
				var contentYBefore = GetY(content);

				sv.ChangeView(null, 100, null, disableAnimation: true);
				await WindowHelper.WaitFor(() => Math.Abs(sv.VerticalOffset - 100) < 1, message: "The ScrollViewer should reach VerticalOffset 100.");
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(targetYBefore - 100, GetY(target), 1, "The flyout target itself should have scrolled up by 100px.");
				Assert.IsTrue(flyout.IsOpen, "The flyout should still be open after scrolling.");
				Assert.AreEqual(contentYBefore, GetY(content), 1, "A flyout is placed when it opens: it should not follow its target when it scrolls.");
			}
			finally
			{
				flyout.Hide();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		public async Task When_Open_Without_Child_Then_Layout_Settles()
		{
			var popup = new Popup();
			var root = new StackPanel { Children = { new Border { Height = 10 }, popup } };

			try
			{
				await UITestHelper.Load(root, x => x.IsLoaded);

				// Throws a LayoutCycleException if the open popup keeps invalidating its own arrange. Laid out right away:
				// once the dispatcher is stuck in that loop, waiting for idle would never return.
				popup.IsOpen = true;
				root.InvalidateMeasure();
				root.UpdateLayout();
			}
			finally
			{
				popup.IsOpen = false;
				WindowHelper.WindowContent = null;
			}
		}

#if HAS_UNO // FeatureConfiguration is Uno-only
		[TestMethod]
		[CombinatorialData]
		public async Task When_ConstrainedByVisibleBounds(bool constrain)
		{
			var constrainedPreviously = FeatureConfiguration.Popup.ConstrainByVisibleBounds;
			var visibleBoundsDisposable = ScreenHelper.OverrideVisibleBounds(new Thickness(100, 100, 100, 100), false);
			try
			{
				FeatureConfiguration.Popup.ConstrainByVisibleBounds = constrain;

				var content = new Border
				{
					Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
					HorizontalAlignment = HorizontalAlignment.Stretch,
					VerticalAlignment = VerticalAlignment.Stretch,
				};
				var popup = new Popup
				{
					Child = content
				};

				popup.DesiredPlacement = PopupPlacementMode.Auto;
				popup.PlacementTarget = (FrameworkElement)WindowHelper.XamlRoot.Content;
				popup.XamlRoot = WindowHelper.XamlRoot;

				popup.IsOpen = true;

				await WindowHelper.WaitForLoaded(content);

				var xamlRoot = WindowHelper.XamlRoot;

				if (constrain)
				{
					var constrainedHeight = xamlRoot.VisualTree.VisibleBounds.Height;
					var constrainedWidth = xamlRoot.VisualTree.VisibleBounds.Width;
					Assert.AreEqual(constrainedHeight, content.ActualHeight);
					Assert.AreEqual(constrainedWidth, content.ActualWidth);
				}
				else
				{
					var unconstrainedHeight = xamlRoot.VisualTree.Size.Height;
					var unconstrainedWidth = xamlRoot.VisualTree.Size.Width;
					Assert.AreEqual(unconstrainedHeight, content.ActualHeight);
					Assert.AreEqual(unconstrainedWidth, content.ActualWidth);
				}
			}
			finally
			{
				visibleBoundsDisposable?.Dispose();
				FeatureConfiguration.Popup.ConstrainByVisibleBounds = constrainedPreviously;
			}
		}
#endif

#if HAS_UNO
		[TestMethod]
		public async Task When_Escape_Handled()
		{
			var popup = new Popup
			{
				Child = new Button { Content = "Test" }
			};
			popup.XamlRoot = WindowHelper.XamlRoot;

			Assert.IsFalse(popup.IsOpen);

			popup.IsOpen = true;

			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot));

			await WindowHelper.WaitForIdle();

			var args = new KeyRoutedEventArgs(popup, VirtualKey.Escape, VirtualKeyModifiers.None);
			popup.SafeRaiseEvent(UIElement.KeyDownEvent, args);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(args.Handled);
			Assert.IsFalse(popup.IsOpen);
			Assert.IsEmpty(VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot));

			popup.IsOpen = true;
			await WindowHelper.WaitForIdle();

			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot));

			popup.IsOpen = false;
		}

		[TestMethod]
		public async Task When_Escape_Canceled()
		{
			var menu = new MenuFlyout();
			menu.Items.Add(new MenuFlyoutItem() { Text = "Text" });
			menu.XamlRoot = WindowHelper.XamlRoot;

			var trigger = new Button();
			await UITestHelper.Load(trigger);

			Assert.IsEmpty(VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot));

			menu.ShowAt(trigger);

			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot));
			var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot)[0];

			menu.Closing += (_, e) => e.Cancel = true;

			var args = new KeyRoutedEventArgs(popup, VirtualKey.Escape, VirtualKeyModifiers.None);
			((UIElement)FocusManager.GetFocusedElement(WindowHelper.XamlRoot))!.SafeRaiseEvent(UIElement.KeyDownEvent, args);
			await WindowHelper.WaitForIdle();

			// It's unclear what the right behavior is, but we don't care.
			// This test just "documents" the current behavior, and can't run on WinUI.
#if __SKIA__
			Assert.IsTrue(args.Handled);
#else
			Assert.IsFalse(args.Handled);
#endif
			Assert.IsTrue(popup.IsOpen);
		}

		[TestMethod]
		[RunsOnUIThread]
		[CombinatorialData]
		public async Task When_CloseLightDismissablePopups(bool isLightDismissEnabled)
		{
			var popup = new Popup()
			{
				Child = new Button() { Content = "Test" },
				IsLightDismissEnabled = isLightDismissEnabled
			};
			try
			{
				TestServices.WindowHelper.WindowContent = popup;
				popup.IsOpen = true;
				await WindowHelper.WaitFor(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).Count > 0);
				var popupRoot = TestServices.WindowHelper.XamlRoot.VisualTree.PopupRoot;
				popupRoot.CloseLightDismissablePopups();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(!isLightDismissEnabled, popup.IsOpen);
			}
			finally
			{
				popup.IsOpen = false;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Islands)] // An island has no window to report a state for.
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25170")]
		public async Task When_Window_Deactivated_Then_LightDismiss_Popup_Closed()
		{
			var (isOpen, _) = await ChangeWindowActivationWithLightDismissPopup(CoreWindowActivationState.CodeActivated, CoreWindowActivationState.Deactivated);

			Assert.IsFalse(isOpen);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Islands)] // An island has no window to report a state for.
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25170")]
		public async Task When_Window_Activated_Then_LightDismiss_Popup_Left_Open()
		{
			var (isOpen, _) = await ChangeWindowActivationWithLightDismissPopup(CoreWindowActivationState.Deactivated, CoreWindowActivationState.PointerActivated);

			Assert.IsTrue(isOpen);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Islands)] // An island has no window to report a state for.
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25170")]
		public async Task When_Window_Deactivated_Then_Earlier_Handler_Sees_LightDismiss_Popup_Open()
		{
			var (_, wasOpenForHandler) = await ChangeWindowActivationWithLightDismissPopup(CoreWindowActivationState.CodeActivated, CoreWindowActivationState.Deactivated);

			Assert.IsTrue(wasOpenForHandler);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Islands)] // An island has no window to report a state for.
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25170")]
		public async Task When_Window_Deactivated_Then_LightDismiss_Popup_Without_Child_Left_Open()
		{
			var (isOpen, _) = await ChangeWindowActivationWithLightDismissPopup(CoreWindowActivationState.CodeActivated, CoreWindowActivationState.Deactivated, hasChild: false);

			Assert.IsTrue(isOpen);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Islands)] // An island has no window to report a state for.
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25170")]
		public async Task When_Window_Deactivated_And_Flyout_Closing_Canceled()
		{
			var nativeWindow = GetNativeWindowWrapper();
			var initialState = nativeWindow.ActivationState;
			var button = new Button() { Content = "Test" };
			var flyout = new Flyout() { Content = new TextBlock() { Text = "Flyout" } };
			var cancelClosing = true;
			var closingCount = 0;
			flyout.Closing += (_, e) =>
			{
				closingCount++;
				e.Cancel = cancelClosing;
			};

			try
			{
				nativeWindow.ActivationState = CoreWindowActivationState.CodeActivated;
				WindowHelper.WindowContent = button;
				await WindowHelper.WaitForLoaded(button);

				flyout.ShowAt(button);
				await WindowHelper.WaitFor(() => flyout.IsOpen);

				nativeWindow.ActivationState = CoreWindowActivationState.Deactivated;
				await WindowHelper.WaitForIdle();

				// The flyout is asked once, and stays open when it declines.
				Assert.AreEqual(1, closingCount);
				Assert.IsTrue(flyout.IsOpen);
			}
			finally
			{
				nativeWindow.ActivationState = initialState;
				cancelClosing = false;
				flyout.Hide();
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25170")]
		public async Task When_XamlRoot_Changed_Without_Resize_Then_LightDismiss_Popup_Left_Open()
		{
			var popup = new Popup
			{
				Child = new Button() { Content = "Test" },
				IsLightDismissEnabled = true
			};

			try
			{
				WindowHelper.WindowContent = popup;
				popup.IsOpen = true;
				await WindowHelper.WaitFor(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).Count > 0);

				// What a change of the scale or of the visibility of the host raises.
				WindowHelper.XamlRoot.RaiseChangedEvent();
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(popup.IsOpen);
			}
			finally
			{
				popup.IsOpen = false;
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Islands)] // An island has no window to report a state for.
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25170")]
		public async Task When_Window_Resized_Then_LightDismiss_Popup_Closed()
		{
			var nativeWindow = GetNativeWindowWrapper();
			var initialBounds = nativeWindow.Bounds;
			var popup = new Popup
			{
				Child = new Button() { Content = "Test" },
				IsLightDismissEnabled = true
			};

			try
			{
				WindowHelper.WindowContent = popup;
				popup.IsOpen = true;
				await WindowHelper.WaitFor(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).Count > 0);
				Assert.IsTrue(popup.IsOpen);

				// What the host reports when its window is resized.
				var resizedBounds = initialBounds;
				resizedBounds.Width += 20;
				resizedBounds.Height += 20;
				nativeWindow.Bounds = resizedBounds;

				await WindowHelper.WaitFor(() => !popup.IsOpen);
			}
			finally
			{
				nativeWindow.Bounds = initialBounds;
				popup.IsOpen = false;
				WindowHelper.WindowContent = null;
			}
		}

		// The wrapper through which the tests have their window report a state.
		private static NativeWindowWrapperBase GetNativeWindowWrapper()
		{
			var nativeWindow = WindowHelper.XamlRoot.HostWindow?.NativeWrapper as NativeWindowWrapperBase;
			Assert.IsNotNull(nativeWindow, "The window the tests run in should have a native wrapper.");
			return nativeWindow;
		}

		// Opens a light dismiss popup in a window that reports the first activation state, then has the window report the
		// second one. Returns whether the popup is open after that, and whether it was for a Window.Activated handler
		// added before the popup opened.
		private static async Task<(bool isOpen, bool wasOpenForHandler)> ChangeWindowActivationWithLightDismissPopup(
			CoreWindowActivationState openedIn,
			CoreWindowActivationState changedTo,
			bool hasChild = true)
		{
			var window = WindowHelper.XamlRoot.HostWindow;
			var nativeWindow = GetNativeWindowWrapper();
			var initialState = nativeWindow.ActivationState;
			var popup = new Popup
			{
				Child = hasChild ? new Button() { Content = "Test" } : null,
				IsLightDismissEnabled = true
			};
			var wasOpenForHandler = false;
			void OnActivated(object sender, WindowActivatedEventArgs e) => wasOpenForHandler = popup.IsOpen;

			try
			{
				nativeWindow.ActivationState = openedIn;
				window.Activated += OnActivated;

				WindowHelper.WindowContent = popup;
				popup.IsOpen = true;
				await WindowHelper.WaitFor(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).Count > 0);

				nativeWindow.ActivationState = changedTo;
				await WindowHelper.WaitForIdle();

				return (popup.IsOpen, wasOpenForHandler);
			}
			finally
			{
				window.Activated -= OnActivated;
				nativeWindow.ActivationState = initialState;
				popup.IsOpen = false;
				WindowHelper.WindowContent = null;
			}
		}
#endif

		[TestMethod]
		public async Task When_Multiple_Popups_Opened_Order_Is_Most_Recent_First()
		{
			// This test validates that GetOpenPopupsForXamlRoot returns popups in order
			// with the most recently opened popup at the head (index 0)
			var popup1 = new Popup
			{
				Child = new Button { Content = "Popup 1" }
			};
			popup1.XamlRoot = WindowHelper.XamlRoot;

			var popup2 = new Popup
			{
				Child = new Button { Content = "Popup 2" }
			};
			popup2.XamlRoot = WindowHelper.XamlRoot;

			var popup3 = new Popup
			{
				Child = new Button { Content = "Popup 3" }
			};
			popup3.XamlRoot = WindowHelper.XamlRoot;

			try
			{
				// Open popups in sequence: 1, 2, 3
				popup1.IsOpen = true;
				await WindowHelper.WaitForIdle();

				popup2.IsOpen = true;
				await WindowHelper.WaitForIdle();

				popup3.IsOpen = true;
				await WindowHelper.WaitForIdle();

				var openPopups = VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot);

				// Verify count
				Assert.HasCount(3, openPopups, "Should have 3 open popups");

				// Verify order: most recently opened (popup3) should be first
				Assert.AreSame(popup3, openPopups[0], "Most recently opened popup should be at index 0");
				Assert.AreSame(popup2, openPopups[1], "Second most recently opened popup should be at index 1");
				Assert.AreSame(popup1, openPopups[2], "First opened popup should be at index 2");
			}
			finally
			{
				popup1.IsOpen = false;
				popup2.IsOpen = false;
				popup3.IsOpen = false;
			}
		}

		private static bool CanReach(DependencyObject startingElement, DependencyObject targetElement)
		{
			var currentElement = startingElement;
			while (currentElement != null)
			{
				if (currentElement == targetElement)
				{
					return true;
				}

				// Quoting WCT DataGrid:
				//		// Walk up the visual tree. Try using the framework element's
				//		// parent.  We do this because Popups behave differently with respect to the visual tree,
				//		// and it could have a parent even if the VisualTreeHelper doesn't find it.
				DependencyObject parent = null;
				if (currentElement is FrameworkElement fe)
				{
					parent = fe.Parent;
				}
				if (parent == null)
				{
					parent = VisualTreeHelper.GetParent(currentElement);
				}

				currentElement = parent;
			}

			// Did not hit targetElement
			return false;
		}
	}
}
