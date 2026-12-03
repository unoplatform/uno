#nullable enable

using Windows.Graphics.Display;

namespace Uno.UI.Runtime.Uwp.UI;

internal sealed partial class UwpWindowWrapper : IDisplayInformationExtension
{
	// TODO (P2): raise the DisplayInformation change notifications on _adapter.DpiChanged.

	DisplayOrientations IDisplayInformationExtension.CurrentOrientation => (DisplayOrientations)_adapter.CurrentOrientation;

	uint IDisplayInformationExtension.ScreenWidthInRawPixels => _adapter.ScreenWidthInRawPixels;

	uint IDisplayInformationExtension.ScreenHeightInRawPixels => _adapter.ScreenHeightInRawPixels;

	float IDisplayInformationExtension.LogicalDpi => (float)(_metrics.RasterizationScale * DisplayInformation.BaseDpi);

	double IDisplayInformationExtension.RawPixelsPerViewPixel => _metrics.RasterizationScale;

	ResolutionScale IDisplayInformationExtension.ResolutionScale => (ResolutionScale)(int)(_metrics.RasterizationScale * 100);

	double? IDisplayInformationExtension.DiagonalSizeInInches => _adapter.DiagonalSizeInInches;
}
