using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.System;

namespace DirectUI;

internal static class XboxUtility
{
	// Uno specific: hosts that run on a console (e.g. the UWP host on Xbox) set this at startup.
	internal static bool IsOnXboxOverride { get; set; }

	// Uno specific: tvOS shares the Xbox "10-foot", remote-first input model.
	internal static bool IsOnXbox() => IsOnXboxOverride || OperatingSystem.IsTvOS();

	internal static bool IsGamepadNavigationInput(VirtualKey key)
	{
		return (int)key >= (int)VirtualKey.GamepadA && (int)key <= (int)VirtualKey.GamepadRightThumbstickLeft;
	}
}
