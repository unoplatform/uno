#nullable enable

using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI.Core;

namespace Uno.UI.Runtime.Uwp.UI;

internal sealed partial class UwpWindowWrapper : IUnoCorePointerInputSource
{
#pragma warning disable CS0067 // TODO (P3): raised from _adapter.PointerChanged
	public event TypedEventHandler<object, PointerEventArgs>? PointerCaptureLost;
	public event TypedEventHandler<object, PointerEventArgs>? PointerEntered;
	public event TypedEventHandler<object, PointerEventArgs>? PointerExited;
	public event TypedEventHandler<object, PointerEventArgs>? PointerMoved;
	public event TypedEventHandler<object, PointerEventArgs>? PointerPressed;
	public event TypedEventHandler<object, PointerEventArgs>? PointerReleased;
	public event TypedEventHandler<object, PointerEventArgs>? PointerWheelChanged;
	public event TypedEventHandler<object, PointerEventArgs>? PointerCancelled;
#pragma warning restore CS0067

	public bool HasCapture => false;

	public CoreCursor? PointerCursor { get; set; }

	public Point PointerPosition => default;

	public void SetPointerCapture()
	{
	}

	public void ReleasePointerCapture()
	{
	}

	void IUnoCorePointerInputSource.SetPointerCapture(PointerIdentifier pointer)
	{
	}

	void IUnoCorePointerInputSource.ReleasePointerCapture(PointerIdentifier pointer)
	{
	}

	private void InitializePointers()
	{
		// TODO (P3): subscribe to _adapter.PointerChanged; convert positions with _metrics.ToEffective.
	}
}
