#nullable enable

namespace Uno.UI.Runtime.Uwp;

/// <summary>A <c>CoreWindow</c> pointer event and its <c>CurrentPoint</c>, flattened.</summary>
public sealed class UwpPointerEventArgs : UwpHandledEventArgs
{
	public required UwpPointerEventKind Kind { get; init; }

	public required uint PointerId { get; init; }

	public required UwpPointerDeviceType DeviceType { get; init; }

	/// <summary><c>PointerPoint.FrameId</c>.</summary>
	public uint FrameId { get; init; }

	/// <summary><c>PointerPoint.Timestamp</c>, in microseconds.</summary>
	public ulong Timestamp { get; init; }

	/// <summary>Position relative to the window, in view pixels.</summary>
	public double X { get; init; }

	/// <inheritdoc cref="X"/>
	public double Y { get; init; }

	/// <summary><c>PointerPoint.RawPosition</c>: the position before prediction, in view pixels.</summary>
	public double RawX { get; init; }

	/// <inheritdoc cref="RawX"/>
	public double RawY { get; init; }

	public bool IsInContact { get; init; }

	public bool IsInRange { get; init; }

	public bool IsPrimary { get; init; }

	public UwpPointerButtons Buttons { get; init; }

	public UwpPointerUpdateKind UpdateKind { get; init; }

	/// <summary><c>PointerPointProperties.MouseWheelDelta</c>; positive is up or right.</summary>
	public int WheelDelta { get; init; }

	public bool IsHorizontalWheel { get; init; }

	public UwpKeyModifiers Modifiers { get; init; }

	// Pen and touch

	public float Pressure { get; init; }

	public float XTilt { get; init; }

	public float YTilt { get; init; }

	public float Twist { get; init; }

	public float Orientation { get; init; }

	public bool IsEraser { get; init; }

	public bool IsInverted { get; init; }

	/// <summary><c>PointerPointProperties.ContactRect</c>, in view pixels.</summary>
	public UwpRect ContactRect { get; init; }
}
