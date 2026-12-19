// The shared uniform buffers: one GPU buffer holds a frame's (or the arena's) clip and gradient uniforms in
// fixed slots, so a frame uploads once per chunk and binds by offset instead of a buffer and a queue write per draw.
#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Silk.NET.WebGPU;
using Buffer = Silk.NET.WebGPU.Buffer;
using Uno.UI.Composition.Drawing;
using Windows.Graphics.Effects.Interop;
using Windows.Foundation;
using WColor = Windows.UI.Color;

namespace Uno.UI.Composition.WebGpu;

// Per-frame uniform slab: 256-aligned slots in a shared buffer, each with a bind group created once and reused
// for the life of the slab. A frame's gradient uniforms then upload in ONE queue write per chunk instead of one
// per gradient — a native call costs far more than the bytes it carries. Slots are handed out sequentially and
// recycled every frame (Reset), so the used range is always a contiguous prefix.
internal sealed unsafe class WebGpuUniformSlab : IDisposable
{
	private const int ChunkSlots = 256;

	private sealed class Chunk
	{
		public Buffer* Buf;
		// The slots' CPU copy, in native memory: it lives as long as the chunk, and on the managed heap it would sit on the
		// large-object heap for good.
		public float* Shadow;
		public BindGroup*[] Bgs;
	}

	private readonly WebGpuDevice _d;
	private WebGPU Api => _d.Api;
	private readonly List<Chunk> _chunks = new();
	private readonly int _uniformBytes, _slotBytes, _slotFloats, _uniformFloats;
	// A constant texture bound at binding 1 of every slot's group (the clip layouts carry the path-clip mask there;
	// slab-rented clips have none and bind the placeholder). Zero for layouts with only the uniform.
	private readonly TextureView* _extraTexture, _extraTexture2;
	private readonly Sampler* _sampler;
	private readonly Buffer* _extraBuffer;   // bindings 1..4 when set (clip layouts)
	private readonly BufferUsage _usage;
	private int _next;

	public WebGpuUniformSlab(WebGpuDevice d, int uniformBytes, TextureView* extraTexture = null, BufferUsage usage = BufferUsage.Uniform | BufferUsage.CopyDst, TextureView* extraTexture2 = null, Sampler* sampler = null, Buffer* extraBuffer = null)
	{
		_d = d;
		_usage = usage;
		_extraTexture = extraTexture;
		_extraTexture2 = extraTexture2;
		_sampler = sampler;
		_extraBuffer = extraBuffer;
		_uniformBytes = uniformBytes;
		_uniformFloats = uniformBytes / sizeof(float);
		_slotBytes = (uniformBytes + 255) / 256 * 256;   // uniform bind offsets must be 256-aligned
		_slotFloats = _slotBytes / sizeof(float);
	}

	public void Reset() => _next = 0;

	/// <summary>Copies `data` into the next slot and returns that slot's (persistent) bind group.</summary>
	public BindGroup* Rent(BindGroupLayout* layout, float[] data)
	{
		var idx = _next++;
		var ci = idx / ChunkSlots;
		while (_chunks.Count <= ci)
		{
			var bd = new BufferDescriptor { Size = (nuint)(ChunkSlots * _slotBytes), Usage = _usage };
			_chunks.Add(new Chunk { Buf = Api.DeviceCreateBuffer(_d.Dev, &bd), Shadow = (float*)NativeMemory.AllocZeroed((nuint)(ChunkSlots * _slotFloats), sizeof(float)), Bgs = new BindGroup*[ChunkSlots] });
		}
		var c = _chunks[ci];
		var slot = idx % ChunkSlots;
		data.AsSpan(0, Math.Min(data.Length, _uniformFloats)).CopyTo(new Span<float>(c.Shadow + slot * _slotFloats, _slotFloats));
		if (c.Bgs[slot] == null)
		{
			var e = stackalloc BindGroupEntry[5];
			e[0] = new BindGroupEntry { Binding = 0, Buffer = c.Buf, Offset = (nuint)(slot * _slotBytes), Size = (nuint)_uniformBytes };
			int n = 1;
			if (_extraTexture != null) { e[n++] = new BindGroupEntry { Binding = 1, TextureView = _extraTexture }; }
			if (_extraTexture2 != null) { e[n++] = new BindGroupEntry { Binding = 2, TextureView = _extraTexture2 }; }
			if (_sampler != null) { e[n++] = new BindGroupEntry { Binding = 3, Sampler = _sampler }; }
			if (_extraBuffer != null) { e[n++] = new BindGroupEntry { Binding = 4, Buffer = _extraBuffer, Offset = 0, Size = WebGpuFrame.ClipEntryBytes }; }
			var bgd = new BindGroupDescriptor { Layout = layout, EntryCount = (nuint)n, Entries = e };
			c.Bgs[slot] = Api.DeviceCreateBindGroup(_d.Dev, &bgd);
		}
		return c.Bgs[slot];
	}

