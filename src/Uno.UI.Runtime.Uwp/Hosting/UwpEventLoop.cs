#nullable enable

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using Uno.Foundation.Logging;
using Uno.UI.Dispatching;

namespace Uno.UI.Runtime.Uwp.Hosting;

/// <summary>
/// Runs Uno's dispatcher work on the <c>CoreWindow</c> thread: a priority queue drained by a single
/// coalesced <see cref="IUwpCoreWindowAdapter.Post"/>.
/// </summary>
internal sealed class UwpEventLoop
{
	// Past this, hand the thread back so CoreWindow input and system events aren't starved.
	private const long DrainBudgetMs = 8;

	private readonly IUwpCoreWindowAdapter _adapter;
	private readonly ConcurrentQueue<Action>[] _queues;
	private int _drainPosted;

	public UwpEventLoop(IUwpCoreWindowAdapter adapter)
	{
		_adapter = adapter;
		_queues = new ConcurrentQueue<Action>[Enum.GetValues<NativeDispatcherPriority>().Length];
		for (var i = 0; i < _queues.Length; i++)
		{
			_queues[i] = new();
		}
	}

	public void Schedule(Action action, NativeDispatcherPriority priority)
	{
		ArgumentNullException.ThrowIfNull(action);

		_queues[(int)priority].Enqueue(action);
		PostDrain();
	}

	private void PostDrain()
	{
		if (Interlocked.Exchange(ref _drainPosted, 1) == 0)
		{
			_adapter.Post(Drain);
		}
	}

	private void Drain()
	{
		var started = Stopwatch.GetTimestamp();

		// Cleared before draining: anything queued from here on posts a new drain, so nothing is lost.
		Volatile.Write(ref _drainPosted, 0);

		while (TryDequeue(out var action))
		{
			try
			{
				action();
			}
			catch (Exception e)
			{
				this.Log().Error("Unhandled exception in a dispatched action", e);
			}

			if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > DrainBudgetMs)
			{
				PostDrain();
				return;
			}
		}
	}

	private bool TryDequeue(out Action action)
	{
		foreach (var queue in _queues)
		{
			if (queue.TryDequeue(out action!))
			{
				return true;
			}
		}

		action = null!;
		return false;
	}
}
