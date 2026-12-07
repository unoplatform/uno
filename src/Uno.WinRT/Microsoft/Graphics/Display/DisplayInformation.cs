#if __SKIA__
// The generated stub in Graphics/Generated/... is compiled out for __SKIA__; this partial is the Skia implementation.
#nullable enable
using System;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace Microsoft.Graphics.Display;

/// <summary>
/// Advanced-color information for a window on a Skia desktop head.
/// </summary>
/// <remarks>
/// Uno's Skia backend has no per-window color profile: the compositor owns HDR, and the toolkit never receives a
/// consultation point. Everything here therefore reports standard dynamic range with sRGB primaries and an 80 nit
/// SDR white level, which is what an unmanaged compositor surface looks like to an application. HDR passthrough on
/// Linux is the compositor's decision (see docs/linux-port/requirements.md), so reporting "HDR unavailable" is the
/// truthful answer rather than a placeholder — a caller that wants HDR must not claim it on this backend.
/// </remarks>
public partial class DisplayInformation : IDisposable
{
	private static readonly DisplayAdvancedColorInfo _sdrInfo = new();

	private DisplayInformation()
	{
	}


	/// <summary>Raised when the advanced-color state changes; there is no color management layer to report one.</summary>
	public event TypedEventHandler<DisplayInformation, object>? AdvancedColorInfoChanged
	{
		add { }
		remove { }
	}


	public DispatcherQueue DispatcherQueue => DispatcherQueue.GetForCurrentThread();


	public bool IsStereoEnabled => false;


	public static DisplayInformation CreateForWindowId(WindowId windowId) => new();


	public static DisplayInformation CreateForDisplayId(DisplayId displayId) => new();


	public DisplayAdvancedColorInfo GetAdvancedColorInfo() => _sdrInfo;


	public IRandomAccessStream GetColorProfile()
		=> throw new NotSupportedException("Microsoft.Graphics.Display.DisplayInformation.GetColorProfile is not available on the Skia desktop backend (no per-window color profile).");


	public IAsyncOperation<IRandomAccessStream> GetColorProfileAsync()
		=> throw new NotSupportedException("Microsoft.Graphics.Display.DisplayInformation.GetColorProfileAsync is not available on the Skia desktop backend (no per-window color profile).");


	public void Dispose()
	{
	}
}
#endif