	/// <summary>Uploads the used prefix — call before any submit whose commands read these uniforms. Re-uploading
	/// a range an earlier submit already consumed is harmless: queue writes are ordered against submits.</summary>
	public void Flush()
	{
		var used = _next;
		for (int ci = 0; ci < _chunks.Count && used > 0; ci++)
		{
			var n = Math.Min(used, ChunkSlots);
			var c = _chunks[ci];
			Api.QueueWriteBuffer(_d.Q, c.Buf, 0, c.Shadow, (nuint)(n * _slotBytes));
			used -= n;
		}
	}

	public void Dispose()
	{
		foreach (var c in _chunks)
		{
			for (var i = 0; i < c.Bgs.Length; i++) { if (c.Bgs[i] != null) { Api.BindGroupRelease(c.Bgs[i]); } }
			if (c.Buf != null) { Api.BufferRelease(c.Buf); }
			NativeMemory.Free(c.Shadow);
		}
		_chunks.Clear();
	}
}

/// <summary>
/// Where each replay site sits, one slot per stamp: a uniform buffer of 256-byte slots with a shadow copy and a
/// dirty range, flushed once a frame. A move rewrites eight floats here instead of every op's clip uniform.
/// </summary>
internal sealed unsafe class WebGpuSiteSlab : IDisposable
{
	private sealed class Chunk
	{
		public Buffer* Buf;
		// The slots' CPU copy, in native memory: it lives as long as the chunk, and on the managed heap it would sit on the
		// large-object heap for good.
		public float* Shadow;
		// Which slots changed, not just the span they fall in: the sites written in a frame are scattered over the
		// chunk, so the enclosing range covers most of it while a screenful is a few dozen slots.
		public bool[] Dirty;
		public int DirtyMin = int.MaxValue;
		public int DirtyMax = -1;
	}

	// Two vec4s of placement, three of clip header, then four entries.
	private const int SlotBytes = 512;
	private const int SlotFloats = SlotBytes / sizeof(float);
	private const int ChunkSlots = (1 << 19) / SlotBytes;

	private readonly WebGpuDevice _d;
	private WebGPU Api => _d.Api;
	private readonly List<Chunk> _chunks = new();
	private readonly Stack<int> _free = new();
	private int _next;

	public WebGpuSiteSlab(WebGpuDevice d) => _d = d;

	public nint Alloc()
	{
		int slot;
		if (_free.Count > 0) { slot = _free.Pop(); }
		else
		{
			slot = _next++;
			if (slot / ChunkSlots >= _chunks.Count)
			{
				var bd = new BufferDescriptor { Size = (nuint)(ChunkSlots * SlotBytes), Usage = BufferUsage.Uniform | BufferUsage.CopyDst };
				_chunks.Add(new Chunk { Buf = Api.DeviceCreateBuffer(_d.Dev, &bd), Shadow = (float*)NativeMemory.AllocZeroed((nuint)(ChunkSlots * SlotFloats), sizeof(float)), Dirty = new bool[ChunkSlots] });
			}
		}
		return slot + 1;
	}

	public void Free(nint handle) { if (handle != 0) { _free.Push((int)handle - 1); } }

