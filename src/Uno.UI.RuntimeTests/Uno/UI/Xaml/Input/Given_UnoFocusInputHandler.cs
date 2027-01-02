#if HAS_UNO // Testing internal UnoFocusInputHandler, not available on Windows
using System.Threading.Tasks;
using Uno.UI.Xaml.Core;
using Uno.UI.Xaml.Input;
using Windows.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;
using Private.Infrastructure;
#if HAS_INPUT_INJECTOR
using Windows.UI.Input.Preview.Injection;
#endif

namespace Uno.UI.RuntimeTests.Tests.Uno_UI_Xaml_Input;

[TestClass]
[RunsOnUIThread]
public class Given_UnoFocusInputHandler
{
	private const int CenterButtonIndex = 4;
	private const int LeftButtonIndex = 3;
	private const int RightButtonIndex = 5;
	private const int TopButtonIndex = 1;
	private const int BottomButtonIndex = 7;

	[DataRow(XYFocusKeyboardNavigationMode.Enabled, VirtualKey.Left, true, LeftButtonIndex)]
	[DataRow(XYFocusKeyboardNavigationMode.Enabled, VirtualKey.Right, true, RightButtonIndex)]
	[DataRow(XYFocusKeyboardNavigationMode.Enabled, VirtualKey.Up, true, TopButtonIndex)]
	[DataRow(XYFocusKeyboardNavigationMode.Enabled, VirtualKey.Down, true, BottomButtonIndex)]
	[DataRow(XYFocusKeyboardNavigationMode.Disabled, VirtualKey.Down, false, -1)]
	[RequiresFullWindow]
	[TestMethod]
	public async Task When_VerifyEnabledXYKeyboardNavigation(XYFocusKeyboardNavigationMode mode, VirtualKey key, bool shouldSucceed, int targetIndex)
	{
		await VerifyXYNavigationAsync(
			mode,
			key,
			shouldSucceed,
			targetIndex);
	}

	[TestMethod]
	public async Task When_Tab_BringIntoView()
	{
		var ts1 = new ToggleSwitch();
		var ts2 = new ToggleSwitch();
		var SUT = new ScrollViewer
		{
			Content = new StackPanel
			{
				Spacing = 1200,
				Children =
				{
					ts1,
					ts2
				}
			}
		};

		await UITestHelper.Load(SUT);

		Assert.AreEqual(0, SUT.VerticalOffset);

		ts1.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(0, SUT.VerticalOffset);

		await KeyboardHelper.Tab();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(SUT.ScrollableHeight, SUT.VerticalOffset);
	}

#if HAS_UNO
	[TestMethod]
	[RequiresFullWindow]
	public async Task Validate_DepartFocusWhenCanTabOut()
	{
		var button = new Button() { Content = "Test" };
		await UITestHelper.Load(button);

		button.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot), button);

		var focusManager = VisualTree.GetFocusManagerForElement(button);
		if (!focusManager.CanTabOutOfPlugin)
		{
			Assert.Inconclusive("This target does not support tab out of plugin");
		}

		var inputHandler = GetInputHandler(button);
		var handled = inputHandler.TryHandleTabFocus(false);
		Assert.IsFalse(handled);

		button.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot), button);

		handled = inputHandler.TryHandleTabFocus(true);
		Assert.IsFalse(handled);
	}
#endif

	[TestMethod]
	[RequiresFullWindow]
	public async Task When_GamepadDPad_FocusMove_InputDeviceIsGameController()
	{
		var device = await GetFocusMoveInputDeviceAsync(() => KeyboardHelper.GamepadDpadRight());
		Assert.AreEqual(FocusInputDeviceKind.GameController, device);
	}

	[TestMethod]
	[RequiresFullWindow]
	public async Task When_ArrowKey_FocusMove_InputDeviceIsKeyboard()
	{
		var device = await GetFocusMoveInputDeviceAsync(() => KeyboardHelper.Right());
		Assert.AreEqual(FocusInputDeviceKind.Keyboard, device);
	}

