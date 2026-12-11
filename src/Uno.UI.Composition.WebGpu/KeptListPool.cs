#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Uno.UI.Composition.WebGpu;

/// <summary>
/// Lists that live as long as a compiled recording, pooled by power-of-two capacity. Render thread only: a returned
/// list is reused after the next frame starts, once the frame that may still have been reading it has ended.
/// </summary>
internal sealed class KeptListPool<T>
{
	// What the pool may hold in all, so a burst of released recordings doesn't stay pinned.
	private const long MaxPooledBytes = 8 * 1024 * 1024;
	// A list whose array would take a quarter of that is allocated at its exact size and left to the GC.
	private const long MaxListBytes = MaxPooledBytes / 4;
	private const int MaxClass = 16;

	private readonly Stack<List<T>>[] _free = new Stack<List<T>>[MaxClass + 1];
	private readonly List<List<T>> _returned = new();
	private long _pooledBytes;

	/// <summary>An empty list that holds <paramref name="count"/> items without growing.</summary>
	public List<T> Rent(int count)
	{
		var cls = ClassOf(count);
		var cap = 1L << cls;
		if (cls > MaxClass || cap * Unsafe.SizeOf<T>() > MaxListBytes)
		{
			return new List<T>(count);
		}
		if (_free[cls] is { Count: > 0 } free)
		{
			_pooledBytes -= cap * Unsafe.SizeOf<T>();
			return free.Pop();
		}
		return new List<T>((int)cap);
	}

	/// <summary>Hands a list back; it becomes reusable at the next <see cref="BeginFrame"/>.</summary>
	public void Return(List<T>? list)
	{
		if (list is not null)
		{
			_returned.Add(list);
		}
	}

	/// <summary>Makes the lists returned since the last frame available again.</summary>
	public void BeginFrame()
	{
		foreach (var list in _returned)
		{
			var cap = list.Capacity;
			if (cap == 0 || !BitOperations.IsPow2(cap))
			{
				continue;
			}
			var cls = BitOperations.Log2((uint)cap);
			var bytes = (long)cap * Unsafe.SizeOf<T>();
			if (cls > MaxClass || bytes > MaxListBytes || _pooledBytes + bytes > MaxPooledBytes)
			{
				continue;
			}
			list.Clear();
			(_free[cls] ??= new Stack<List<T>>()).Push(list);
			_pooledBytes += bytes;
		}
		_returned.Clear();
	}

	private static int ClassOf(int count) => count <= 4 ? 2 : BitOperations.Log2(BitOperations.RoundUpToPowerOf2((uint)count));
}
