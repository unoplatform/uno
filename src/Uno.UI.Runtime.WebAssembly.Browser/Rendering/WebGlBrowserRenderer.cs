using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using Uno.Foundation.Logging;
using Uno.UI.Composition.Drawing;
using Uno.UI.Runtime.WebAssembly.Browser.Graphics;

namespace Uno.UI.Runtime;

// Makes the emscripten WebGL context current and hands the backend a neutral IGLRenderTarget (the canvas
// default framebuffer, whose drawing buffer is preserved across frames).
internal partial class WebGlBrowserRenderer : IBrowserRenderer
{
	private record struct JsInfo(JSObject NativeInstance, int Stencil, int Depth);

	private readonly JsInfo _jsInfo;

	private WebGlBrowserRenderer(JsInfo jsInfo)
	{
		_jsInfo = jsInfo;
	}

	public static bool TryCreate([NotNullWhen(true)] out WebGlBrowserRenderer? renderer)
	{
		var jsObject = NativeMethods.TryCreateInstance(WebAssemblyWindowWrapper.Instance.CanvasId);

		if (jsObject.GetPropertyAsBoolean("success"))
		{
			var jsInfo = new JsInfo(
				NativeInstance: jsObject.GetPropertyAsJSObject("instance")!,
				Stencil: jsObject.GetPropertyAsInt32("stencil"),
				Depth: jsObject.GetPropertyAsInt32("depth")
			);

			NativeMethods.uno_gl_fix_strided_uploads(jsObject.GetPropertyAsInt32("glCtxHandle"));

			renderer = new WebGlBrowserRenderer(jsInfo);
			typeof(WebGlBrowserRenderer).LogInfo()?.Info($"WebGL context created successfully: {jsInfo}");
			return true;
		}
		else
		{
			typeof(WebGlBrowserRenderer).LogError()?.Error($"Failed to create WebGL context: {jsObject.GetPropertyAsString("error")}");
			renderer = null;
			return false;
		}
	}

	public void MakeCurrent() => NativeMethods.MakeCurrent(_jsInfo.NativeInstance);

	/// <summary>False when the canvas lost the previous frame (resized or context lost), so it must repaint whole.</summary>
	public bool IsContentPreserved() => NativeMethods.IsContentPreserved(_jsInfo.NativeInstance);

	// Single-sampled: the canvas is created without MSAA, which Skia's coverage AA does not need.
	public IRenderTarget Resize(int width, int height)
		=> new WebGlRenderTarget(0, 0, _jsInfo.Stencil, width, height);

	public void Flush() { }

	public bool NeedsForceResize() => false;

	internal sealed class WebGlRenderTarget(uint framebufferId, int sampleCount, int stencilBits, int width, int height) : IGLRenderTarget
	{
		public uint FramebufferId => framebufferId;
		public int SampleCount => sampleCount;
		public int StencilBits => stencilBits;
		public int Width => width;
		public int Height => height;
		public GraphicsColorFormat ColorFormat => GraphicsColorFormat.Rgba8888;
		public void Dispose() { }
	}

	private static partial class NativeMethods
	{
		[JSImport($"globalThis.Uno.UI.Runtime.{nameof(WebGlBrowserRenderer)}.tryCreateInstance")]
		internal static partial JSObject TryCreateInstance(string canvasId);

		[JSImport($"globalThis.Uno.UI.Runtime.{nameof(WebGlBrowserRenderer)}.makeCurrent")]
		internal static partial void MakeCurrent(JSObject nativeInstance);

		[DllImport("uno_gl_shim", CallingConvention = CallingConvention.Cdecl)]
		internal static extern void uno_gl_fix_strided_uploads(int handle);

		[JSImport($"globalThis.Uno.UI.Runtime.{nameof(WebGlBrowserRenderer)}.isContentPreserved")]
		internal static partial bool IsContentPreserved(JSObject nativeInstance);
	}
}
