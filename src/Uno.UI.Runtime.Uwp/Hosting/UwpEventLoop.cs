#nullable enable

using System;
using Uno.UI.Dispatching;

namespace Uno.UI.Runtime.Uwp.Hosting;

/// <summary>Runs Uno's dispatcher work on the <c>CoreWindow</c> thread.</summary>
internal sealed class UwpEventLoop
{
	private readonly IUwpCoreWindowAdapter _adapter;

	public UwpEventLoop(IUwpCoreWindowAdapter adapter)
	{
		_adapter = adapter;
	}

	public void Schedule(Action action, NativeDispatcherPriority priority)
	{
		// TODO (P2): a priority-aware ConcurrentQueue drained by one coalesced adapter.Post, as in Win32EventLoop.
		_adapter.Post(action);
	}
}
