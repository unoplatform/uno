#nullable enable

using System;

namespace Uno.UI.Runtime.Uwp;

/// <summary>Mirrors <c>Windows.System.VirtualKeyModifiers</c>.</summary>
[Flags]
public enum UwpKeyModifiers
{
	None = 0,
	Control = 1,
	Menu = 2,
	Shift = 4,
	Windows = 8,
}
