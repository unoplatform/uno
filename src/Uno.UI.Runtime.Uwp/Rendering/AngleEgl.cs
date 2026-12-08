#nullable enable

using System;
using System.Runtime.InteropServices;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// The slice of ANGLE's EGL (libEGL.dll, from SkiaSharp.NativeAssets.WinUI) the GPU renderer needs: a display over
/// our own D3D11 device (<c>EGL_ANGLE_device_creation_d3d11</c>) and pbuffers over D3D11 textures
/// (<c>EGL_ANGLE_d3d_texture_client_buffer</c>).
/// </summary>
internal static unsafe class AngleEgl
{
	public const int EGL_NONE = 0x3038;
	public const int EGL_TRUE = 1;
	public const int EGL_ALPHA_SIZE = 0x3021;
	public const int EGL_BLUE_SIZE = 0x3022;
	public const int EGL_GREEN_SIZE = 0x3023;
	public const int EGL_RED_SIZE = 0x3024;
	public const int EGL_DEPTH_SIZE = 0x3025;
	public const int EGL_STENCIL_SIZE = 0x3026;
	public const int EGL_SURFACE_TYPE = 0x3033;
	public const int EGL_PBUFFER_BIT = 0x0001;
	public const int EGL_RENDERABLE_TYPE = 0x3040;
	public const int EGL_OPENGL_ES2_BIT = 0x0004;
	public const int EGL_OPENGL_ES3_BIT = 0x0040;
	public const int EGL_CONTEXT_CLIENT_VERSION = 0x3098;
	public const int EGL_WIDTH = 0x3057;
	public const int EGL_HEIGHT = 0x3056;
	public const int EGL_PLATFORM_DEVICE_EXT = 0x313F;
	public const int EGL_D3D11_DEVICE_ANGLE = 0x33A1;
	public const int EGL_D3D_TEXTURE_ANGLE = 0x33A3;

	public const int GL_RENDERER = 0x1F01;
	public const int GL_VERSION = 0x1F02;

	private static nint _library;

	public static delegate* unmanaged<int, nint, nint*, nint> CreateDeviceANGLE;
	public static delegate* unmanaged<nint, int> ReleaseDeviceANGLE;
	public static delegate* unmanaged<int, nint, int*, nint> GetPlatformDisplayEXT;
	public static delegate* unmanaged<nint, int*, int*, int> Initialize;
	public static delegate* unmanaged<nint, int> Terminate;
	public static delegate* unmanaged<nint, int*, nint*, int, int*, int> ChooseConfig;
	public static delegate* unmanaged<nint, nint, nint, int*, nint> CreateContext;
	public static delegate* unmanaged<nint, nint, int> DestroyContext;
	public static delegate* unmanaged<nint, int, nint, nint, int*, nint> CreatePbufferFromClientBuffer;
	public static delegate* unmanaged<nint, nint, int> DestroySurface;
	public static delegate* unmanaged<nint, nint, nint, nint, int> MakeCurrent;
	public static delegate* unmanaged<int> GetError;
	public static delegate* unmanaged<byte*, nint> GetProcAddressNative;
	public static delegate* unmanaged<void> GlFlush;
	public static delegate* unmanaged<int, byte*> GlGetString;

	/// <summary>Loads libEGL.dll (which loads libGLESv2.dll) from the app directory; false when it isn't there.</summary>
	public static bool TryLoad(out string? error)
	{
		error = null;
		if (_library != 0)
		{
			return true;
		}

		nint library;
		try
		{
			// libEGL loads libGLESv2 by name, which resolves from the same (app) directory.
			library = NativeLibrary.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "libEGL.dll"));
		}
		catch (Exception e)
		{
			error = $"libEGL.dll could not be loaded ({e.Message})";
			return false;
		}

		try
		{
			CreateDeviceANGLE = (delegate* unmanaged<int, nint, nint*, nint>)NativeLibrary.GetExport(library, "eglCreateDeviceANGLE");
			ReleaseDeviceANGLE = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "eglReleaseDeviceANGLE");
			GetPlatformDisplayEXT = (delegate* unmanaged<int, nint, int*, nint>)NativeLibrary.GetExport(library, "eglGetPlatformDisplayEXT");
			Initialize = (delegate* unmanaged<nint, int*, int*, int>)NativeLibrary.GetExport(library, "eglInitialize");
			Terminate = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "eglTerminate");
			ChooseConfig = (delegate* unmanaged<nint, int*, nint*, int, int*, int>)NativeLibrary.GetExport(library, "eglChooseConfig");
			CreateContext = (delegate* unmanaged<nint, nint, nint, int*, nint>)NativeLibrary.GetExport(library, "eglCreateContext");
			DestroyContext = (delegate* unmanaged<nint, nint, int>)NativeLibrary.GetExport(library, "eglDestroyContext");
			CreatePbufferFromClientBuffer = (delegate* unmanaged<nint, int, nint, nint, int*, nint>)NativeLibrary.GetExport(library, "eglCreatePbufferFromClientBuffer");
			DestroySurface = (delegate* unmanaged<nint, nint, int>)NativeLibrary.GetExport(library, "eglDestroySurface");
			MakeCurrent = (delegate* unmanaged<nint, nint, nint, nint, int>)NativeLibrary.GetExport(library, "eglMakeCurrent");
			GetError = (delegate* unmanaged<int>)NativeLibrary.GetExport(library, "eglGetError");
			GetProcAddressNative = (delegate* unmanaged<byte*, nint>)NativeLibrary.GetExport(library, "eglGetProcAddress");
		}
		catch (EntryPointNotFoundException e)
		{
			NativeLibrary.Free(library);
			error = $"libEGL.dll lacks an export: {e.Message}";
			return false;
		}

		_library = library;
		GlFlush = (delegate* unmanaged<void>)GetProcAddress("glFlush");
		GlGetString = (delegate* unmanaged<int, byte*>)GetProcAddress("glGetString");
		return true;
	}

	public static nint GetProcAddress(string name)
	{
		var length = System.Text.Encoding.ASCII.GetByteCount(name);
		var bytes = stackalloc byte[length + 1];
		System.Text.Encoding.ASCII.GetBytes(name, new Span<byte>(bytes, length));
		bytes[length] = 0;
		return GetProcAddressNative(bytes);
	}

	public static string ErrorText() => $"0x{GetError():X4}";

	public static string? GlString(int name) => GlGetString is null ? null : Marshal.PtrToStringAnsi((nint)GlGetString(name));
}
