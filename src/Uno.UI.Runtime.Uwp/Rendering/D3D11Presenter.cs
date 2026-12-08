#nullable enable

using System;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.Graphics.Dxgi.Common;
using IUnknown = Windows.Win32.System.Com.IUnknown;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// A D3D11 device and a <c>FLIP_SEQUENTIAL</c> swap chain for the <c>CoreWindow</c>. Each frame reaches the back
/// buffer either from a CPU buffer (<c>UpdateSubresource</c>) or from a GPU texture on this device
/// (<c>CopyResource</c>), then <c>Present(1, 0)</c> paces the render thread.
/// </summary>
/// <remarks>Not thread-safe: use it from one thread at a time (the render thread).</remarks>
internal sealed unsafe class D3D11Presenter : IDisposable
{
	private const uint BufferCount = 2;
	private const DXGI_FORMAT Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM;

	private static readonly HRESULT DXGI_ERROR_DEVICE_REMOVED = (HRESULT)unchecked((int)0x887A0005);
	private static readonly HRESULT DXGI_ERROR_DEVICE_RESET = (HRESULT)unchecked((int)0x887A0007);
	private static readonly HRESULT DXGI_STATUS_OCCLUDED = (HRESULT)0x087A0001;

	private readonly nint _coreWindowUnknown;

	private ID3D11Device* _device;
	private ID3D11DeviceContext* _context;
	private IDXGISwapChain1* _swapChain;
	private uint _width;
	private uint _height;
	private ID3D11Texture2D* _captureTexture;