	private Chunk ChunkOf(nint handle, out int idx)
	{
		var slot = (int)handle - 1;
		idx = slot % ChunkSlots;
		return _chunks[slot / ChunkSlots];
	}

	public Buffer* BufferOf(nint handle) => ChunkOf(handle, out _).Buf;
	public uint OffsetOf(nint handle) { ChunkOf(handle, out var idx); return (uint)(idx * SlotBytes); }

	/// <summary>The slot's floats, to fill in place. Call <see cref="MarkDirty"/> after.</summary>
	public Span<float> SlotSpan(nint handle)
	{
		var c = ChunkOf(handle, out var idx);
		c.Dirty[idx] = true;
		if (idx < c.DirtyMin) { c.DirtyMin = idx; }
		if (idx > c.DirtyMax) { c.DirtyMax = idx; }
		return new Span<float>(c.Shadow + idx * SlotFloats, SlotFloats);
	}

	/// <summary>One queue write per RUN of changed slots, so an untouched slot between two written ones is not
	/// re-uploaded. A run costs a native call, which is still far less than the bytes the enclosing range carried.</summary>
	public void Flush()
	{
		foreach (var c in _chunks)
		{
			if (c.DirtyMax < 0) { continue; }
			for (int i = c.DirtyMin; i <= c.DirtyMax; i++)
			{
				if (!c.Dirty[i]) { continue; }
				int end = i;
				while (end <= c.DirtyMax && c.Dirty[end]) { c.Dirty[end] = false; end++; }
				int lo = i * SlotFloats, len = (end - i) * SlotFloats;
				Api.QueueWriteBuffer(_d.Q, c.Buf, (nuint)(lo * sizeof(float)), c.Shadow + lo, (nuint)(len * sizeof(float)));
				i = end;
			}
			Array.Clear(c.Dirty, c.DirtyMin, c.DirtyMax + 1 - c.DirtyMin);
			c.DirtyMin = int.MaxValue;
			c.DirtyMax = -1;
		}
	}

	public void Dispose()
	{
		foreach (var c in _chunks)
		{
			if (c.Buf != null) { Api.BufferRelease(c.Buf); }
			NativeMemory.Free(c.Shadow);
		}
		_chunks.Clear();
	}
}

internal sealed unsafe class WebGpuClipSlab : IDisposable
{
	// Owned ClipU slots: chunked uniform buffers of fixed slots (uniform bind offsets align to 256), a shadow copy
	// and dirty tracking, so a per-frame restamp is a shadow write flushed once per chunk. A slot whose draw has
	// more than four clips also owns the storage buffer holding the rest.
	private sealed class Chunk
	{
		public Buffer* Buf;
		// The slots' CPU copy, in native memory: it lives as long as the chunk, and on the managed heap it would sit on the
		// large-object heap for good.
		public float* Shadow;
		public HeapBlock[] More;
		public bool[] Dirty;
		public int DirtyMin = int.MaxValue;
		public int DirtyMax = -1;
	}

	private const int SlotBytes = (WebGpuFrame.ClipUBytes + 255) / 256 * 256;
	private const int SlotFloats = SlotBytes / sizeof(float);
	private const int ChunkSlots = (1 << 20) / SlotBytes;

	private readonly WebGpuDevice _d;
	private WebGPU Api => _d.Api;
	private readonly List<Chunk> _chunks = new();
	private readonly Stack<int> _free = new();
	private int _next;

	public WebGpuClipSlab(WebGpuDevice d) => _d = d;

	/// <summary>A slot handle: its index plus one, so 0 means none.</summary>
	public nint Alloc()
	{
		int slot;
		if (_free.Count > 0) { slot = _free.Pop(); }
		else
		{
			slot = _next++;
			if (slot / ChunkSlots >= _chunks.Count)
			{
				var bd = new BufferDescriptor { Size = (nuint)(ChunkSlots * SlotBytes), Usage = BufferUsage.Uniform | BufferUsage.CopyDst };
				_chunks.Add(new Chunk { Buf = Api.DeviceCreateBuffer(_d.Dev, &bd), Shadow = (float*)NativeMemory.AllocZeroed((nuint)(ChunkSlots * SlotFloats), sizeof(float)), More = new HeapBlock[ChunkSlots], Dirty = new bool[ChunkSlots] });
			}
		}
		return slot + 1;
	}

