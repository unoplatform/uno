// These tests drive the InputPane.OccludedRect setter, which is Uno-internal:
// on native WinUI the property is read-only (the OS owns the input pane).
#if HAS_UNO
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Uno.Disposables;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using Windows.UI.ViewManagement;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_ViewManagement;

[TestClass]
public class Given_InputPane
{
	// WinUI keeps the focused element this far from the input pane (ExtraPixelsForBringIntoView).
	private const double BringIntoViewPadding = 20;

	// The keyboard is simulated through OccludedRect. Each field keeps the real one hidden: on a device or emulator, it would
	// report its own occlusion over the simulated one whenever it shows or hides.

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_OccludedRect_Set_Then_Focused_TextBox_Scrolled_Into_View()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "bottom" };
		var scrollViewer = new ScrollViewer
		{
			Content = new StackPanel
			{
				Children =
				{
					new Border { Height = 2000 },
					textBox,
				},
			},
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(scrollViewer);

			// The ScrollViewer is at its end, so only the root can move the TextBox above the keyboard.
			scrollViewer.ChangeView(null, scrollViewer.ScrollableHeight, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var occludedTop = OccludeBelow(inputPane, WindowHeight / 2);

			await WaitForAboveOcclusion(textBox, occludedTop);
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Focused_TextBox_Has_Content_Below_Then_Scrolled_Above_Occlusion()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "middle" };
		var scrollViewer = new ScrollViewer
		{
			Content = new StackPanel
			{
				Children =
				{
					new Border { Height = 1200 },
					textBox,
					new Border { Height = 800 },
				},
			},
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(scrollViewer);

			// Park the TextBox in the lower part of the viewport, with content below it.
			scrollViewer.ChangeView(null, 1240 - (0.55 * scrollViewer.ActualHeight), null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var occludedTop = WindowHeight / 2;
			Assert.IsTrue(GetBottom(textBox) > occludedTop, "Test setup: the TextBox must start below the keyboard top.");

			OccludeBelow(inputPane, occludedTop);

			await WaitForAboveOcclusion(textBox, occludedTop);
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	// Mirrors a details side panel whose own ScrollViewer starts just above the keyboard: no scroll inside the
	// panel can clear the focused field, so the whole content has to move up.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Field_In_Panel_Starting_Near_Occlusion_Then_Brought_Above_It()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "panel field" };
		var panel = new ScrollViewer
		{
			Content = new StackPanel
			{
				Children =
				{
					textBox,
					new Border { Height = 2000 },
				},
			},
		};
		var header = new Border();
		var root = new Grid
		{
			RowDefinitions =
			{
				new RowDefinition { Height = new GridLength(WindowHeight * 0.55) },
				new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
			},
			Children = { header, panel },
		};
		Grid.SetRow(panel, 1);

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(root);
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			// Only a sliver of the panel stays visible above the keyboard, less than the field height.
			var occludedTop = OccludeBelow(inputPane, GetTop(panel) + 20);

			await WaitForAboveOcclusion(textBox, occludedTop);
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Field_Not_In_ScrollViewer_Then_Brought_Above_Occlusion()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "bottom", VerticalAlignment = VerticalAlignment.Bottom };
		var root = new Grid { Children = { textBox } };

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(root);
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var occludedTop = OccludeBelow(inputPane, WindowHeight * 0.6);

			await WaitForAboveOcclusion(textBox, occludedTop);
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Focus_Moves_While_Occluded_Then_New_Field_Brought_Above_Occlusion()
	{
		var first = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "first" };
		var second = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "second" };
		var root = new Grid
		{
			Children =
			{
				new StackPanel
				{
					VerticalAlignment = VerticalAlignment.Bottom,
					Children = { first, new Border { Height = 100 }, second },
				},
			},
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(root);
			Assert.IsTrue(first.Focus(FocusState.Programmatic), "First TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			// Tall enough that revealing the first field leaves the second one behind the keyboard.
			var occludedTop = OccludeBelow(inputPane, WindowHeight * 0.5);
			await WaitForAboveOcclusion(first, occludedTop);
			Assert.IsTrue(GetBottom(second) > occludedTop, "Test setup: the second TextBox must still be behind the keyboard.");

			await MoveFocusKeepingOcclusion(second, inputPane, occludedTop);

			await WaitForAboveOcclusion(second, occludedTop);
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	// Moving the content must keep hit-testing aligned with what is drawn, or a tap lands on another element.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Content_Moved_Above_Occlusion_Then_Tap_Hits_Rendered_Element()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "field" };
		var button = new Button { Content = "Tap me", Height = 40 };
		var clicks = 0;
		button.Click += (_, _) => clicks++;
		var root = new Grid
		{
			Children =
			{
				new StackPanel
				{
					VerticalAlignment = VerticalAlignment.Bottom,
					Children = { button, textBox },
				},
			},
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(root);
			var buttonTopBefore = GetTop(button);
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var occludedTop = OccludeBelow(inputPane, WindowHeight * 0.6);
			await WaitForAboveOcclusion(textBox, occludedTop);
			Assert.IsTrue(GetTop(button) < buttonTopBefore - 1, "Test setup: the content must have moved up.");

			var buttonTopLeft = button.TransformToVisual(null).TransformPoint(default);
			using var finger = InputInjector.TryCreate()?.GetFinger() ?? throw new System.InvalidOperationException("Failed to create finger");
			finger.Tap(new Point(buttonTopLeft.X + button.ActualWidth / 2, buttonTopLeft.Y + button.ActualHeight / 2));
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, clicks, "A tap at the button's rendered position must hit the button.");
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	// A test that left the keyboard up hands the next one moved content: the test input helpers must still hit their target.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Content_Moved_Above_Occlusion_Then_InputHelper_Tap_Hits_Element()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "field" };
		var button = new Button { Content = "Tap me", Height = 40 };
		var clicks = 0;
		button.Click += (_, _) => clicks++;
		var root = new Grid
		{
			Children =
			{
				new StackPanel
				{
					VerticalAlignment = VerticalAlignment.Bottom,
					Children = { button, textBox },
				},
			},
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(root);
			var buttonTopBefore = GetTop(button);
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var occludedTop = OccludeBelow(inputPane, WindowHeight * 0.6);
			await WaitForAboveOcclusion(textBox, occludedTop);
			Assert.IsTrue(GetTop(button) < buttonTopBefore - button.ActualHeight, "Test setup: the content must have moved up by more than the button's height.");

			InputHelper.Tap(button);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, clicks, "InputHelper.Tap must hit the button where it is rendered.");
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	// The content stays moved while a field higher up takes focus, so the suggestion list has to be placed in window
	// coordinates: in content coordinates it sees room above that is actually off screen, and opens over the field.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_AutoSuggestBox_In_Moved_Content_Then_Suggestions_Fit_Visible_Area()
	{
		var autoSuggestBox = new AutoSuggestBox { MaxSuggestionListHeight = 2000 };
		var bottomField = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "bottom" };
		var root = new Grid
		{
			Children =
			{
				new StackPanel
				{
					VerticalAlignment = VerticalAlignment.Bottom,
					Children = { autoSuggestBox, new Border { Height = 260 }, bottomField },
				},
			},
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(root);
			Assert.IsTrue(bottomField.Focus(FocusState.Programmatic), "Bottom TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var occludedTop = OccludeBelow(inputPane, WindowHeight * 0.6);
			using var keepOcclusion = KeepOcclusion(inputPane, occludedTop);
			await WaitForAboveOcclusion(bottomField, occludedTop);

			var textBox = (TextBox)autoSuggestBox.GetTemplateChild("TextBox");
			textBox.PreventKeyboardDisplayOnProgrammaticFocus = true;
			await MoveFocusKeepingOcclusion(textBox, inputPane, occludedTop);
			Assert.IsTrue(GetTop(textBox) > 0 && GetBottom(textBox) < occludedTop, "Test setup: the AutoSuggestBox must be visible above the keyboard.");

			// Setting the items once the template is applied refreshes and places the list, as typing would.
			autoSuggestBox.ItemsSource = Enumerable.Range(0, 30).Select(i => $"Suggestion {i}").ToList();
			autoSuggestBox.IsSuggestionListOpen = true;
			var popup = (Popup)autoSuggestBox.GetTemplateChild("SuggestionsPopup");
			await WindowHelper.WaitFor(() => popup.IsOpen && popup.Child is FrameworkElement { ActualHeight: > 100 }, message: "The suggestion list did not open with its items.");
			await WindowHelper.WaitForIdle();

			var list = (FrameworkElement)popup.Child;
			var coversField = GetBottom(list) > GetTop(textBox) + 0.5 && GetTop(list) < GetBottom(textBox) - 0.5;
			Assert.IsFalse(coversField, $"The suggestion list ({GetTop(list):F1}-{GetBottom(list):F1}) covers the field being typed in ({GetTop(textBox):F1}-{GetBottom(textBox):F1}).");
			Assert.IsTrue(GetTop(list) >= -0.5, $"The suggestion list (top {GetTop(list):F1}) was placed above the top of the window.");
			Assert.IsTrue(GetBottom(list) <= occludedTop + 0.5, $"The suggestion list (bottom {GetBottom(list):F1}) was placed behind the keyboard ({occludedTop:F1}).");
		}
		finally
		{
			VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).ToList().ForEach(p => p.IsOpen = false);
			await ClearOcclusion(inputPane);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.IOS)] // iOS CI: the content does not scroll back once the occlusion clears
	public async Task When_OccludedRect_Cleared_Then_Content_Restored()
	{
		var appPadding = new Thickness(10, 20, 30, 40);
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "bottom" };
		var scrollViewer = new ScrollViewer
		{
			Padding = appPadding,
			Content = new StackPanel
			{
				Children =
				{
					new Border { Height = 2000 },
					textBox,
				},
			},
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(scrollViewer);

			scrollViewer.ChangeView(null, scrollViewer.ScrollableHeight, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();
			var textBoxTopBefore = GetTop(textBox);

			var occludedTop = OccludeBelow(inputPane, WindowHeight / 2);
			await WaitForAboveOcclusion(textBox, occludedTop);

			await ClearOcclusion(inputPane, clearContent: false);

			await WindowHelper.WaitFor(
				() => System.Math.Abs(GetTop(textBox) - textBoxTopBefore) < 0.5,
				message: $"The TextBox did not return to its position once the keyboard hid (top {GetTop(textBox)}, was {textBoxTopBefore}).");
			Assert.AreEqual(appPadding, scrollViewer.Padding, "The app-set ScrollViewer.Padding must be left untouched.");
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	// The keyboard hides while the window has no content, e.g. while an app swaps its root page: the root must still be restored.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26579")]
	public async Task When_OccludedRect_Cleared_Without_Window_Content_Then_Next_Content_Not_Moved()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "bottom" };
		var scrollViewer = new ScrollViewer
		{
			Content = new StackPanel
			{
				Children =
				{
					new Border { Height = 2000 },
					textBox,
				},
			},
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(scrollViewer);

			scrollViewer.ChangeView(null, scrollViewer.ScrollableHeight, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var occludedTop = OccludeBelow(inputPane, WindowHeight / 2);
			await WaitForAboveOcclusion(textBox, occludedTop);

			WindowHelper.WindowContent = null;
			inputPane.OccludedRect = new Rect(0, 0, 0, 0);
			await WindowHelper.WaitForIdle();

			// Bringing an element near the bottom into view must not move the root: the keyboard is gone.
			var bottomButton = new Button { Content = "bottom", VerticalAlignment = VerticalAlignment.Bottom };
			var page = new Grid { Children = { bottomButton } };
			await UITestHelper.Load(page);
			bottomButton.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, GetTop(page), 0.5, "The content was left moved for a keyboard that is no longer shown.");
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	// A sign-in card centered in a full-window ScrollViewer, far above the keyboard, must not move.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Focused_Element_Not_Occluded_Then_Centered_Content_Is_Not_Moved()
	{
		var (scrollViewer, card, textBox) = BuildCenteredCardPage();

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(scrollViewer);
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var cardTopBefore = GetTop(card);
			var occludedTop = WindowHeight * 0.75;
			Assert.IsTrue(GetBottom(textBox) + BringIntoViewPadding < occludedTop, "Test setup: the focused TextBox must start above the keyboard top.");

			OccludeBelow(inputPane, occludedTop);
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(cardTopBefore, GetTop(card), 0.5, $"Centered card moved by {cardTopBefore - GetTop(card):F1}px although nothing was occluded.");
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	// An app that handles InputPane.Showing and sets EnsuredFocusedElementInView owns the adjustment,
	// so the framework must leave the layout alone entirely.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Android)] // Android CI: the baseline is captured with the layout already shifted
	public async Task When_App_Ensured_Focused_Element_In_View_Then_Layout_Untouched()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "bottom", VerticalAlignment = VerticalAlignment.Bottom };
		var root = new Grid { Children = { textBox } };

		var inputPane = InputPane.GetForCurrentView();
		TypedEventHandler<InputPane, InputPaneVisibilityEventArgs> handler =
			(_, args) => args.EnsuredFocusedElementInView = true;
		inputPane.Showing += handler;
		inputPane.Hiding += handler;
		try
		{
			await UITestHelper.Load(root);
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();
			var textBoxTopBefore = GetTop(textBox);

			OccludeBelow(inputPane, WindowHeight * 0.6);
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(textBoxTopBefore, GetTop(textBox), 0.5, "The layout must be left untouched when the app handled the adjustment.");
		}
		finally
		{
			inputPane.Showing -= handler;
			inputPane.Hiding -= handler;
			await ClearOcclusion(inputPane);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Occluded_Field_In_Viewport_Sized_Content_Then_Scrolled_Above_Occlusion()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "bottom", VerticalAlignment = VerticalAlignment.Bottom };
		var scrollViewer = new ScrollViewer
		{
			Content = new Grid { Children = { textBox } },
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(scrollViewer);
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var occludedTop = WindowHeight * 0.6;
			Assert.IsTrue(GetBottom(textBox) > occludedTop, "Test setup: the TextBox must start behind the keyboard.");

			OccludeBelow(inputPane, occludedTop);

			await WaitForAboveOcclusion(textBox, occludedTop);
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	// A flyout shown at a point behind the keyboard is placed above it, like WinUI's final nudge into the available area.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27357")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Mobile)] // Mobile CI: the device's keyboard occlusion can replace the simulated one
	public async Task When_Flyout_Shown_At_Point_Behind_Occlusion_Then_Placed_Above_Occlusion()
	{
		var content = new Border { Width = 200, Height = 80 };
		var flyout = new Flyout
		{
			Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
			Content = content,
		};
		var target = new Border();

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(target);

			var occludedTop = OccludeBelow(inputPane, WindowHeight / 2);
			await WindowHelper.WaitForIdle();

			// The point is made relative to the target, to land at 80% of the window's height, behind the keyboard.
			var targetOrigin = target.TransformToVisual(null).TransformPoint(default);
			flyout.ShowAt(target, new FlyoutShowOptions { Position = new Point(50 - targetOrigin.X, WindowHeight * 0.8 - targetOrigin.Y) });
			var presenter = await WaitForFlyoutPresenter(flyout);
			Assert.IsTrue(presenter.ActualHeight < occludedTop, $"Test setup: the flyout ({presenter.ActualHeight:F1}px) must fit above the keyboard ({occludedTop:F1}).");

			await WaitForFlyoutAboveOcclusion(presenter, occludedTop);
		}
		finally
		{
			await CloseFlyoutAndClearOcclusion(flyout, inputPane);
		}
	}

	// The keyboard came up for a field at the top, then a flyout opens from a button that the keyboard covers.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Mobile)] // Mobile CI: focusing a TextBox brings up the device's keyboard, whose real occlusion replaces the simulated one
	public async Task When_Flyout_Opened_While_Occluded_Then_Placed_Above_Occlusion()
	{
		var page = BuildBottomFlyoutPage(listMaxHeight: WindowHeight * 0.25);

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(page.Root);
			Assert.IsTrue(page.TopField.Focus(FocusState.Programmatic), "Top TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			var occludedTop = OccludeBelow(inputPane, WindowHeight * 0.55);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(GetTop(page.Button) > occludedTop, "Test setup: the button must be behind the keyboard.");

			page.Flyout.ShowAt(page.Button);
			var presenter = await WaitForFlyoutPresenter(page.Flyout);
			Assert.IsTrue(presenter.ActualHeight + 20 < occludedTop, $"Test setup: the flyout ({presenter.ActualHeight:F1}px) must fit above the keyboard ({occludedTop:F1}).");

			await WaitForFlyoutAboveOcclusion(presenter, occludedTop);
		}
		finally
		{
			await CloseFlyoutAndClearOcclusion(page.Flyout, inputPane);
		}
	}

	// The flyout is open next to its button at the bottom, and the keyboard comes up for the field inside it.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Mobile)] // Mobile CI: focusing a TextBox brings up the device's keyboard, whose real occlusion replaces the simulated one
	public async Task When_Flyout_Field_Focused_Then_Flyout_Moved_Above_Occlusion()
	{
		var page = BuildBottomFlyoutPage(listMaxHeight: WindowHeight * 0.25);

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(page.Root);

			page.Flyout.ShowAt(page.Button);
			var presenter = await WaitForFlyoutPresenter(page.Flyout);
			Assert.IsTrue(page.FlyoutField.Focus(FocusState.Programmatic), "Flyout TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();
			var presenterTopBefore = GetTop(presenter);

			var occludedTop = WindowHeight * 0.55;
			Assert.IsTrue(GetBottom(presenter) > occludedTop, $"Test setup: the flyout (bottom {GetBottom(presenter):F1}) must start behind the keyboard ({occludedTop:F1}).");
			Assert.IsTrue(presenter.ActualHeight + 20 < occludedTop, $"Test setup: the flyout ({presenter.ActualHeight:F1}px) must fit above the keyboard ({occludedTop:F1}).");

			OccludeBelow(inputPane, occludedTop);

			await WaitForFlyoutAboveOcclusion(presenter, occludedTop);
			Assert.IsTrue(page.Flyout.IsOpen, "The flyout must stay open while the keyboard shows.");

			await ClearOcclusion(inputPane, clearContent: false);

			await WaitFor(
				() => System.Math.Abs(GetTop(presenter) - presenterTopBefore) < 0.5,
				() => $"The flyout did not return next to its button once the keyboard hid (top {GetTop(presenter):F1}, was {presenterTopBefore:F1}).");
		}
		finally
		{
			await CloseFlyoutAndClearOcclusion(page.Flyout, inputPane);
		}
	}

	// A flyout taller than the area above the keyboard is shrunk next to its button, so its content scrolls, and gets its
	// own size back once the keyboard hides.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[DataRow(true)]
	[DataRow(false)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Mobile)] // Mobile CI: focusing a TextBox brings up the device's keyboard, whose real occlusion replaces the simulated one
	public async Task When_Flyout_Taller_Than_Area_Above_Occlusion_Then_Resized_To_Fit(bool occludeBeforeOpening)
	{
		var page = BuildBottomFlyoutPage(listMaxHeight: WindowHeight * 0.6);

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(page.Root);

			page.Flyout.ShowAt(page.Button);
			var presenter = await WaitForFlyoutPresenter(page.Flyout);
			var naturalHeight = presenter.ActualHeight;
			var naturalTop = GetTop(presenter);

			var occludedTop = GetOccludedTopBelow(naturalHeight);
			AssertTallerThanAreaAboveOcclusion(page, presenter, occludedTop);

			if (occludeBeforeOpening)
			{
				page.Flyout.Hide();
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(page.TopField.Focus(FocusState.Programmatic), "Top TextBox failed to take focus.");
				await WindowHelper.WaitForIdle();

				OccludeBelow(inputPane, occludedTop);
				await WindowHelper.WaitForIdle();

				page.Flyout.ShowAt(page.Button);
				presenter = await WaitForFlyoutPresenter(page.Flyout);
			}
			else
			{
				Assert.IsTrue(page.FlyoutField.Focus(FocusState.Programmatic), "Flyout TextBox failed to take focus.");
				await WindowHelper.WaitForIdle();

				OccludeBelow(inputPane, occludedTop);
			}

			await WaitForShrunkAboveOcclusion(presenter, occludedTop, naturalHeight);

			await ClearOcclusion(inputPane, clearContent: false);

			await WaitFor(
				() => System.Math.Abs(presenter.ActualHeight - naturalHeight) < 0.5 && System.Math.Abs(GetTop(presenter) - naturalTop) < 0.5,
				() => $"The flyout (top {GetTop(presenter):F1}, height {presenter.ActualHeight:F1}) did not get its size back next to its button once the keyboard hid (top {naturalTop:F1}, height {naturalHeight:F1}).");
		}
		finally
		{
			await CloseFlyoutAndClearOcclusion(page.Flyout, inputPane);
		}
	}

	// Like WinUI's ResizeToFit: the button stays above the keyboard, but once the keyboard is up the flyout fits on no side of it,
	// so it is shrunk on the side with more room.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Mobile)] // Mobile CI: focusing a TextBox brings up the device's keyboard, whose real occlusion replaces the simulated one
	public async Task When_Flyout_Fits_No_Side_Of_Visible_Button_Then_Resized_To_Fit()
	{
		var page = BuildBottomFlyoutPage(listMaxHeight: WindowHeight * 0.6, buttonTop: WindowHeight * 0.2);

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(page.Root);

			page.Flyout.ShowAt(page.Button);
			var presenter = await WaitForFlyoutPresenter(page.Flyout);
			var naturalHeight = presenter.ActualHeight;
			var naturalTop = GetTop(presenter);

			var occludedTop = WindowHeight * 0.55;
			var buttonTop = GetTop(page.Button);
			var buttonBottom = GetBottom(page.Button);
			Assert.IsTrue(naturalTop >= buttonBottom - 0.5, "Test setup: the flyout must open below its button while nothing is occluded.");
			Assert.IsTrue(buttonBottom < occludedTop, "Test setup: the button must stay above the keyboard.");
			Assert.IsTrue(naturalHeight > buttonTop && naturalHeight > occludedTop - buttonBottom, $"Test setup: the flyout ({naturalHeight:F1}px) must fit on no side of its button once the keyboard is up.");

			Assert.IsTrue(page.FlyoutField.Focus(FocusState.Programmatic), "Flyout TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();
			OccludeBelow(inputPane, occludedTop);

			await WaitFor(
				() => GetTop(presenter) >= buttonBottom - 0.5 && GetBottom(presenter) <= occludedTop + 0.5 && presenter.ActualHeight < naturalHeight - 1,
				() => $"The flyout (top {GetTop(presenter):F1}, bottom {GetBottom(presenter):F1}) was not shrunk between its button ({buttonBottom:F1}) and the keyboard top ({occludedTop:F1}).");

			var scrollViewer = (ScrollViewer)((Control)presenter).GetTemplateChild("ScrollViewer");
			await WaitFor(
				() => scrollViewer.ExtentHeight > scrollViewer.ViewportHeight + 1,
				() => $"The flyout content must scroll once shrunk (extent {scrollViewer.ExtentHeight:F1}, viewport {scrollViewer.ViewportHeight:F1}).");

			await ClearOcclusion(inputPane, clearContent: false);

			await WaitFor(
				() => System.Math.Abs(presenter.ActualHeight - naturalHeight) < 0.5 && System.Math.Abs(GetTop(presenter) - naturalTop) < 0.5,
				() => $"The flyout (top {GetTop(presenter):F1}, height {presenter.ActualHeight:F1}) did not get its size back below its button once the keyboard hid (top {naturalTop:F1}, height {naturalHeight:F1}).");
		}
		finally
		{
			await CloseFlyoutAndClearOcclusion(page.Flyout, inputPane);
		}
	}

	// The keyboard stays up while a shrunk flyout closes and opens again: it must be shrunk again, not open at its own height.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Mobile)] // Mobile CI: focusing a TextBox brings up the device's keyboard, whose real occlusion replaces the simulated one
	public async Task When_Resized_Flyout_Reopened_While_Occluded_Then_Resized_Again()
	{
		var page = BuildBottomFlyoutPage(listMaxHeight: WindowHeight * 0.6);

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(page.Root);

			page.Flyout.ShowAt(page.Button);
			var presenter = await WaitForFlyoutPresenter(page.Flyout);
			var naturalHeight = presenter.ActualHeight;
			var occludedTop = GetOccludedTopBelow(naturalHeight);
			AssertTallerThanAreaAboveOcclusion(page, presenter, occludedTop);

			Assert.IsTrue(page.FlyoutField.Focus(FocusState.Programmatic), "Flyout TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();
			OccludeBelow(inputPane, occludedTop);
			await WaitForShrunkAboveOcclusion(presenter, occludedTop, naturalHeight);

			page.Flyout.Hide();
			await WindowHelper.WaitFor(() => !page.Flyout.IsOpen, message: "The flyout did not close.");
			Assert.IsTrue(page.TopField.Focus(FocusState.Programmatic), "Top TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			page.Flyout.ShowAt(page.Button);
			presenter = await WaitForFlyoutPresenter(page.Flyout);

			await WaitForShrunkAboveOcclusion(presenter, occludedTop, naturalHeight);
		}
		finally
		{
			await CloseFlyoutAndClearOcclusion(page.Flyout, inputPane);
		}
	}

	// Only the height is forced while the keyboard is up: content that gets wider (e.g. results widening while typing)
	// must widen the presenter rather than be clipped to its former width.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Mobile)] // Mobile CI: focusing a TextBox brings up the device's keyboard, whose real occlusion replaces the simulated one
	public async Task When_Resized_Flyout_Content_Widens_Then_Presenter_Widens()
	{
		var widening = new Border { Width = 160, Height = 20 };
		var page = BuildBottomFlyoutPage(listMaxHeight: WindowHeight * 0.6, contentWidth: null, extraContent: widening);

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(page.Root);

			page.Flyout.ShowAt(page.Button);
			var presenter = await WaitForFlyoutPresenter(page.Flyout);
			var naturalHeight = presenter.ActualHeight;
			var occludedTop = GetOccludedTopBelow(naturalHeight);
			AssertTallerThanAreaAboveOcclusion(page, presenter, occludedTop);

			Assert.IsTrue(page.FlyoutField.Focus(FocusState.Programmatic), "Flyout TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();
			OccludeBelow(inputPane, occludedTop);
			await WaitForShrunkAboveOcclusion(presenter, occludedTop, naturalHeight);
			var widthBefore = presenter.ActualWidth;

			widening.Width = 360;

			await WaitFor(
				() => presenter.ActualWidth > widthBefore + 100 && LayoutInformation.GetLayoutSlot(presenter).Width >= presenter.ActualWidth - 0.5,
				() => $"The flyout (width {presenter.ActualWidth:F1}, was {widthBefore:F1}) was not widened inside its slot (width {LayoutInformation.GetLayoutSlot(presenter).Width:F1}).");
			await WaitForShrunkAboveOcclusion(presenter, occludedTop, naturalHeight);
		}
		finally
		{
			await CloseFlyoutAndClearOcclusion(page.Flyout, inputPane);
		}
	}

	// CalendarDatePicker opts out of the presenter resizing (DisablePresenterResizing), like in WinUI: its presenter is never given a
	// size. Uno measures it with the area above the keyboard instead (FlyoutBasePopupPanel), so it fits there.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_CalendarDatePicker_Flyout_Does_Not_Fit_Then_Measured_With_Area_Not_Resized()
	{
		var picker = new CalendarDatePicker { VerticalAlignment = VerticalAlignment.Bottom };
		var root = new Grid { Padding = new Thickness(16), Children = { picker } };

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(root);

			// The calendar's own height, without a keyboard.
			var naturalHeight = (await OpenCalendar(picker)).ActualHeight;
			picker.IsCalendarOpen = false;
			await WindowHelper.WaitFor(() => FindCalendarPresenter() is null, message: "The calendar flyout did not close.");
			// A flyout reopened while its close is still pending doesn't open (ShowAtCore).
			await Task.Delay(500);
			await WindowHelper.WaitForIdle();

			var occludedTop = OccludeBelow(inputPane, System.Math.Min(WindowHeight * 0.3, 200));
			await WindowHelper.WaitForIdle();

			var presenter = await OpenCalendar(picker);

			// The setup: the calendar is taller than the area above the keyboard, so it must shrink to fit there.
			Assert.IsTrue(occludedTop < naturalHeight, $"Test setup: the area above the keyboard ({occludedTop:F1}) must be shorter than the calendar ({naturalHeight:F1}px).");
			Assert.IsTrue(presenter.ActualHeight <= occludedTop + 1, $"The calendar ({presenter.ActualHeight:F1}px) should fit the area above the keyboard ({occludedTop:F1}).");
			// FlyoutBase::Open sets the presenter's Width and Height to NaN; a resized presenter would have a size instead.
			Assert.IsTrue(double.IsNaN(presenter.Height), $"The calendar flyout presenter must not be given a height ({presenter.Height}).");
			Assert.IsTrue(double.IsNaN(presenter.Width), $"The calendar flyout presenter must not be given a width ({presenter.Width}).");
		}
		finally
		{
			picker.IsCalendarOpen = false;
			VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).ToList().ForEach(p => p.IsOpen = false);
			await ClearOcclusion(inputPane);
		}

		static async Task<FrameworkElement> OpenCalendar(CalendarDatePicker picker)
		{
			picker.IsCalendarOpen = true;
			FrameworkElement presenter = null;
			await WindowHelper.WaitFor(() => (presenter = FindCalendarPresenter()) is { ActualHeight: > 0 }, message: "The calendar flyout did not open.");
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitForIdle();
			return presenter;
		}

		static FrameworkElement FindCalendarPresenter()
			=> VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).Select(p => p.Child).OfType<FlyoutPresenter>().FirstOrDefault();
	}

	// Unlike the tests above, this one raises the real soft keyboard. The occluded area runs to the window's bottom:
	// edge-to-edge puts the navigation bar, under the keyboard, inside the window on every API level.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Android)]
	public async Task When_Soft_Keyboard_Shown_Then_OccludedRect_Ends_At_Window_Bottom()
	{
		var textBox = new TextBox { PlaceholderText = "soft keyboard" };

		// Taken from Showing: the keyboard of an emulator can hide again on its own right after it showed.
		Rect? shownRect = null;
		void OnShowing(InputPane sender, InputPaneVisibilityEventArgs args) => shownRect ??= args.OccludedRect;

		var inputPane = InputPane.GetForCurrentView();
		inputPane.Showing += OnShowing;
		try
		{
			await UITestHelper.Load(textBox);
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");

			var stopwatch = System.Diagnostics.Stopwatch.StartNew();
			while (shownRect is null && stopwatch.ElapsedMilliseconds < 5000)
			{
				await Task.Delay(100);
			}

			if (shownRect is not { } rect)
			{
				Assert.Inconclusive("No soft keyboard showed, as with a hardware keyboard attached.");
				return;
			}

			Assert.AreEqual(WindowHeight, rect.Bottom, 1, $"The keyboard rect ({rect}) does not end at the window's bottom.");
		}
		finally
		{
			inputPane.Showing -= OnShowing;
			inputPane.TryHide();

			// Doesn't throw, so a keyboard slow to hide can't replace the test's own outcome.
			var hideStopwatch = System.Diagnostics.Stopwatch.StartNew();
			while (inputPane.Visible && hideStopwatch.ElapsedMilliseconds < 5000)
			{
				await Task.Delay(100);
			}

			WindowHelper.WindowContent = null;
		}
	}

	private static (Grid Root, TextBox TopField, Button Button, Flyout Flyout, TextBox FlyoutField) BuildBottomFlyoutPage(
		double listMaxHeight,
		double? contentWidth = 320,
		UIElement extraContent = null,
		double? buttonTop = null)
	{
		var flyoutField = new TextBox { PlaceholderText = "Search..." };
		var content = new StackPanel
		{
			Spacing = 8,
			Children =
			{
				flyoutField,
				new ListView
				{
					MaxHeight = listMaxHeight,
					ItemsSource = Enumerable.Range(0, 30).Select(i => $"Item {i}").ToList(),
				},
			},
		};
		if (contentWidth is { } width)
		{
			content.Width = width;
		}
		if (extraContent is not null)
		{
			content.Children.Insert(1, extraContent);
		}

		var flyout = new Flyout
		{
			Placement = FlyoutPlacementMode.Top,
			Content = content,
		};
		var button = new Button
		{
			HorizontalAlignment = HorizontalAlignment.Stretch,
			Content = "Open flyout (anchored near the bottom)",
			Flyout = flyout,
		};
		var topField = new TextBox { Height = 40, PlaceholderText = "top", VerticalAlignment = VerticalAlignment.Top };
		var root = new Grid
		{
			Padding = new Thickness(16),
			RowDefinitions =
			{
				new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
				new RowDefinition { Height = GridLength.Auto },
			},
			Children = { topField, button },
		};
		if (buttonTop is { } top)
		{
			button.VerticalAlignment = VerticalAlignment.Top;
			button.Margin = new Thickness(0, top, 0, 0);
		}
		else
		{
			Grid.SetRow(button, 1);
		}

		return (root, topField, button, flyout, flyoutField);
	}

	private static async Task<FrameworkElement> WaitForFlyoutPresenter(Flyout flyout)
	{
		await WindowHelper.WaitFor(() => flyout.IsOpen && flyout.GetPresenter() is { IsLoaded: true, ActualHeight: > 0 }, message: "The flyout did not open.");
		await WindowHelper.WaitForIdle();

		return flyout.GetPresenter();
	}

	// The flyout must sit right above the keyboard rather than move to the top of the window.
	private static async Task WaitForFlyoutAboveOcclusion(FrameworkElement presenter, double occludedTop)
	{
		await WaitFor(
			() => GetBottom(presenter) <= occludedTop + 0.5 && GetTop(presenter) >= -0.5,
			() => $"The flyout (top {GetTop(presenter):F1}, bottom {GetBottom(presenter):F1}) was not placed above the keyboard top ({occludedTop:F1}).");

		Assert.IsTrue(
			GetBottom(presenter) >= occludedTop - BringIntoViewPadding,
			$"The flyout (bottom {GetBottom(presenter):F1}) was moved way above the keyboard top ({occludedTop:F1}).");
	}

	// A flyout that fits nowhere above the keyboard is shrunk there and its content scrolls. With its button behind the
	// keyboard, this is Uno's behaviour: WinUI leaves that flyout unresized (see the TODO in PopupPanel.Placement.cs).
	private static async Task WaitForShrunkAboveOcclusion(FrameworkElement presenter, double occludedTop, double naturalHeight)
	{
		await WaitForFlyoutAboveOcclusion(presenter, occludedTop);

		Assert.IsTrue(presenter.ActualHeight < naturalHeight - 1, $"The flyout (height {presenter.ActualHeight:F1}) was not shrunk from its own height ({naturalHeight:F1}).");

		var scrollViewer = (ScrollViewer)((Control)presenter).GetTemplateChild("ScrollViewer");
		await WaitFor(
			() => scrollViewer.ExtentHeight > scrollViewer.ViewportHeight + 1,
			() => $"The flyout content must scroll once shrunk (extent {scrollViewer.ExtentHeight:F1}, viewport {scrollViewer.ViewportHeight:F1}).");
	}

	private static void AssertTallerThanAreaAboveOcclusion((Grid Root, TextBox TopField, Button Button, Flyout Flyout, TextBox FlyoutField) page, FrameworkElement presenter, double occludedTop)
	{
		Assert.IsTrue(GetBottom(presenter) <= GetTop(page.Button), "Test setup: the flyout must open above its button while nothing is occluded.");
		Assert.IsTrue(presenter.ActualHeight > occludedTop + 20, $"Test setup: the flyout ({presenter.ActualHeight:F1}px) must be taller than the area above the keyboard ({occludedTop:F1}).");
	}

	// Builds the failure message once the wait timed out, so it shows where the flyout ended up rather than where it started.
	private static async Task WaitFor(System.Func<bool> condition, System.Func<string> message)
	{
		try
		{
			await WindowHelper.WaitFor(condition);
		}
		catch (AssertFailedException)
		{
			Assert.Fail(message());
		}
	}

	private static async Task CloseFlyoutAndClearOcclusion(Flyout flyout, InputPane inputPane)
	{
		flyout.Hide();
		VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).ToList().ForEach(p => p.IsOpen = false);
		await ClearOcclusion(inputPane);
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Mobile)] // Mobile CI: focusing a TextBox brings up the device's keyboard, whose real occlusion replaces the simulated one
	[DataRow(VerticalAlignment.Top)]
	[DataRow(VerticalAlignment.Bottom)]
	public async Task When_OccludedRect_Cleared_Then_Overlay_SplitView_Pane_Stays_Open(VerticalAlignment textBoxAlignment)
	{
		var textBox = new TextBox { Height = 40, PlaceholderText = "pane field", VerticalAlignment = textBoxAlignment };
		var splitView = new SplitView
		{
			DisplayMode = SplitViewDisplayMode.Overlay,
			Pane = new Grid { Children = { textBox } },
			Content = new Border(),
		};

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(splitView);
			splitView.IsPaneOpen = true;
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			OccludeBelow(inputPane, WindowHeight / 2);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(splitView.IsPaneOpen, "The pane closed when the keyboard was shown.");

			await ClearOcclusion(inputPane, clearContent: false);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(splitView.IsPaneOpen, "The pane closed when the keyboard was hidden.");
		}
		finally
		{
			await ClearOcclusion(inputPane);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Mobile)] // Mobile CI: focusing a TextBox brings up the device's keyboard, whose real occlusion replaces the simulated one
	[DataRow(VerticalAlignment.Top)]
	[DataRow(VerticalAlignment.Bottom)]
	public async Task When_OccludedRect_Cleared_Then_Flyout_Stays_Open(VerticalAlignment targetAlignment)
	{
		var textBox = new TextBox { Width = 200, Height = 40, PlaceholderText = "flyout field" };
		var flyout = new Flyout { Content = textBox };
		var target = new Button { Content = "target", VerticalAlignment = targetAlignment };
		var root = new Grid { Children = { target } };

		var inputPane = InputPane.GetForCurrentView();
		try
		{
			await UITestHelper.Load(root);
			flyout.ShowAt(target);
			await WindowHelper.WaitFor(() => flyout.IsOpen && textBox.IsLoaded, message: "The flyout did not open.");
			Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
			await WindowHelper.WaitForIdle();

			OccludeBelow(inputPane, WindowHeight / 2);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(flyout.IsOpen, "The flyout closed when the keyboard was shown.");

			await ClearOcclusion(inputPane, clearContent: false);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(flyout.IsOpen, "The flyout closed when the keyboard was hidden.");
		}
		finally
		{
			flyout.Hide();
			await ClearOcclusion(inputPane);
		}
	}

	// Hiding the soft keyboard, Edge on Android grows the layout viewport by its toolbar height for a moment.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25380")]
	public async Task When_Viewport_Blips_As_Soft_Keyboard_Hides_Then_Overlay_SplitView_Pane_Stays_Open()
	{
		var textBox = new TextBox { Height = 40, PlaceholderText = "pane field", VerticalAlignment = VerticalAlignment.Top };
		var splitView = new SplitView
		{
			DisplayMode = SplitViewDisplayMode.Overlay,
			Pane = new Grid { Children = { textBox } },
			Content = new Border(),
		};

		try
		{
			await UITestHelper.Load(splitView);
			splitView.IsPaneOpen = true;
			await WindowHelper.WaitForIdle();
			await FocusNativeTextInput(textBox);
			await ShowSoftKeyboard();

			await HideSoftKeyboardWithViewportBlip();

			Assert.IsTrue(splitView.IsPaneOpen, "The pane closed on the transient viewport resize.");
		}
		finally
		{
			await RestoreViewport();
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25380")]
	public async Task When_Viewport_Blips_As_Soft_Keyboard_Hides_Then_Flyout_Stays_Open()
	{
		var textBox = new TextBox { Width = 200, Height = 40, PlaceholderText = "flyout field" };
		var flyout = new Flyout { Content = textBox };
		var target = new Button { Content = "target", VerticalAlignment = VerticalAlignment.Top };

		try
		{
			await UITestHelper.Load(new Grid { Children = { target } });
			flyout.ShowAt(target);
			await WindowHelper.WaitFor(() => flyout.IsOpen && textBox.IsLoaded, message: "The flyout did not open.");
			await FocusNativeTextInput(textBox);
			await ShowSoftKeyboard();

			await HideSoftKeyboardWithViewportBlip();

			Assert.IsTrue(flyout.IsOpen, "The flyout closed on the transient viewport resize.");
		}
		finally
		{
			flyout.Hide();
			await RestoreViewport();
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25380")]
	public async Task When_Viewport_Height_Changes_With_Soft_Keyboard_Then_Window_Resized_Once_Settled()
	{
		var textBox = new TextBox { Height = 40, PlaceholderText = "field", VerticalAlignment = VerticalAlignment.Top };
		var initialHeight = WindowHeight;

		try
		{
			await UITestHelper.Load(new Grid { Children = { textBox } });
			await FocusNativeTextInput(textBox);
			await ShowSoftKeyboard();

			InvokeBrowserJs($"document.documentElement.style.height = '{initialHeight + 52}px'; window.dispatchEvent(new Event('resize')); ''");

			await WindowHelper.WaitFor(() => WindowHeight > initialHeight + 50, message: "The settled viewport height was not reported.");
		}
		finally
		{
			await RestoreViewport();
			await WindowHelper.WaitFor(() => Math.Abs(WindowHeight - initialHeight) < 1, message: "The window height was not restored.");
			WindowHelper.WindowContent = null;
		}
	}

	// Dragging the bottom edge of a desktop browser window while a TextBox is focused must keep the layout in sync.
	[TestMethod]
	[RunsOnUIThread]
	[RequiresFullWindow]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Viewport_Height_Changes_During_Text_Entry_Without_Soft_Keyboard_Then_Window_Resized_Immediately()
	{
		var textBox = new TextBox { Height = 40, PlaceholderText = "field", VerticalAlignment = VerticalAlignment.Top };
		var initialHeight = WindowHeight;

		try
		{
			await UITestHelper.Load(new Grid { Children = { textBox } });
			await FocusNativeTextInput(textBox);

			InvokeBrowserJs($"document.documentElement.style.height = '{initialHeight + 52}px'; window.dispatchEvent(new Event('resize')); ''");

			// Under threading the size arrives asynchronously, but still well before the settle delay.
			await WindowHelper.WaitFor(
				() => WindowHeight > initialHeight + 50,
				timeoutMS: SoftKeyboardResizeSettleDelay - 50,
				message: "The window height did not follow the viewport at once.");
		}
		finally
		{
			await RestoreViewport();
			await WindowHelper.WaitFor(() => Math.Abs(WindowHeight - initialHeight) < 1, message: "The window height was not restored.");
			WindowHelper.WindowContent = null;
		}
	}

	// Same values as in WebAssemblyWindowWrapper.ts.
	private const int SoftKeyboardResizeSettleDelay = 300;
	private const int SoftKeyboardTransitionWindow = 1000;

	private static async Task FocusNativeTextInput(TextBox textBox)
	{
		Assert.IsTrue(textBox.Focus(FocusState.Programmatic), "TextBox failed to take focus.");
		await WindowHelper.WaitFor(
			() => InvokeBrowserJs("document.activeElement?.id ?? ''") == "uno-input",
			message: "The native text input did not take focus.");
	}

	// Headless browsers have no soft keyboard: stand in a visual viewport that it shrinks, and raise its resize.
	private static async Task ShowSoftKeyboard()
	{
		InvokeBrowserJs("""
			(() => {
				const real = window.__unoTestRealViewport ??= window.visualViewport;
				const height = document.documentElement.getBoundingClientRect().height;
				window.__unoTestViewport = { width: innerWidth, height: height / 2, offsetTop: 0 };
				Object.defineProperty(window, 'visualViewport', { configurable: true, get: () => window.__unoTestViewport });
				real.dispatchEvent(new Event('resize'));
				return '';
			})()
			""");

		await WindowHelper.WaitFor(() => InputPane.GetForCurrentView().Visible, message: "The simulated soft keyboard was not reported.");
		await WindowHelper.WaitForIdle();
	}

	// Edge's sequence: the keyboard leaves the visual viewport, then the layout viewport grows by the toolbar
	// height and shrinks back once the toolbar is re-attached.
	private static async Task HideSoftKeyboardWithViewportBlip()
	{
		InvokeBrowserJs("""
			(() => {
				const root = document.documentElement;
				const height = root.getBoundingClientRect().height;
				root.style.height = (height + 52) + 'px';
				window.__unoTestBlipEnded = false;
				window.__unoTestViewport = { width: innerWidth, height: height + 52, offsetTop: 0 };
				window.__unoTestRealViewport.dispatchEvent(new Event('resize'));
				window.dispatchEvent(new Event('resize'));
				setTimeout(() => {
					root.style.height = '';
					window.__unoTestViewport = { width: innerWidth, height: height, offsetTop: 0 };
					window.__unoTestRealViewport.dispatchEvent(new Event('resize'));
					window.dispatchEvent(new Event('resize'));
					window.__unoTestBlipEnded = true;
				}, 150);
				return '';
			})()
			""");

		await WindowHelper.WaitFor(
			() => InvokeBrowserJs("String(window.__unoTestBlipEnded)") == "true",
			timeoutMS: 5000,
			message: "The viewport blip did not end.");

		// A resize still held back at this point would be reported within the settle delay.
		await Task.Delay(SoftKeyboardResizeSettleDelay + 100);
		await WindowHelper.WaitForIdle();
	}

	private static async Task RestoreViewport()
	{
		InvokeBrowserJs("""
			(() => {
				document.documentElement.style.height = '';
				delete window.visualViewport;
				window.__unoTestRealViewport?.dispatchEvent(new Event('resize'));
				window.dispatchEvent(new Event('resize'));
				return '';
			})()
			""");

		InputPane.GetForCurrentView().OccludedRect = new Rect(0, 0, 0, 0);

		// Height-only resizes are held back for a moment after the soft keyboard hides.
		await Task.Delay(SoftKeyboardTransitionWindow + 100);
		InvokeBrowserJs("window.dispatchEvent(new Event('resize')); ''");
		await WindowHelper.WaitForIdle();
	}

	private static string InvokeBrowserJs(string javascript)
		=> Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper.InvokeBrowserJs(javascript);

	private static (ScrollViewer ScrollViewer, Border Card, TextBox TextBox) BuildCenteredCardPage()
	{
		var textBox = new TextBox { Height = 40, PreventKeyboardDisplayOnProgrammaticFocus = true, PlaceholderText = "user" };
		var card = new Border
		{
			Width = 300,
			Height = 200,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			Child = textBox,
		};
		var scrollViewer = new ScrollViewer
		{
			Content = new Grid { Children = { card } },
		};

		return (scrollViewer, card, textBox);
	}

	private static double WindowHeight => WindowHelper.XamlRoot.Size.Height;

	// FlyoutPresenter's default MaxHeight caps the flyout on a tall window, so the keyboard top must stay below the flyout's height.
	private static double GetOccludedTopBelow(double flyoutHeight) => System.Math.Min(WindowHeight * 0.55, flyoutHeight - 60);

	private static double OccludeBelow(InputPane inputPane, double occludedTop)
	{
		var size = WindowHelper.XamlRoot.Size;
		inputPane.OccludedRect = new Rect(0, occludedTop, size.Width, size.Height - occludedTop);
		return occludedTop;
	}

	private static async Task ClearOcclusion(InputPane inputPane, bool clearContent = true)
	{
		inputPane.OccludedRect = new Rect(0, 0, 0, 0);
		await WindowHelper.WaitForIdle();

		if (clearContent)
		{
			WindowHelper.WindowContent = null;
		}
	}

	// On a device, the keyboard reports its own occlusion whenever a field takes focus (on iOS the input assistant bar
	// alone is enough), and that report can land after the simulated one was set. Put the simulated rect back each time.
	private static IDisposable KeepOcclusion(InputPane inputPane, double occludedTop)
	{
		var size = WindowHelper.XamlRoot.Size;
		var simulated = new Rect(0, occludedTop, size.Width, size.Height - occludedTop);

		void Restore(InputPane sender, InputPaneVisibilityEventArgs args)
		{
			if (sender.OccludedRect != simulated)
			{
				sender.OccludedRect = simulated;
			}
		}

		inputPane.Showing += Restore;
		inputPane.Hiding += Restore;

		return Disposable.Create(() =>
		{
			inputPane.Showing -= Restore;
			inputPane.Hiding -= Restore;
		});
	}

	// On iOS, moving the first responder swaps the suppressed field's empty input view, and UIKit reports that
	// over the simulated occlusion. Setting the same rect again does nothing where the occlusion survived.
	private static async Task MoveFocusKeepingOcclusion(Control field, InputPane inputPane, double occludedTop)
	{
		Assert.IsTrue(field.Focus(FocusState.Programmatic), $"{field} failed to take focus.");
		await WindowHelper.WaitForIdle();

		OccludeBelow(inputPane, occludedTop);
		await WindowHelper.WaitForIdle();
	}

	// The element must end fully visible above the keyboard, without being moved further than the
	// bring-into-view padding requires.
	private static async Task WaitForAboveOcclusion(FrameworkElement element, double occludedTop)
	{
		await WindowHelper.WaitFor(
			() => GetBottom(element) <= occludedTop + 0.5 && GetTop(element) >= -0.5,
			message: $"{element} (top {GetTop(element)}, bottom {GetBottom(element)}) was not brought above the keyboard top ({occludedTop}).");

		Assert.IsTrue(
			GetBottom(element) >= occludedTop - element.ActualHeight - BringIntoViewPadding - 1,
			$"{element} (bottom {GetBottom(element)}) was moved way above the keyboard top ({occludedTop}).");
	}

	private static double GetTop(FrameworkElement element)
		=> element.TransformToVisual(null).TransformPoint(default).Y;

	private static double GetBottom(FrameworkElement element)
		=> GetTop(element) + element.ActualHeight;
}
#endif
