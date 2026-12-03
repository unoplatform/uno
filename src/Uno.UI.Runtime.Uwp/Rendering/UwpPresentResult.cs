#nullable enable

namespace Uno.UI.Runtime.Uwp.Rendering;

internal enum UwpPresentResult
{
	Presented,

	/// <summary>The window is not visible; nothing waited for the vertical blank.</summary>
	Occluded,

	/// <summary>The device was removed or reset; the presenter must be recreated.</summary>
	DeviceLost,
}
