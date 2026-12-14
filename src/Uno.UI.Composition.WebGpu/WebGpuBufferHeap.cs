#nullable disable
using System;
using System.Collections.Generic;
using Silk.NET.WebGPU;
using Buffer = Silk.NET.WebGPU.Buffer;

namespace Uno.UI.Composition.WebGpu;

/// <summary>A block of a <see cref="WebGpuBufferHeap"/> page.</summary>
internal readonly unsafe record struct HeapBlock(WebGpuBufferHeap Heap, nint Buf, int Offset, int Bytes)
{
	public Buffer* Buffer => (Buffer*)Buf;

	public void Free() => Heap.Free(Buf, Offset, Bytes);
}

/// <summary>
/// Hands out small blocks of shared GPU buffers. A GPU buffer costs a whole placed-resource slot however small it is
/// (64 KB on D3D12), and a scene keeps several per cached recording, so a buffer each commits far more memory than its
/// contents need.
/// </summary>
internal sealed unsafe class WebGpuBufferHeap : IDisposable
{
	/// <summary>Vertex blocks start on a multiple of every vertex stride, so a block's ops address it by vertex index
	/// from the page's start and the encoder binds the whole page.</summary>
	internal const int VertexAlign = 352; // bytes: lcm(8, 22, 4) floats

	/// <summary>WebGPU's minimum uniform and storage binding offset alignment.</summary>
	internal const int BindingAlign = 256;

	private const int PageBytes = 1 << 20;

	/// <summary>A block larger than this gets a buffer of its own: it already fills its slot, and would fragment pages.</summary>
	internal const int MaxBlockBytes = PageBytes / 4;

	private sealed class Page
	{
		public Buffer* Buf;
		public int Used;
		// Free ranges as (offset, length), sorted by offset and never adjacent.
		public readonly List<(int Offset, int Length)> Free = new() { (0, PageBytes) };
	}

	private readonly WebGpuDevice _d;
	private readonly BufferUsage _usage;
	private readonly int _align;
	private readonly List<Page> _pages = new();
	private readonly Dictionary<nint, Page> _byBuffer = new();
	private readonly object _gate = new();

	public WebGpuBufferHeap(WebGpuDevice d, BufferUsage usage, int align)
	{
		_d = d;
		_usage = usage | BufferUsage.CopyDst;
		_align = align;
	}

	/// <summary>A block of <paramref name="bytes"/> in a shared page, or false when it is too large for one.</summary>
	public bool TryAlloc(int bytes, out HeapBlock block)
	{
		var ok = TryAlloc(bytes, out Buffer* buf, out var offset);
		block = ok ? new HeapBlock(this, (nint)buf, offset, bytes) : default;
		return ok;
	}

	private bool TryAlloc(int bytes, out Buffer* buf, out int offset)
	{
		buf = null;
		offset = 0;
		if (bytes <= 0 || bytes > MaxBlockBytes) { return false; }
		var size = (bytes + _align - 1) / _align * _align;
		lock (_gate)
		{
			foreach (var page in _pages)
			{
				if (TryTake(page, size, out offset)) { buf = page.Buf; return true; }
			}

			var bd = new BufferDescriptor { Size = PageBytes, Usage = _usage };
			var fresh = new Page { Buf = _d.Api.DeviceCreateBuffer(_d.Dev, &bd) };
			_pages.Add(fresh);
			_byBuffer[(nint)fresh.Buf] = fresh;
			TryTake(fresh, size, out offset);
			buf = fresh.Buf;
			return true;
		}
	}

	private static bool TryTake(Page page, int size, out int offset)
	{
		var free = page.Free;
		for (var i = 0; i < free.Count; i++)
		{
			var (at, length) = free[i];
			if (length < size) { continue; }
			if (length == size) { free.RemoveAt(i); }
			else { free[i] = (at + size, length - size); }
			page.Used += size;
			offset = at;
			return true;
		}
		offset = 0;
		return false;
	}

	/// <summary>Takes a block back. Only once the GPU is done with the frames that drew it (see the device's deferred release).</summary>
	public void Free(nint buf, int offset, int bytes)
	{
		var size = (bytes + _align - 1) / _align * _align;
		lock (_gate)
		{
			if (!_byBuffer.TryGetValue(buf, out var page)) { return; }
			var free = page.Free;
			var i = 0;
			while (i < free.Count && free[i].Offset < offset) { i++; }
			var start = offset;
			var end = offset + size;
			if (i > 0 && free[i - 1].Offset + free[i - 1].Length == start)
			{
				i--;
				start = free[i].Offset;
				free.RemoveAt(i);
			}
			if (i < free.Count && free[i].Offset == end)
			{
				end += free[i].Length;
				free.RemoveAt(i);
			}
			free.Insert(i, (start, end - start));
			page.Used -= size;

			// One empty page stays for the next recordings, so a rebuilt recording doesn't recreate it every frame.
			if (page.Used == 0 && _pages.Exists(p => p != page && p.Used == 0))
			{
				_pages.Remove(page);
				_byBuffer.Remove(buf);
				_d.Api.BufferDestroy(page.Buf);
				_d.Api.BufferRelease(page.Buf);
			}
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			foreach (var page in _pages) { _d.Api.BufferRelease(page.Buf); }
			_pages.Clear();
			_byBuffer.Clear();
		}
	}
}
