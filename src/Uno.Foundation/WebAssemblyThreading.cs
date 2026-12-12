using System;
using System.Runtime.InteropServices.JavaScript;

namespace Uno.Foundation;

internal static partial class WebAssemblyThreading
{
	static WebAssemblyThreading()
	{
		if (OperatingSystem.IsBrowser())
		{
			IsThreadingEnabled = NativeMethods.IsThreadingEnabled();
			WindowObject = NativeMethods.GetWindowObject();
		}
	}

	public static bool IsThreadingEnabled { get; }

	/// <summary>
	/// Passing the Window object as an argument to a JSImport routes the call to the Main browser thread.
	/// This is not normally necessary on the deputy thread as it has no JSProxyContext.
	/// Use this for JSImports calls inside JSWebWorker.
	/// See: JSProxyContext.SealJSImportCapturing().
	/// </summary>
	public static JSObject WindowObject { get; }

	internal static partial class NativeMethods
	{
		[JSImport("globalThis.Uno.UI.Runtime.WebAssemblyThreading.isThreadingEnabled")]
		internal static partial bool IsThreadingEnabled();

		[JSImport("globalThis.Uno.UI.Runtime.WebAssemblyThreading.getWindowObject")]
		internal static partial JSObject GetWindowObject();
	}
}
