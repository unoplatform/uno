#if __SKIA__
// The generated stub in Graphics/Generated/... is compiled out for __SKIA__; this partial is the Skia implementation.
#nullable enable
using Windows.Foundation;
using Windows.UI;

namespace Microsoft.Graphics.Display;

/// <summary>
/// Advanced-color capabilities of the current window on a Skia desktop head.
/// </summary>
/// <remarks>
/// There is no color management in front of the Skia swapchain: the compositor decides HDR and never hands the
/// toolkit a consultation point. This type therefore describes a plain sRGB surface: standard dynamic range, sRGB
/// primaries, an 80 nit SDR white level, no HDR metadata. Callers that ask for HDR get "not available", which is the
/// truthful answer for this backend rather than a placeholder, and it keeps them out of an HDR path that would
/// render wrong. Linux HDR passthrough is the compositor's responsibility (docs/linux-port/requirements.md).
/// </remarks>
public partial class DisplayAdvancedColorInfo
{
	private static readonly Point _redPrimary = new(0.640, 0.330);
	private static readonly Point _greenPrimary = new(0.300, 0.600);
	private static readonly Point _bluePrimary = new(0.150, 0.060);
	private static readonly Point _whitePoint = new(0.3127, 0.3290);

	internal DisplayAdvancedColorInfo()
	{
	}


	public Point BluePrimary => _bluePrimary;


	public DisplayAdvancedColorKind CurrentAdvancedColorKind => DisplayAdvancedColorKind.StandardDynamicRange;


	public Point GreenPrimary => _greenPrimary;


	/// <summary>An SDR surface has no peak luminance beyond its white level.</summary>
	public double MaxAverageFullFrameLuminanceInNits => SdrWhiteLevelInNits;


	public double MaxLuminanceInNits => SdrWhiteLevelInNits;


	public double MinLuminanceInNits => 0d;


	public Point RedPrimary => _redPrimary;


	/// <summary>The reference white of SDR video, 80 nits, as defined by ITU-R BT.2408.</summary>
	public double SdrWhiteLevelInNits => 80d;


	public Point WhitePoint => _whitePoint;


	public bool IsHdrMetadataFormatCurrentlySupported(DisplayHdrMetadataFormat format) => false;


	public bool IsAdvancedColorKindAvailable(DisplayAdvancedColorKind kind)
	{
		// Only SDR is available: the window surface carries 8 bits per channel and the compositor owns tone mapping.
		return kind is DisplayAdvancedColorKind.StandardDynamicRange;
	}
}
#endif
