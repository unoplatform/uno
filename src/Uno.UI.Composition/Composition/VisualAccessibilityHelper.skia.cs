#nullable enable

using System;
using Microsoft.UI.Composition;

namespace Uno.Helpers;

internal static class VisualAccessibilityHelper
{
	internal static Action<Visual>? ExternalOnVisualOffsetOrSizeChanged { get; set; }

	/// <summary>
	/// Raised when a visual's transform changed by more than a translation (a scale, rotation or skew), which
	/// changes the bounds of every visual below it rather than only moving them.
	/// </summary>
	internal static Action<Visual>? ExternalOnVisualTransformChanged { get; set; }
}
