#if HAS_UNO_WINUI || WINDOWS
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Private.Infrastructure;
using Uno.UI.Extensions;
using Windows.UI;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Windowing;

[TestClass]
[RunsOnUIThread]
public class Given_AppWindowTitleBar
{
	// MacOSNonClientPointerAction
	private const int Client = 0;
	private const int Drag = 1;

	// MacOSWindowWrapper.GetCaptionButtonsState bits
	private const int CloseShown = 1 << 0;
	private const int CloseEnabled = 1 << 1;
	private const int MinimizeShown = 1 << 2;
	private const int MinimizeEnabled = 1 << 3;
	private const int ZoomShown = 1 << 4;
	private const int ZoomEnabled = 1 << 5;
	private const int AllShown = CloseShown | MinimizeShown | ZoomShown;

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Extended_On_MacOS_Traffic_Lights_Reserve_LeftInset()
	{
		var window = new Window { Content = new Grid() };
		var titleBar = window.AppWindow.TitleBar;
		try
		{
			await ActivateAsync(window);
			titleBar.LeftInset.Should().Be(0, "the traffic lights are outside the content until it extends into the title bar");

			window.ExtendsContentIntoTitleBar = true;
			await TestServices.WindowHelper.WaitFor(() => titleBar.LeftInset > 0);

			titleBar.RightInset.Should().Be(0);
			// Physical pixels, like WinUI: the three traffic lights plus their margins, never the whole bar.
			var scale = window.Content.XamlRoot!.RasterizationScale;
			(titleBar.LeftInset / scale).Should().BeInRange(40, 120);

			window.ExtendsContentIntoTitleBar = false;
			await TestServices.WindowHelper.WaitFor(() => titleBar.LeftInset == 0);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Extended_On_MacOS_Collapsed_Height_Hides_Traffic_Lights()
	{
		var window = new Window { Content = new Grid() };
		var titleBar = window.AppWindow.TitleBar;
		try
		{
			window.ExtendsContentIntoTitleBar = true;
			await ActivateAsync(window);
			await TestServices.WindowHelper.WaitFor(() => titleBar.LeftInset > 0);

			titleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
			await TestServices.WindowHelper.WaitFor(() => titleBar.LeftInset == 0);

			titleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
			await TestServices.WindowHelper.WaitFor(() => titleBar.LeftInset > 0);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Extended_Without_SetTitleBar_On_MacOS_Title_Bar_Strip_Drags()
	{
		var window = new Window { Content = new Grid() };
		var titleBar = window.AppWindow.TitleBar;
		try
		{
			window.ExtendsContentIntoTitleBar = true;
			titleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
			await ActivateAsync(window);

			// WinUI keeps a default drag region the height of the title bar when SetTitleBar is not called.
			await TestServices.WindowHelper.WaitFor(() => HitTestNonClient(window, 200, 24) == Drag);
			HitTestNonClient(window, 200, 60).Should().Be(Client);

			window.ExtendsContentIntoTitleBar = false;
			await TestServices.WindowHelper.WaitFor(() => HitTestNonClient(window, 200, 24) == Client);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27504")]
	public async Task When_Extended_On_MacOS_Resize_Border_Wins_Over_Caption()
	{
		var window = new Window { Content = new Grid() };
		var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
		try
		{
			await ActivateAsync(window);
			var height = window.Content.XamlRoot!.Size.Height;
			window.ExtendsContentIntoTitleBar = true;
			// The presses are placed from the content size, so wait for the content to grow under the title bar.
			await TestServices.WindowHelper.WaitFor(() => window.Content.XamlRoot.Size.Height > height);

			// AppKit's resize border along the top: the rounded corners and the edge, all in the default caption strip.
			var width = window.Content.XamlRoot.Size.Width;
			(double X, double Y)[] border = [(4, 4), (width / 2, 1), (width - 4, 4)];
			await TestServices.WindowHelper.WaitFor(() => border.All(p => HitTestNonClient(window, p.X, p.Y) == Drag));

			var size = window.AppWindow.Size;
			foreach (var (x, y) in border)
			{
				// A double-click on a caption runs the title bar action (zoom by default), one on the border doesn't.
				SendLeftMouseDown(window, x, y, clickCount: 2);
				await TestServices.WindowHelper.WaitForIdle();

				window.AppWindow.Size.Should().Be(size, $"({x}, {y}) is on the resize border");
				presenter.State.Should().Be(OverlappedPresenterState.Restored);
			}
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Extended_On_MacOS_No_Xaml_Caption_Buttons()
	{
		var window = new Window { Content = new Grid() };
		try
		{
			window.ExtendsContentIntoTitleBar = true;
			await ActivateAsync(window);
			await TestServices.WindowHelper.WaitFor(() => window.AppWindow.TitleBar.LeftInset > 0);

			// The native traffic lights are kept, so WindowChrome must not register its own Win32-style buttons.
			var source = InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);
			source.GetRegionRects(NonClientRegionKind.Close).Should().BeEmpty();
			source.GetRegionRects(NonClientRegionKind.Minimize).Should().BeEmpty();
			source.GetRegionRects(NonClientRegionKind.Maximize).Should().BeEmpty();
			AppWindowTitleBar.IsCustomizationSupported().Should().BeTrue();

#if HAS_UNO
			// WindowChrome's shared template still holds the Win32-style buttons, but they stay collapsed.
			DependencyObject element = window.Content;
			while (element is not null and not Uno.UI.Xaml.Controls.WindowChrome)
			{
				element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element);
			}

			element.Should().NotBeNull();
			((Uno.UI.Xaml.Controls.WindowChrome)element).CaptionVisibility.Should().Be(Visibility.Collapsed);
#endif
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Presenter_Caption_Options_Change_On_MacOS_Native_Buttons_Are_Disabled()
	{
		var window = new Window { Content = new Grid() };
		var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
		try
		{
			await ActivateAsync(window);
			GetCaptionButtonsState(window).Should().Be(AllShown | CloseEnabled | MinimizeEnabled | ZoomEnabled);

			// macOS convention: unavailable caption buttons are greyed out, not hidden.
			presenter.IsMinimizable = false;
			await TestServices.WindowHelper.WaitFor(() => GetCaptionButtonsState(window) == (AllShown | CloseEnabled | ZoomEnabled));

			presenter.IsMaximizable = false;
			await TestServices.WindowHelper.WaitFor(() => GetCaptionButtonsState(window) == (AllShown | CloseEnabled));

			presenter.IsMinimizable = true;
			presenter.IsMaximizable = true;
			await TestServices.WindowHelper.WaitFor(() => GetCaptionButtonsState(window) == (AllShown | CloseEnabled | MinimizeEnabled | ZoomEnabled));

			presenter.IsResizable = false;
			await TestServices.WindowHelper.WaitFor(() => GetCaptionButtonsState(window) == (AllShown | CloseEnabled | MinimizeEnabled));

			presenter.IsResizable = true;
			await TestServices.WindowHelper.WaitFor(() => GetCaptionButtonsState(window) == (AllShown | CloseEnabled | MinimizeEnabled | ZoomEnabled));
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_TitleBar_Hidden_On_MacOS_Traffic_Lights_Are_Hidden_And_Custom_Caption_Drags()
	{
		var content = new Grid();
		var window = new Window { Content = content };
		var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
		var titleBar = window.AppWindow.TitleBar;
		try
		{
			window.ExtendsContentIntoTitleBar = true;
			await ActivateAsync(window);
			await TestServices.WindowHelper.WaitFor(() => titleBar.LeftInset > 0);

			presenter.SetBorderAndTitleBar(true, false);
			await TestServices.WindowHelper.WaitFor(() => titleBar.LeftInset == 0 && (GetCaptionButtonsState(window) & AllShown) == 0);

			// The app draws its own title bar: its Caption region drags the native window.
			var scale = content.XamlRoot!.RasterizationScale;
			var source = InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);
			source.SetRegionRects(NonClientRegionKind.Caption, [new((int)(100 * scale), 0, (int)(200 * scale), (int)(40 * scale))]);
			HitTestNonClient(window, 150, 20).Should().Be(Drag);
			HitTestNonClient(window, 50, 20).Should().Be(Client);

			presenter.SetBorderAndTitleBar(true, true);
			await TestServices.WindowHelper.WaitFor(() => titleBar.LeftInset > 0 && (GetCaptionButtonsState(window) & AllShown) == AllShown);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_TitleBar_Hidden_On_MacOS_Content_Extends_Under_It()
	{
		var content = new Grid();
		var window = new Window { Content = content };
		var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
		try
		{
			await ActivateAsync(window);
			await TestServices.WindowHelper.WaitFor(() => content.ActualHeight > 0);
			var heightWithTitleBar = content.ActualHeight;

			presenter.SetBorderAndTitleBar(true, false);
			await TestServices.WindowHelper.WaitFor(() => content.ActualHeight > heightWithTitleBar);

			presenter.SetBorderAndTitleBar(true, true);
			await TestServices.WindowHelper.WaitFor(() => content.ActualHeight == heightWithTitleBar);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_TitleBar_Hidden_On_MacOS_Presenter_Commands_Work()
	{
		// What custom XAML caption buttons call once the native traffic lights are hidden.
		var window = new Window { Content = new Grid() };
		var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
		try
		{
			presenter.SetBorderAndTitleBar(true, false);
			await ActivateAsync(window);

			presenter.Maximize();
			await TestServices.WindowHelper.WaitFor(() => presenter.State == OverlappedPresenterState.Maximized);
			presenter.Restore();
			await TestServices.WindowHelper.WaitFor(() => presenter.State == OverlappedPresenterState.Restored);

			// Minimize is left out: CI VMs never complete the restore from the Dock, and a window left minimized
			// trips the macOS closed-window crash later in the run. Given_AppWindow covers Minimize on its own.
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
		}

#if HAS_UNO
		var nativeWindow = window.NativeWindow!;
		window.Close();
		await TestServices.WindowHelper.WaitFor(() => GetNativeHandle(nativeWindow) == 0);
#endif
	}

	[TestMethod]
	public void When_Colors_Set_They_Are_Kept()
	{
		// Shared title bar code sets these unconditionally; they must not throw on Uno targets that don't apply them.
		var titleBar = TestServices.WindowHelper.CurrentTestWindow.AppWindow.TitleBar;
		var color = global::Windows.UI.Color.FromArgb(255, 10, 20, 30);
		try
		{
			titleBar.ButtonForegroundColor = color;
			titleBar.ButtonBackgroundColor = color;
			titleBar.ButtonHoverBackgroundColor = color;
			titleBar.ButtonInactiveForegroundColor = color;

			titleBar.ButtonForegroundColor.Should().Be(color);
			titleBar.ButtonBackgroundColor.Should().Be(color);
			titleBar.ButtonHoverBackgroundColor.Should().Be(color);
			titleBar.ButtonInactiveForegroundColor.Should().Be(color);
		}
		finally
		{
			titleBar.ButtonForegroundColor = null;
			titleBar.ButtonBackgroundColor = null;
			titleBar.ButtonHoverBackgroundColor = null;
			titleBar.ButtonInactiveForegroundColor = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Window_Extends_Caption_Button_Backgrounds_Default_To_Transparent()
	{
		var window = new Window { Content = new Grid() };
		var titleBar = window.AppWindow.TitleBar;
		try
		{
			await ActivateAsync(window);
			titleBar.ButtonBackgroundColor.Should().BeNull();

			window.ExtendsContentIntoTitleBar = true;
			titleBar.ButtonBackgroundColor.Should().Be(global::Microsoft.UI.Colors.Transparent);
			titleBar.ButtonInactiveBackgroundColor.Should().Be(global::Microsoft.UI.Colors.Transparent);

			// Only the first opt-in resets them, so colors set afterwards survive turning it off and on again.
			var color = Color.FromArgb(255, 10, 20, 30);
			titleBar.ButtonBackgroundColor = color;
			window.ExtendsContentIntoTitleBar = false;
			window.ExtendsContentIntoTitleBar = true;
			titleBar.ButtonBackgroundColor.Should().Be(color);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

#if HAS_UNO
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	public async Task When_Button_Colors_Change_On_Win32_Caption_Buttons_Follow()
	{
		var window = new Window { Content = new Grid() };
		var titleBar = window.AppWindow.TitleBar;
		try
		{
			window.ExtendsContentIntoTitleBar = true;
			await ActivateAndWaitForActiveAsync(window);
			var minimize = await GetCaptionButtonAsync(window, "MinimizeButton");
			var defaultForeground = GetColor(minimize.Foreground);

			titleBar.ButtonForegroundColor = Color.FromArgb(128, 200, 0, 0);
			titleBar.ButtonBackgroundColor = Color.FromArgb(128, 0, 0, 200);

			// Like WinUI, only the background colors keep their alpha channel.
			GetColor(minimize.Foreground).Should().Be(Color.FromArgb(255, 200, 0, 0));
			GetColor(minimize.Background).Should().Be(Color.FromArgb(128, 0, 0, 200));

			titleBar.ButtonForegroundColor = Color.FromArgb(255, 0, 200, 0);
			GetColor(minimize.Foreground).Should().Be(Color.FromArgb(255, 0, 200, 0));

			titleBar.ButtonForegroundColor = null;
			GetColor(minimize.Foreground).Should().Be(defaultForeground);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	public async Task When_Caption_Button_Hovered_Or_Pressed_On_Win32_Colors_Follow_Except_Close()
	{
		var window = new Window { Content = new Grid() };
		var titleBar = window.AppWindow.TitleBar;
		var hoverBackground = Color.FromArgb(255, 1, 2, 3);
		var hoverForeground = Color.FromArgb(255, 4, 5, 6);
		var pressedBackground = Color.FromArgb(255, 7, 8, 9);
		var pressedForeground = Color.FromArgb(255, 10, 11, 12);
		try
		{
			window.ExtendsContentIntoTitleBar = true;
			await ActivateAndWaitForActiveAsync(window);
			var minimize = await GetCaptionButtonAsync(window, "MinimizeButton");
			var close = await GetCaptionButtonAsync(window, "CloseButton");

			titleBar.ButtonHoverBackgroundColor = hoverBackground;
			titleBar.ButtonHoverForegroundColor = hoverForeground;
			titleBar.ButtonPressedBackgroundColor = pressedBackground;
			titleBar.ButtonPressedForegroundColor = pressedForeground;

			VisualStateManager.GoToState(minimize, "PointerOver", false);
			GetColor(minimize.Background).Should().Be(hoverBackground);
			GetColor(minimize.Foreground).Should().Be(hoverForeground);

			VisualStateManager.GoToState(minimize, "Pressed", false);
			GetColor(minimize.Background).Should().Be(pressedBackground);
			GetColor(minimize.Foreground).Should().Be(pressedForeground);

			// The Close button always keeps the system hover and pressed colors.
			VisualStateManager.GoToState(close, "PointerOver", false);
			GetColor(close.Background).Should().NotBe(hoverBackground);
			GetColor(close.Foreground).Should().NotBe(hoverForeground);

			VisualStateManager.GoToState(close, "Pressed", false);
			GetColor(close.Background).Should().NotBe(pressedBackground);
			GetColor(close.Foreground).Should().NotBe(pressedForeground);

			VisualStateManager.GoToState(minimize, "Normal", false);
			VisualStateManager.GoToState(close, "Normal", false);
			GetColor(minimize.Background).Should().NotBe(hoverBackground);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			window.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	public async Task When_Window_Deactivated_On_Win32_Inactive_Button_Colors_Apply()
	{
		var window = new Window { Content = new Grid() };
		var other = new Window { Content = new Grid() };
		var titleBar = window.AppWindow.TitleBar;
		var activeForeground = Color.FromArgb(255, 200, 0, 0);
		var inactiveForeground = Color.FromArgb(255, 0, 0, 200);
		var inactiveBackground = Color.FromArgb(255, 0, 200, 0);
		try
		{
			titleBar.ButtonForegroundColor = activeForeground;
			titleBar.ButtonInactiveForegroundColor = inactiveForeground;
			window.ExtendsContentIntoTitleBar = true;
			titleBar.ButtonInactiveBackgroundColor = inactiveBackground;

			WindowActivationState? state = null;
			window.Activated += (s, e) => state = e.WindowActivationState;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => state is not null and not WindowActivationState.Deactivated);
			var minimize = await GetCaptionButtonAsync(window, "MinimizeButton");
			GetColor(minimize.Foreground).Should().Be(activeForeground);

			other.Activate();
			await TestServices.WindowHelper.WaitFor(() => state is WindowActivationState.Deactivated);

			GetColor(minimize.Foreground).Should().Be(inactiveForeground);
			GetColor(minimize.Background).Should().Be(inactiveBackground);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			other.Close();
			window.Close();
		}
	}

	private static async Task ActivateAndWaitForActiveAsync(Window window)
	{
		WindowActivationState? state = null;
		window.Activated += (s, e) => state = e.WindowActivationState;
		window.Activate();
		await TestServices.WindowHelper.WaitFor(() => state is not null and not WindowActivationState.Deactivated);
		await TestServices.WindowHelper.WaitForIdle();
	}

	private static async Task<Button> GetCaptionButtonAsync(Window window, string name)
	{
		DependencyObject element = window.Content;
		while (element is not null and not Uno.UI.Xaml.Controls.WindowChrome)
		{
			element = global::Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element);
		}

		var button = ((FrameworkElement)element).FindFirstDescendant<Button>(name)!;
		await TestServices.WindowHelper.WaitFor(() => button.ActualWidth > 0);
		return button;
	}

	private static Color GetColor(global::Microsoft.UI.Xaml.Media.Brush brush) => ((global::Microsoft.UI.Xaml.Media.SolidColorBrush)brush).Color;
#endif

	private static async Task ActivateAsync(Window window)
	{
		var activated = false;
		window.Activated += (s, e) => activated = true;
		window.Activate();
		await TestServices.WindowHelper.WaitFor(() => activated);
		await TestServices.WindowHelper.WaitForIdle();
	}

	private static int GetCaptionButtonsState(Window window)
	{
#if HAS_UNO
		var wrapper = window.AppWindow.NativeAppWindow;
		var method = wrapper.GetType().GetMethod("GetCaptionButtonsState", BindingFlags.Instance | BindingFlags.NonPublic);
		method.Should().NotBeNull();
		return (int)method!.Invoke(wrapper, [])!;
#else
		throw new NotSupportedException();
#endif
	}

	// MacOSWindowNative.Handle is reset once the NSWindow is actually closed.
	private static nint GetNativeHandle(object nativeWindow)
		=> (nint)nativeWindow.GetType().GetProperty("Handle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(nativeWindow)!;

	// What the native left-mouse-down hit-test callback gets for a content point in logical pixels.
	internal static int HitTestNonClient(Window window, double x, double y)
	{
#if HAS_UNO
		var wrapper = window.AppWindow.NativeAppWindow;
		var method = wrapper.GetType().GetMethod("HitTestNonClient", BindingFlags.Instance | BindingFlags.NonPublic);
		method.Should().NotBeNull();
		return Convert.ToInt32(method!.Invoke(wrapper, [x, y]));
#else
		throw new NotSupportedException();
#endif
	}

	// Hands the NSWindow a left-button press at a content point in logical pixels, as a click would.
	private static void SendLeftMouseDown(Window window, double x, double y, int clickCount)
	{
#if HAS_UNO
		var handle = GetNativeHandle(window.NativeWindow!);
		var nsEvent = objc_msgSend_mouseEvent(
			objc_getClass("NSEvent"),
			sel_registerName("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"),
			type: NSEventTypeLeftMouseDown,
			// The window's origin is its bottom-left corner, and the content covers the whole window when extended.
			location: new CGPoint { X = x, Y = window.Content.XamlRoot!.Size.Height - y },
			modifierFlags: 0,
			timestamp: 0,
			windowNumber: objc_msgSend(handle, sel_registerName("windowNumber")),
			context: 0,
			eventNumber: 0,
			clickCount: clickCount,
			pressure: 1);
		objc_msgSend(handle, sel_registerName("sendEvent:"), nsEvent);
#else
		throw new NotSupportedException();
#endif
	}

#if HAS_UNO
	private const nuint NSEventTypeLeftMouseDown = 1;

	[StructLayout(LayoutKind.Sequential)]
	private struct CGPoint
	{
		public double X;
		public double Y;
	}

	[DllImport("/usr/lib/libobjc.A.dylib")]
	private static extern nint objc_getClass(string name);

	[DllImport("/usr/lib/libobjc.A.dylib")]
	private static extern nint sel_registerName(string name);

	[DllImport("/usr/lib/libobjc.A.dylib")]
	private static extern nint objc_msgSend(nint receiver, nint selector);

	[DllImport("/usr/lib/libobjc.A.dylib")]
	private static extern void objc_msgSend(nint receiver, nint selector, nint arg);

	[DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
	private static extern nint objc_msgSend_mouseEvent(nint receiver, nint selector, nuint type, CGPoint location, nuint modifierFlags, double timestamp, nint windowNumber, nint context, nint eventNumber, nint clickCount, float pressure);
#endif
}
#endif
