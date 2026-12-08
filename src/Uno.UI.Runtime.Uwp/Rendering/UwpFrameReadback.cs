#nullable enable

using System;
using System.Runtime.InteropServices;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi.Common;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// Reads presented frames back for <see cref="UwpFrameRecorder"/> without stalling the render thread: each frame
/// is copied into a ring of staging textures and mapped once the GPU is done with it, a frame or two later.
/// </summary>
/// <remarks>Render thread only.</remarks>
internal sealed unsafe class UwpFrameReadback : IDisposable
{
	private const int RingSize = 4;
	private const int DXGI_ERROR_WAS_STILL_DRAWING = unchecked((int)0x887A000A);

	private readonly ID3D11Device* _device;
	private readonly ID3D11DeviceContext* _context;
	private readonly Slot[] _slots = new Slot[RingSize];
	private int _next;

	public UwpFrameReadback(ID3D11Device* device, ID3D11DeviceContext* context)
	{
		_device = device;
		_context = context;
	}

	public bool HasPending
	{
		get
		{
			foreach (var slot in _slots)
			{
				if (slot.Pending)
				{
					return true;
				}
			}

			return false;
		}
	}

	/// <summary>Queues a copy of <paramref name="source"/> (BGRA8888), presented at <paramref name="timeMs"/>.</summary>
	public void Copy(ID3D11Texture2D* source, uint width, uint height, double timeMs)
	{
		Harvest(wait: false, force: false);

		ref var slot = ref _slots[_next];
		if (slot.Pending)
		{
			// The ring is full: the oldest frame has to come out first.
			Harvest(wait: true, force: false);
		}

		if (slot.Texture is null || slot.Width != width || slot.Height != height)
		{
			if (slot.Texture is not null)
			{
				slot.Texture->Release();
				slot.Texture = null;
			}

			D3D11_TEXTURE2D_DESC desc = new()
			{
				Width = width,
				Height = height,
				MipLevels = 1,
				ArraySize = 1,
				Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
				SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
				Usage = D3D11_USAGE.D3D11_USAGE_STAGING,
				CPUAccessFlags = D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ,
			};

			ID3D11Texture2D* texture;
			_device->CreateTexture2D(&desc, null, &texture);
			slot.Texture = texture;
			slot.Width = width;
			slot.Height = height;
		}

		_context->CopyResource((ID3D11Resource*)slot.Texture, (ID3D11Resource*)source);
		slot.TimeMs = timeMs;
		slot.Pending = true;
		_next = (_next + 1) % RingSize;
	}

	/// <summary>
	/// Hands the frames the GPU has finished to the recorder, oldest first; all of them when <paramref name="wait"/>.
	/// <paramref name="force"/> keeps frames the recorder's fps cap would skip (the idle flush).
	/// </summary>
	public void Harvest(bool wait, bool force)
	{
		for (var i = 0; i < RingSize; i++)
		{
			ref var slot = ref _slots[(_next + i) % RingSize];
			if (!slot.Pending)
			{
				continue;
			}

			if (UwpFrameRecorder.Current is not { } recorder || !recorder.ShouldKeep(slot.TimeMs, force))
			{
				// The newest frame may turn out to be the last one before the window goes idle, so it waits.
				if (!wait && IsNewest(slot.TimeMs))
				{
					return;
				}

				slot.Pending = false;
				continue;
			}

			D3D11_MAPPED_SUBRESOURCE mapped;
			try
			{
				_context->Map((ID3D11Resource*)slot.Texture, 0, D3D11_MAP.D3D11_MAP_READ, wait ? 0u : (uint)D3D11_MAP_FLAG.D3D11_MAP_FLAG_DO_NOT_WAIT, &mapped);
			}
			catch (COMException e) when (e.HResult == DXGI_ERROR_WAS_STILL_DRAWING)
			{
				// Newer frames can't be ready either.
				return;
			}
			catch (COMException)
			{
				slot.Pending = false;
				continue;
			}

			slot.Pending = false;
			try
			{
				recorder.OnFrame((nint)mapped.pData, (int)mapped.RowPitch, (int)slot.Width, (int)slot.Height, slot.TimeMs);
			}
			finally
			{
				_context->Unmap((ID3D11Resource*)slot.Texture, 0);
			}
		}
	}

	private bool IsNewest(double timeMs)
	{
		foreach (var slot in _slots)
		{
			if (slot.Pending && slot.TimeMs > timeMs)
			{
				return false;
			}
		}

		return true;
	}

	public void Dispose()
	{
		for (var i = 0; i < RingSize; i++)
		{
			if (_slots[i].Texture is not null)
			{
				_slots[i].Texture->Release();
				_slots[i].Texture = null;
			}
		}
	}

	private struct Slot
	{
		public ID3D11Texture2D* Texture;
		public uint Width;
		public uint Height;
		public double TimeMs;
		public bool Pending;
	}
}
