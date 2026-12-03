#nullable enable

using System;

namespace Uno.UI.Runtime.Uwp;

public class UwpHandledEventArgs : EventArgs
{
	/// <summary>Set by the host; read back by the adapter and copied to the native event args.</summary>
	public bool Handled { get; set; }
}
