#nullable enable

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI.Core;


namespace Windows.UI.Input.Preview.Injection;

using PointerPoint = global::Microsoft.UI.Input.PointerPoint;
using PointerPointProperties = global::Microsoft.UI.Input.PointerPointProperties;
using PointerUpdateKind = global::Microsoft.UI.Input.PointerUpdateKind;

internal class InjectedInputState
{
	private static long _initialTimestamp = Stopwatch.GetTimestamp();
	private static int _lastFrameId;

	public InjectedInputState(PointerDeviceType type)
	{
		Type = type;
		StartNewSequence(true);
	}

	public PointerDeviceType Type { get; }

	public uint PointerId { get; set; }

	public ulong Timestamp { get; set; }

	public Point Position { get; set; }

	public global::Microsoft.UI.Input.PointerPointProperties Properties { get; set; } = new();

	public void StartNewSequence(bool initial = false)
	{
		if (initial)
		{
			Timestamp = (ulong)Stopwatch.GetElapsedTime(_initialTimestamp).TotalMicroseconds;
		}
		else
		{
			Timestamp = Timestamp + 1000; // Continue from the previous timestamp, but move forward in time by 1ms
		}
	}

	// Each injected frame gets a new, increasing id, like real input: per-frame dedup (`DragOperation.Moved`,
	// `PointerCapture`) relies on it. Injected mouse, touch and pen share this counter.
	// Native input uses host-specific IDs, so mixing native and injected frames does not guarantee ordering.
	internal static uint NextFrameId() => (uint)Interlocked.Increment(ref _lastFrameId);

	public void Update(PointerEventArgs args)
	{
		PointerId = args.CurrentPoint.PointerId;
		Timestamp = args.CurrentPoint.Timestamp;
		Position = args.CurrentPoint.Position;
		Properties = args.CurrentPoint.Properties;
	}
}
