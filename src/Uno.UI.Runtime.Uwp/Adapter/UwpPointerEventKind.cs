#nullable enable

namespace Uno.UI.Runtime.Uwp;

/// <summary>Which <c>CoreWindow</c> pointer event was raised.</summary>
public enum UwpPointerEventKind
{
	Entered,
	Exited,
	Pressed,
	Moved,
	Released,
	WheelChanged,
	CaptureLost,
	Cancelled,
}