#if HAS_INPUT_INJECTOR
	[TestMethod]
	[RequiresFullWindow]
	public async Task When_Ctrl_Tab_Then_Focus_Stays_And_Accelerator_Runs()
	{
		Button first = new() { Content = "first" };
		Button second = new() { Content = "second" };
		var runs = 0;
		KeyboardAccelerator accelerator = new() { Key = VirtualKey.Tab, Modifiers = VirtualKeyModifiers.Control };
		accelerator.Invoked += (_, e) => { e.Handled = true; runs++; };
		second.KeyboardAccelerators.Add(accelerator);
		await UITestHelper.Load(new StackPanel { Children = { first, second } });
		first.Focus(FocusState.Keyboard);
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate();
		Assert.IsNotNull(injector);
		injector.InjectKeyboardInput(new InjectedInputKeyboardInfo[]
		{
			new() { VirtualKey = (ushort)VirtualKey.Control },
			new() { VirtualKey = (ushort)VirtualKey.Tab },
			new() { VirtualKey = (ushort)VirtualKey.Tab, KeyOptions = InjectedInputKeyOptions.KeyUp },
			new() { VirtualKey = (ushort)VirtualKey.Control, KeyOptions = InjectedInputKeyOptions.KeyUp },
		});
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(first, FocusManager.GetFocusedElement(first.XamlRoot));
		Assert.AreEqual(1, runs);
	}
#endif

	private async Task<FocusInputDeviceKind?> GetFocusMoveInputDeviceAsync(System.Func<Task> pressRight)
	{
		var grid = CreateButtonGrid(XYFocusKeyboardNavigationMode.Enabled);
		WindowHelper.WindowContent = grid;
		await WindowHelper.WaitForIdle();

		var center = (Button)grid.Children[CenterButtonIndex];
		var right = (Button)grid.Children[RightButtonIndex];
		center.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		FocusInputDeviceKind? device = null;
		right.GettingFocus += (_, e) => device = e.InputDevice;

		await pressRight();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(right, FocusManager.GetFocusedElement(grid.XamlRoot));
		return device;
	}

	private async Task VerifyXYNavigationAsync(XYFocusKeyboardNavigationMode mode, VirtualKey key, bool shouldSucceed, int targetIndex)
	{
		var grid = CreateButtonGrid(mode);

		WindowHelper.WindowContent = grid;
		await WindowHelper.WaitForIdle();

		var centerButton = (Button)grid.Children[CenterButtonIndex];

		centerButton.Focus(FocusState.Programmatic);

		var inputHandler = GetInputHandler(centerButton);
		var result = inputHandler.TryHandleDirectionalFocus(key);

		Assert.AreEqual(shouldSucceed, result);
		if (shouldSucceed)
		{
			var button = grid.Children[targetIndex];
			Assert.AreEqual(button, FocusManager.GetFocusedElement(grid.XamlRoot));
		}
	}

	// Not a new handler: it would listen to the root's keys for the rest of the run.
	private static UnoFocusInputHandler GetInputHandler(UIElement element) => VisualTree.GetForElement(element).UnoFocusInputHandler;

	private Grid CreateButtonGrid(XYFocusKeyboardNavigationMode navigationMode)
	{
		var grid = new Grid() { XYFocusKeyboardNavigation = navigationMode };
		for (int i = 0; i < 3; i++)
		{
			grid.RowDefinitions.Add(new RowDefinition() { Height = new GridLength(64) });
			grid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(64) });
		}

		for (int y = 0; y < 3; y++)
		{
			for (int x = 0; x < 3; x++)
			{
				var button = new Button()
				{
					Content = grid.Children.Count.ToString(),
					XYFocusKeyboardNavigation = navigationMode,
				};

				grid.Children.Add(button);

				Grid.SetColumn(button, x);
				Grid.SetRow(button, y);
			}
		}

		return grid;
	}
}
#endif