	/// <summary>Creates the device and the swap chain, so a caller can create both on whichever thread works.</summary>
	public D3D11Presenter(nint coreWindowUnknown, uint width, uint height)
	{
		if (coreWindowUnknown == 0)
		{
			throw new ArgumentException("The CoreWindow pointer is null.", nameof(coreWindowUnknown));
		}

		_coreWindowUnknown = coreWindowUnknown;
		CreateDevice();

		try
		{
			_width = Math.Max(1, width);
			_height = Math.Max(1, height);
			CreateSwapChain(_width, _height);
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	public D3D_FEATURE_LEVEL FeatureLevel { get; private set; }

	public bool IsWarp { get; private set; }

	public uint Width => _width;

	public uint Height => _height;

	/// <summary>The device, for a GPU renderer that draws into textures it creates on it.</summary>
	public ID3D11Device* Device => _device;

	/// <summary>
	/// Uploads a BGRA8888 premultiplied buffer of <paramref name="width"/> x <paramref name="height"/> pixels and
	/// presents it, waiting for the next vertical blank. The swap chain follows the buffer size.
	/// </summary>
	public UwpPresentResult Present(nint pixels, int rowBytes, uint width, uint height)
		=> Present(width, height, backBuffer => _context->UpdateSubresource((ID3D11Resource*)backBuffer, 0, (D3D11_BOX*)null, (void*)pixels, (uint)rowBytes, 0));

	/// <summary>
	/// Copies a BGRA8888 texture created by <see cref="CreateRenderTexture"/> to the back buffer and presents it,
	/// waiting for the next vertical blank. The swap chain follows the texture size.
	/// </summary>
	public UwpPresentResult Present(ID3D11Texture2D* texture, uint width, uint height)
		=> Present(width, height, backBuffer => _context->CopyResource((ID3D11Resource*)backBuffer, (ID3D11Resource*)texture));

	/// <summary>A BGRA8888 texture a GPU renderer can draw into and <see cref="Present(ID3D11Texture2D*, uint, uint)"/> can show.</summary>
	public ID3D11Texture2D* CreateRenderTexture(uint width, uint height)
	{
		ObjectDisposedException.ThrowIf(_device is null, this);

		D3D11_TEXTURE2D_DESC desc = new()
		{
			Width = Math.Max(1, width),
			Height = Math.Max(1, height),
			MipLevels = 1,
			ArraySize = 1,
			Format = Format,
			SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
			Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
			BindFlags = D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET | D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE,
		};

		ID3D11Texture2D* texture;
		_device->CreateTexture2D(&desc, null, &texture);
		return texture;
	}

	private delegate void CopyToBackBuffer(ID3D11Texture2D* backBuffer);

	private UwpPresentResult Present(uint width, uint height, CopyToBackBuffer copy)
	{
		ObjectDisposedException.ThrowIf(_device is null, this);

		if (ResizeSwapChain(width, height) is { } failure)
		{
			return failure;
		}

		ID3D11Texture2D* backBuffer;
		var iid = ID3D11Texture2D.IID_Guid;
		try
		{
			_swapChain->GetBuffer(0, &iid, (void**)&backBuffer);
		}
		catch (COMException e)
		{
			return ToResult((HRESULT)e.HResult);
		}

		copy(backBuffer);

		// The flip model discards the back buffer on present, so a recorded frame is copied out before it.
		var recorder = UwpFrameRecorder.Current is { WantsFrame: true } r && EnsureCaptureTexture() ? r : null;
		if (recorder is not null)
		{
			_context->CopyResource((ID3D11Resource*)_captureTexture, (ID3D11Resource*)backBuffer);
		}

		backBuffer->Release();

		var result = ToResult(_swapChain->Present(1, 0));
		if (recorder is not null)
		{
			Capture(recorder);
		}

		return result;
	}

	private bool EnsureCaptureTexture()
	{
		if (_captureTexture is not null)
		{
			D3D11_TEXTURE2D_DESC current;
			_captureTexture->GetDesc(&current);
			if (current.Width == _width && current.Height == _height)
			{
				return true;
			}

			_captureTexture->Release();
			_captureTexture = null;
		}

		D3D11_TEXTURE2D_DESC desc = new()
		{
			Width = _width,
			Height = _height,
			MipLevels = 1,
			ArraySize = 1,
			Format = Format,
			SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
			Usage = D3D11_USAGE.D3D11_USAGE_STAGING,
			CPUAccessFlags = D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ,
		};

		try
		{
			ID3D11Texture2D* texture;
			_device->CreateTexture2D(&desc, null, &texture);
			_captureTexture = texture;
			return true;
		}
		catch (COMException)
		{
			return false;
		}
	}

	private void Capture(UwpFrameRecorder recorder)
	{
		D3D11_MAPPED_SUBRESOURCE mapped;
		try
		{
			_context->Map((ID3D11Resource*)_captureTexture, 0, D3D11_MAP.D3D11_MAP_READ, 0, &mapped);
		}
		catch (COMException)
		{
			return;
		}

		try
		{
			recorder.OnFrame((nint)mapped.pData, (int)mapped.RowPitch, (int)_width, (int)_height);
		}
		finally
		{
			_context->Unmap((ID3D11Resource*)_captureTexture, 0);
		}
	}

	private void CreateDevice()
	{
		var levels = stackalloc D3D_FEATURE_LEVEL[]
		{
			D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_1,
			D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_0,
			D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_10_1,
			// Documented for Xbox One UWP apps.
			D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_10_0,
		};

		HRESULT hr = default;
		foreach (var driver in (ReadOnlySpan<D3D_DRIVER_TYPE>)[D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP])
		{
			ID3D11Device* device;
			ID3D11DeviceContext* context;
			D3D_FEATURE_LEVEL featureLevel;
			hr = PInvoke.D3D11CreateDevice(
				null,
				driver,
				HMODULE.Null,
				D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
				levels,
				4,
				PInvoke.D3D11_SDK_VERSION,
				&device,
				&featureLevel,
				&context);

			if (hr.Succeeded)
			{
				_device = device;
				_context = context;
				FeatureLevel = featureLevel;
				IsWarp = driver == D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP;
				return;
			}
		}

		hr.ThrowOnFailure();
	}

	private UwpPresentResult? ResizeSwapChain(uint width, uint height)
	{
		width = Math.Max(1, width);
		height = Math.Max(1, height);

		if (width == _width && height == _height)
		{
			return null;
		}

		try
		{
			_swapChain->ResizeBuffers(BufferCount, width, height, Format, 0);
		}
		catch (COMException e)
		{
			return ToResult((HRESULT)e.HResult);
		}

		_width = width;
		_height = height;
		return null;
	}

	private void CreateSwapChain(uint width, uint height)
	{
		IDXGIDevice* dxgiDevice = null;
		IDXGIAdapter* adapter = null;
		IDXGIFactory2* factory = null;

		try
		{
			var iidDevice = IDXGIDevice.IID_Guid;
			_device->QueryInterface(&iidDevice, (void**)&dxgiDevice).ThrowOnFailure();
			dxgiDevice->GetAdapter(&adapter);

			var iidFactory = IDXGIFactory2.IID_Guid;
			adapter->GetParent(&iidFactory, (void**)&factory);

			DXGI_SWAP_CHAIN_DESC1 desc = new()
			{
				Width = width,
				Height = height,
				Format = Format,
				SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
				BufferUsage = DXGI_USAGE.DXGI_USAGE_RENDER_TARGET_OUTPUT,
				BufferCount = BufferCount,
				// A back buffer smaller than the window (the 1080p cap) is stretched to fill it.
				Scaling = DXGI_SCALING.DXGI_SCALING_STRETCH,
				SwapEffect = DXGI_SWAP_EFFECT.DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL,
				AlphaMode = DXGI_ALPHA_MODE.DXGI_ALPHA_MODE_IGNORE,
			};

			IDXGISwapChain1* swapChain;
			factory->CreateSwapChainForCoreWindow(
				(IUnknown*)_device,
				(IUnknown*)_coreWindowUnknown,
				&desc,
				null,
				&swapChain);

			_swapChain = swapChain;
		}
		finally
		{
			if (factory is not null)
			{
				factory->Release();
			}

			if (adapter is not null)
			{
				adapter->Release();
			}

			if (dxgiDevice is not null)
			{
				dxgiDevice->Release();
			}
		}
	}

	private static UwpPresentResult ToResult(HRESULT hr)
	{
		if (hr == DXGI_STATUS_OCCLUDED)
		{
			return UwpPresentResult.Occluded;
		}

		if (hr == DXGI_ERROR_DEVICE_REMOVED || hr == DXGI_ERROR_DEVICE_RESET)
		{
			return UwpPresentResult.DeviceLost;
		}

		hr.ThrowOnFailure();
		return UwpPresentResult.Presented;
	}

	public void Dispose()
	{
		if (_captureTexture is not null)
		{
			_captureTexture->Release();
			_captureTexture = null;
		}

		if (_swapChain is not null)
		{
			_swapChain->Release();
			_swapChain = null;
		}

		if (_context is not null)
		{
			_context->ClearState();
			_context->Release();
			_context = null;
		}

		if (_device is not null)
		{
			_device->Release();
			_device = null;
		}
	}
}
