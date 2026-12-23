#nullable enable

namespace Microsoft.UI;

public partial class Win32Interop
{
	/// <summary>
	/// Gets the WindowId that corresponds to the specified window handle, if the provided handle is valid.
	/// </summary>
	/// <param name="hwnd">The handle of the window, as returned by WindowNative.GetWindowHandle.</param>
	/// <returns>The WindowId that corresponds to the specified handle.</returns>
	public static WindowId GetWindowIdFromWindow(nint hwnd) => new((ulong)hwnd);

	/// <summary>
	/// Gets the window handle that corresponds to the specified WindowId, if the provided WindowId is valid.
	/// </summary>
	/// <param name="windowId">The identifier of the window.</param>
	/// <returns>The handle that WindowNative.GetWindowHandle returns for the same window.</returns>
	public static nint GetWindowFromWindowId(WindowId windowId) => (nint)windowId.Value;
}
