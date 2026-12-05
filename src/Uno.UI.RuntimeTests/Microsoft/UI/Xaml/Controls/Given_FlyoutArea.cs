using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using Combinatorial.MSTest;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// The area a flyout is placed in, and the sizes FlyoutBase::Open gives its presenter on each open.
	[TestClass]
	[RunsOnUIThread]
	public class Given_FlyoutArea
	{
		private static Size Window => TestServices.WindowHelper.XamlRoot.Size;

		private static double Pixel => 1 / TestServices.WindowHelper.XamlRoot.RasterizationScale;

		// FlyoutBase::Open gives a full presenter its area as Width/Height and a placed one NaN, on every open: switching the
		// placement between opens leaves nothing of the previous open behind.
		[TestMethod]
		public async Task When_Placement_Switches_Between_Opens_Then_Presenter_Gets_That_Placements_Size()
		{
			var flyout = new Flyout
			{
				Content = new Border { Width = 200, Height = 100 },
				ShouldConstrainToRootBounds = true,
				FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
				{
					Setters =
					{
						new Setter(FrameworkElement.MaxWidthProperty, 300.0),
						new Setter(FrameworkElement.MaxHeightProperty, 200.0),
					},
				},
			};
			var target = await LoadTarget(VerticalAlignment.Top);

			foreach (var placement in new[] { FlyoutPlacementMode.Full, FlyoutPlacementMode.Bottom, FlyoutPlacementMode.Full, FlyoutPlacementMode.Bottom })
			{
				flyout.Placement = placement;
				var presenter = await Open(flyout, target);
				try
				{
					if (placement == FlyoutPlacementMode.Full)
					{
						Assert.AreEqual(300, presenter.Width, Pixel, $"{placement}: Width");
						Assert.AreEqual(200, presenter.Height, Pixel, $"{placement}: Height");
					}
					else
					{
						Assert.IsTrue(double.IsNaN(presenter.Width), $"{placement}: Width {presenter.Width}");
						Assert.IsTrue(double.IsNaN(presenter.Height), $"{placement}: Height {presenter.Height}");
						Assert.IsTrue(presenter.ActualWidth < 300 && presenter.ActualHeight < 200, $"{placement}: {presenter.ActualWidth} x {presenter.ActualHeight}");
					}
				}
				finally
				{
					await Close(flyout);
				}
			}
		}

#if HAS_UNO
		// Date and time picker flyouts are hosted by the plain PopupPanel, which doesn't size the presenter to its place: they
		// keep their own size whatever the placement, and the Width of their style on every later open.
		[TestMethod]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Picker_Flyout_Opened_Full_Then_Reopened_It_Keeps_Its_Size(bool date)
		{
			var styleWidth = date ? 296 : 242;
			FlyoutBase flyout = date ? new DatePickerFlyout() : new TimePickerFlyout();
			var target = await LoadTarget(VerticalAlignment.Center);

			foreach (var placement in new[] { FlyoutPlacementMode.Full, FlyoutPlacementMode.Right, FlyoutPlacementMode.Full })
			{
				flyout.Placement = placement;
				var presenter = await Open(flyout, target);
				try
				{
					Assert.AreEqual(styleWidth, presenter.Width, $"{placement}: Width");
					Assert.AreEqual(styleWidth, presenter.ActualWidth, Pixel, $"{placement}: ActualWidth");
					Assert.IsTrue(presenter.ActualHeight > 300, $"{placement}: ActualHeight {presenter.ActualHeight}");
				}
				finally
				{
					await Close(flyout);
				}
			}
		}

		// The rule for a full flyout, by presenter kind, a phone's bars (simulated with the insets of a Pixel 5 emulator) and the
		// input pane (simulated, from 60 % of the window down):
		// - a presenter whose maximum size reaches the window's on both axes is stretched: it covers the window, bars included
		//   (FeatureConfiguration.Popup.ConstrainByVisibleBounds is false by default); with the pane up it ends at the pane and keeps
		//   its top;
		// - any other is a card: it is placed in the visible bounds less the input pane (FlyoutBase::CalculateAvailableWindowRect),
		//   capped at its maximum size and centered there (CalculatePlacementPrivate), even when one axis has no maximum size.
		// Once the pane hides, the flyout is placed again in its whole area (FlyoutBase::NotifyInputPaneStateChange).
		[TestMethod]
		[CombinatorialData]
		public async Task When_Full_Flyout_Then_Placed_By_Kind_Bars_And_Input_Pane(
			[CombinatorialValues("Stretched", "Card", "TallCard", "WidthCapped", "HeightCapped", "Default", "Menu")] string kind,
			[CombinatorialValues("None", "StatusAndThreeButtonNavigation", "StatusAndGestureNavigation", "Cutout")] string bars,
			[CombinatorialValues("Hidden", "Shown", "ShownThenHidden")] string inputPane)
		{
			var window = Window;
			FlyoutBase flyout = kind == "Menu"
				? new MenuFlyout { Placement = FlyoutPlacementMode.Full, Items = { new MenuFlyoutItem { Text = "First" }, new MenuFlyoutItem { Text = "Second" } } }
				: new Flyout
				{
					Placement = FlyoutPlacementMode.Full,
					Content = new Border { Child = new TextBlock { Text = "Full" } },
					FlyoutPresenterStyle = kind == "Default" ? null : PresenterStyle(kind, window),
				};

			var target = await LoadTarget(VerticalAlignment.Top);
			var input = InputPane.GetForCurrentView();
			using var _ = ScreenHelper.OverrideVisibleBounds(SimulatedBars(bars), skipIfHasNativeUnsafeArea: false);
			try
			{
				if (inputPane != "Hidden")
				{
					var paneTop = Math.Round(window.Height * 0.6);
					input.OccludedRect = new Rect(0, paneTop, window.Width, window.Height - paneTop);
				}

				var presenter = await Open(flyout, target);
				AssertPlacedByTheRule(presenter, $"{kind}, {bars}, pane {inputPane}");

				if (inputPane == "ShownThenHidden")
				{
					input.OccludedRect = new Rect(0, 0, 0, 0);
					var expected = ExpectedFullRect(presenter);
					await TestServices.WindowHelper.WaitFor(() => Math.Abs(presenter.ActualHeight - expected.Height) <= Pixel, message: $"ActualHeight {presenter.ActualHeight} once the pane hides, expected {expected.Height}");
					await TestServices.WindowHelper.WaitForIdle();
					AssertPlacedByTheRule(presenter, $"{kind}, {bars}, pane hidden again");
				}
			}
			finally
			{
				await Close(flyout);
				input.OccludedRect = new Rect(0, 0, 0, 0);
				await TestServices.WindowHelper.WaitForIdle();
			}
		}

		// The one choice the rule leaves open: with the input pane up, a stretched full flyout keeps its top (covering the status bar)
		// or, as WinUI's container would, starts below the status bar. Either way it ends at the pane.
		[TestMethod]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Stretched_Full_Flyout_And_Input_Pane_Then_Its_Top_Follows_The_Setting(bool keepsTop)
		{
			var window = Window;
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.Full,
				Content = new Border { Child = new TextBlock { Text = "Full" } },
				FlyoutPresenterStyle = PresenterStyle("Stretched", window),
			};

			var target = await LoadTarget(VerticalAlignment.Top);
			var input = InputPane.GetForCurrentView();
			var previous = PopupPanel.StretchedFullFlyoutKeepsTopAboveInputPane;
			using var _ = ScreenHelper.OverrideVisibleBounds(SimulatedBars("StatusAndThreeButtonNavigation"), skipIfHasNativeUnsafeArea: false);
			try
			{
				PopupPanel.StretchedFullFlyoutKeepsTopAboveInputPane = keepsTop;
				var paneTop = Math.Round(window.Height * 0.6);
				input.OccludedRect = new Rect(0, paneTop, window.Width, window.Height - paneTop);

				var presenter = await Open(flyout, target);
				var bounds = Bounds(presenter);
				var visible = TestServices.WindowHelper.XamlRoot.VisualTree.VisibleBounds;
				Assert.AreEqual(keepsTop ? 0 : visible.Top, bounds.Top, Pixel, "Top");
				Assert.AreEqual(paneTop, bounds.Bottom, Pixel, "Bottom");
			}
			finally
			{
				PopupPanel.StretchedFullFlyoutKeepsTopAboveInputPane = previous;
				await Close(flyout);
				input.OccludedRect = new Rect(0, 0, 0, 0);
				await TestServices.WindowHelper.WaitForIdle();
			}
		}

		// The same rule with the device's own bars and the real soft keyboard, shown by focusing a TextBox at the flyout's bottom:
		// the TextBox stays above the keyboard.
		[TestMethod]
		[DataRow("Stretched")]
		[DataRow("Card")]
		[DataRow("TallCard")]
		[DataRow("WidthCapped")]
		[DataRow("Default")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaAndroid)]
		public async Task When_TextBox_In_Full_Flyout_Focused_Then_The_Keyboard_Leaves_It_Visible(string kind)
		{
			var window = Window;
			var box = new TextBox { Text = "type", VerticalAlignment = VerticalAlignment.Bottom };
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.Full,
				Content = new Grid { Children = { box } },
				FlyoutPresenterStyle = kind == "Default" ? null : PresenterStyle(kind, window),
			};

			var target = await LoadTarget(VerticalAlignment.Top);
			var input = InputPane.GetForCurrentView();
			try
			{
				var presenter = await Open(flyout, target);
				AssertPlacedByTheRule(presenter, $"{kind}, before the keyboard");

				box.Focus(FocusState.Pointer);
				input.TryShow();
				try
				{
					await TestServices.WindowHelper.WaitFor(() => input.OccludedRect.Height > 0, timeoutMS: 8000);
				}
				catch (Exception)
				{
					Assert.Inconclusive("The soft keyboard didn't show.");
				}

				var expected = ExpectedFullRect(presenter);
				await TestServices.WindowHelper.WaitFor(() => Math.Abs(Bounds(presenter).Bottom - expected.Bottom) <= Pixel, message: $"presenter {Bounds(presenter)} once the keyboard shows, expected {expected}");
				await TestServices.WindowHelper.WaitForIdle();
				AssertPlacedByTheRule(presenter, $"{kind}, keyboard {input.OccludedRect}");
				Assert.IsTrue(Bounds(box).Bottom <= input.OccludedRect.Top + Pixel, $"TextBox {Bounds(box)} under the keyboard {input.OccludedRect}");

				input.TryHide();
				await TestServices.WindowHelper.WaitFor(() => input.OccludedRect.Height == 0, timeoutMS: 8000);
				expected = ExpectedFullRect(presenter);
				await TestServices.WindowHelper.WaitFor(() => Math.Abs(Bounds(presenter).Bottom - expected.Bottom) <= Pixel, message: $"presenter {Bounds(presenter)} once the keyboard hides, expected {expected}");
				await TestServices.WindowHelper.WaitForIdle();
				AssertPlacedByTheRule(presenter, $"{kind}, keyboard hidden again");
			}
			finally
			{
				input.TryHide();
				await Close(flyout);
			}
		}

		// The insets of a Pixel 5 emulator (dip): status bar with the camera cutout 52.73, three-button navigation bar 48, gesture
		// handle 16; in landscape the cutout is on the left (49.45), the status bar 28 and the navigation bar on the right (48).
		private static Thickness SimulatedBars(string bars) => bars switch
		{
			"StatusAndThreeButtonNavigation" => new Thickness(0, 52.73, 0, 48),
			"StatusAndGestureNavigation" => new Thickness(0, 52.73, 0, 16),
			"Cutout" => new Thickness(49.45, 28, 48, 0),
			_ => new Thickness(0),
		};

		// Stretched: no maximum size, stretched to its area. Card: 300 x 200 at most. TallCard: 300 wide, and 10 shorter than the
		// window at most, so taller than the visible bounds when the bars take more than that. WidthCapped: 300 wide at most, no
		// maximum height. HeightCapped: 200 high at most, no maximum width.
		private static Style PresenterStyle(string kind, Size window)
		{
			var style = new Style(typeof(FlyoutPresenter));
			style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
			if (kind == "Stretched")
			{
				style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, double.PositiveInfinity));
				style.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, double.PositiveInfinity));
				style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch));
				style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch));
				style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Stretch));
			}
			else
			{
				style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, kind == "HeightCapped" ? double.PositiveInfinity : 300.0));
				style.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, kind switch
				{
					"TallCard" => window.Height - 10,
					"WidthCapped" => double.PositiveInfinity,
					_ => 200.0,
				}));
				style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Stretch));
			}
			return style;
		}

		// The rule: where the presenter should be, given the visible bounds and the input pane now. A presenter whose maximum size
		// reaches the window's on both axes covers the window (above the pane when it's up, keeping its top); any other is capped
		// at its maximum size and centered in the visible bounds less the pane.
		private static Rect ExpectedFullRect(FrameworkElement presenter)
		{
			var window = Window;
			var visible = TestServices.WindowHelper.XamlRoot.VisualTree.VisibleBounds;
			var pane = InputPane.GetForCurrentView().OccludedRect;
			var paneUp = pane.Height > 0 && pane.Top < window.Height;
			var areaBottom = paneUp ? Math.Min(visible.Bottom, pane.Top) : visible.Bottom;
			var area = new Rect(visible.Left, visible.Top, visible.Width, Math.Max(0, areaBottom - visible.Top));

			if (presenter.MaxWidth >= window.Width && presenter.MaxHeight >= window.Height)
			{
				return new Rect(0, 0, window.Width, paneUp ? area.Bottom : window.Height);
			}

			var width = Math.Min(presenter.MaxWidth, area.Width);
			var height = Math.Min(presenter.MaxHeight, area.Height);
			return new Rect(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
		}

		private static void AssertPlacedByTheRule(FrameworkElement presenter, string context)
		{
			var expected = ExpectedFullRect(presenter);
			var bounds = Bounds(presenter);
			var message = $"{context}: presenter {bounds}, expected {expected}, visible {TestServices.WindowHelper.XamlRoot.VisualTree.VisibleBounds}, pane {InputPane.GetForCurrentView().OccludedRect}";
			Assert.AreEqual(expected.Left, bounds.Left, Pixel, "Left: " + message);
			Assert.AreEqual(expected.Top, bounds.Top, Pixel, "Top: " + message);
			Assert.AreEqual(expected.Width, bounds.Width, Pixel, "Width: " + message);
			Assert.AreEqual(expected.Height, bounds.Height, Pixel, "Height: " + message);
		}

		private static Rect Bounds(FrameworkElement element) => element.TransformToVisual(null).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

		// With the bars simulated, a flyout placed next to its target, a picker flyout and a menu stay inside the visible bounds.
		[TestMethod]
		[DataRow("Top")]
		[DataRow("Bottom")]
		[DataRow("Left")]
		[DataRow("Right")]
		[DataRow("TimePicker")]
		[DataRow("Menu")]
		public async Task When_Visible_Bounds_Are_Smaller_Than_The_Window_Then_Placed_Flyout_Stays_In_Them(string kind)
		{
			FlyoutBase flyout = kind switch
			{
				"TimePicker" => new TimePickerFlyout(),
				"Menu" => new MenuFlyout { Items = { new MenuFlyoutItem { Text = "First" }, new MenuFlyoutItem { Text = "Second" } } },
				_ => new Flyout { Placement = Enum.Parse<FlyoutPlacementMode>(kind), Content = new Border { Width = 120, Height = 60 } },
			};

			var target = await LoadTarget(VerticalAlignment.Center);
			using var _ = ScreenHelper.OverrideVisibleBounds(new Thickness(0, 24, 0, 48), skipIfHasNativeUnsafeArea: false);
			try
			{
				var presenter = await Open(flyout, target);
				var bounds = presenter.TransformToVisual(null).TransformBounds(new Rect(0, 0, presenter.ActualWidth, presenter.ActualHeight));
				var visible = TestServices.WindowHelper.XamlRoot.VisualTree.VisibleBounds;

				Assert.IsTrue(bounds.Top >= visible.Top - Pixel && bounds.Bottom <= visible.Bottom + Pixel, $"{bounds} outside {visible}");
				Assert.IsTrue(bounds.Left >= visible.Left - Pixel && bounds.Right <= visible.Right + Pixel, $"{bounds} outside {visible}");
			}
			finally
			{
				await Close(flyout);
			}
		}
#endif

		private static async Task<Button> LoadTarget(VerticalAlignment alignment)
		{
			var target = new Button { Content = "Open", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = alignment };
			TestServices.WindowHelper.WindowContent = new Grid { Children = { target } };
			await TestServices.WindowHelper.WaitForLoaded(target);
			return target;
		}

		private static async Task<FrameworkElement> Open(FlyoutBase flyout, FrameworkElement target)
		{
			flyout.ShowAt(target);
			FrameworkElement presenter = null;
			await TestServices.WindowHelper.WaitFor(() => (presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(target.XamlRoot).LastOrDefault()?.Child as FrameworkElement) is { IsLoaded: true, ActualHeight: > 0 });
			await TestServices.WindowHelper.WaitForIdle();
			return presenter;
		}

		private static async Task Close(FlyoutBase flyout)
		{
			flyout.Hide();
			await TestServices.WindowHelper.WaitFor(() => !VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).Any());

			// A flyout reopened while its close is still pending doesn't open (ShowAtCore).
			await Task.Delay(500);
			await TestServices.WindowHelper.WaitForIdle();
		}
	}
}
