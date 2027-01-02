using Microsoft.UI.Input;

namespace Uno.UI.Runtime.X11;

// Kept as a standalone type (rather than X11PointerInputSource members) so the button state
// can be unit-tested without an X11 display.
internal static class X11PointerButtons
{
	internal const int LEFT = 1;
	internal const int MIDDLE = 2;
	internal const int RIGHT = 3;
	internal const int SCROLL_UP = 4;
	internal const int SCROLL_DOWN = 5;
	internal const int SCROLL_LEFT = 6;
	internal const int SCROLL_RIGHT = 7;
	internal const int XButton1 = 8;
	internal const int XButton2 = 9;

	// Bit N of the mask is X11 button N, so bit 0 is not used and the X buttons need more than a byte.
	internal static int Press(int pressedButtons, int button) => pressedButtons | (1 << button);

	internal static int Release(int pressedButtons, int button) => pressedButtons & ~(1 << button);

	internal static PointerPointProperties CreateMouseProperties(int pressedButtons) => new()
	{
		IsLeftButtonPressed = (pressedButtons & (1 << LEFT)) != 0,
		IsMiddleButtonPressed = (pressedButtons & (1 << MIDDLE)) != 0,
		IsRightButtonPressed = (pressedButtons & (1 << RIGHT)) != 0,
		IsXButton1Pressed = (pressedButtons & (1 << XButton1)) != 0,
		IsXButton2Pressed = (pressedButtons & (1 << XButton2)) != 0,
		IsInRange = true,
		IsPrimary = true,
	};
}