	public void Free(nint handle)
	{
		if (handle == 0) { return; }
		var c = ChunkOf(handle, out var idx);
		var more = c.More[idx];
		if (more.Heap is not null) { _d.DeferRelease(more); }
		else if (more.Buf != 0) { _d.DeferReleaseBuffer(more.Buffer); }
		c.More[idx] = default;
		_free.Push((int)handle - 1);
	}

	private Chunk ChunkOf(nint handle, out int idx)
	{
		var slot = (int)handle - 1;
		idx = slot % ChunkSlots;
		return _chunks[slot / ChunkSlots];
	}

	public HeapBlock MoreOf(nint handle) => ChunkOf(handle, out var idx).More[idx];
	public void SetMore(nint handle, HeapBlock block) => ChunkOf(handle, out var idx).More[idx] = block;
	public Buffer* BufferOf(nint handle) => ChunkOf(handle, out _).Buf;
	public uint OffsetOf(nint handle) { ChunkOf(handle, out var idx); return (uint)(idx * SlotBytes); }

	/// <summary>
	/// The slot's own floats, to patch in place. A restamp that only moves a recording changes a dozen of the
	/// hundred-odd floats in a ClipU, so writing those directly beats rebuilding the whole thing and copying it.
	/// Call <see cref="MarkDirty"/> after writing.
	/// </summary>
	public Span<float> SlotSpan(nint handle)
	{
		var c = ChunkOf(handle, out var idx);
		return new Span<float>(c.Shadow + idx * SlotFloats, SlotFloats);
	}

	public void MarkDirty(nint handle)
	{
		var c = ChunkOf(handle, out var idx);
		c.Dirty[idx] = true;
		if (idx < c.DirtyMin) { c.DirtyMin = idx; }
		if (idx > c.DirtyMax) { c.DirtyMax = idx; }
	}

	public void Write(nint handle, float[] clipU, int floats)
	{
		var c = ChunkOf(handle, out var idx);
		clipU.AsSpan(0, Math.Min(floats, SlotFloats)).CopyTo(new Span<float>(c.Shadow + idx * SlotFloats, SlotFloats));
		c.Dirty[idx] = true;
		if (idx < c.DirtyMin) { c.DirtyMin = idx; }
		if (idx > c.DirtyMax) { c.DirtyMax = idx; }
	}

	/// <summary>Bytes uploaded by the last <see cref="Flush"/>, for UNO_WEBGPU_STATS.</summary>
	public long LastFlushBytes;

	/// <summary>One queue write per dirty chunk range - call before any submit whose commands read clips.</summary>
	public void Flush()
	{
		LastFlushBytes = 0;
		foreach (var c in _chunks)
		{
			if (c.DirtyMax < 0) { continue; }
			for (int i = c.DirtyMin; i <= c.DirtyMax; i++)
			{
				if (!c.Dirty[i]) { continue; }
				int end = i;
				while (end <= c.DirtyMax && c.Dirty[end]) { c.Dirty[end] = false; end++; }
				int lo = i * SlotFloats, len = (end - i) * SlotFloats;
				LastFlushBytes += len * sizeof(float);
				Api.QueueWriteBuffer(_d.Q, c.Buf, (nuint)(lo * sizeof(float)), c.Shadow + lo, (nuint)(len * sizeof(float)));
				i = end;
			}
			Array.Clear(c.Dirty, c.DirtyMin, c.DirtyMax + 1 - c.DirtyMin);
			c.DirtyMin = int.MaxValue;
			c.DirtyMax = -1;
		}
	}

	public void Dispose()
	{
		foreach (var c in _chunks)
		{
			if (c.Buf != null) { Api.BufferRelease(c.Buf); }
			NativeMemory.Free(c.Shadow);
		}
		_chunks.Clear();
	}
}
