#nullable enable

namespace Uno.UI.Runtime.Uwp;

/// <summary>A rectangle in view pixels, passed across the <see cref="IUwpCoreWindowAdapter"/> boundary.</summary>
public readonly record struct UwpRect(double X, double Y, double Width, double Height);
