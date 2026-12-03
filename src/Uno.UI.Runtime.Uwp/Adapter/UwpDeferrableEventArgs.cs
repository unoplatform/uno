#nullable enable

using System;

namespace Uno.UI.Runtime.Uwp;

/// <summary>Args for a lifecycle event the host may need to finish asynchronously.</summary>
public sealed class UwpDeferrableEventArgs : EventArgs
{
	private readonly Func<IDisposable> _getDeferral;

	public UwpDeferrableEventArgs(DateTimeOffset? deadline, Func<IDisposable> getDeferral)
	{
		Deadline = deadline;
		_getDeferral = getDeferral ?? throw new ArgumentNullException(nameof(getDeferral));
	}

	/// <summary>When the system stops waiting, if it says so (only <c>Suspending</c> does).</summary>
	public DateTimeOffset? Deadline { get; }

	/// <summary>Takes a deferral; dispose it to complete.</summary>
	public IDisposable GetDeferral() => _getDeferral();
}
