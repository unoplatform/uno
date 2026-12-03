#nullable enable

using System;
using Windows.Graphics.Display;

namespace Uno.UI.Runtime.Uwp.UI;

internal sealed partial class UwpWindowWrapper : IDisplayInformationExtension
{
	private DisplayInformation? _displayInformation;

	internal void SetDisplayInformation(DisplayInformation displayInformation)
	{
		if (_displayInformation is not null)
		{
			throw new InvalidOperationException("DisplayInformation has already been set.");
		}

		_displayInformation = displayInformation;
	}

	DisplayOrientations IDisplayInformationExtension.CurrentOrientation => (DisplayOrientations)_adapter.CurrentOrientation;

	uint IDisplayInformationExtension.ScreenWidthInRawPixels => _adapter.ScreenWidthInRawPixels;

	uint IDisplayInformationExtension.ScreenHeightInRawPixels => _adapter.ScreenHeightInRawPixels;

	float IDisplayInformationExtension.LogicalDpi => (float)(_metrics.RasterizationScale * DisplayInformation.BaseDpi);

	double IDisplayInformationExtension.RawPixelsPerViewPixel => _metrics.RasterizationScale;

	ResolutionScale IDisplayInformationExtension.ResolutionScale => (ResolutionScale)SnapScalePercent(_metrics.RasterizationScale);

	double? IDisplayInformationExtension.DiagonalSizeInInches => _adapter.DiagonalSizeInInches;

	// ResolutionScale is a discrete enum; pick the largest step not above the scale.
	private static int SnapScalePercent(double scale)
		=> scale switch
		{
			>= 5.00 => 500,
			>= 4.50 => 450,
			>= 4.00 => 400,
			>= 3.50 => 350,
			>= 3.00 => 300,
			>= 2.50 => 250,
			>= 2.25 => 225,
			>= 2.00 => 200,
			>= 1.80 => 180,
			>= 1.75 => 175,
			>= 1.60 => 160,
			>= 1.50 => 150,
			>= 1.40 => 140,
			>= 1.25 => 125,
			>= 1.20 => 120,
			_ => 100,
		};
}
