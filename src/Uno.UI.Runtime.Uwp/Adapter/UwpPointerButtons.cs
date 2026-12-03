#nullable enable

using System;

namespace Uno.UI.Runtime.Uwp;

/// <summary>The buttons pressed during a pointer event (the <c>PointerPointProperties.Is*Pressed</c> flags).</summary>
[Flags]
public enum UwpPointerButtons
{
	None = 0,
	Left = 1 << 0,
	Right = 1 << 1,
	Middle = 1 << 2,
	XButton1 = 1 << 3,
	XButton2 = 1 << 4,
	Barrel = 1 << 5,
}
