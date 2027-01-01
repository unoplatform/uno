using System;
using Microsoft.UI.Input;
using Uno.Foundation.Extensibility;

namespace Uno.UI.Runtime.MacOS;

internal sealed class MacOSGestureRecognizerExtension : IGestureRecognizerExtension
{
	private static readonly MacOSGestureRecognizerExtension _instance = new();

	private MacOSGestureRecognizerExtension()
	{
	}

	public static void Register() => ApiExtensibility.Register(typeof(IGestureRecognizerExtension), _ => _instance);

	public ulong? MultiTapMaxDelayMicroseconds
		=> (ulong)TimeSpan.FromSeconds(NativeUno.uno_get_double_click_interval()).TotalMicroseconds;
}
