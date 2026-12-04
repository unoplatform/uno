#nullable enable

using System;
using Uno.Foundation;

namespace Uno.UI.Helpers;

/// <summary>
/// Provides information about WebAssembly threading support.
/// </summary>
public static class WebAssemblyThreadingHelper
{
	/// <summary>
	/// Gets a value indicating whether the application runs in the browser with WebAssembly threading enabled.
	/// </summary>
	/// <remarks>Always <c>false</c> on targets other than WebAssembly.</remarks>
	public static bool IsThreadingEnabled
		=> OperatingSystem.IsBrowser() && WebAssemblyThreading.IsThreadingEnabled;
}
