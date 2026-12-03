#nullable enable

using System;
using Windows.Graphics.Display;

namespace Uno.UI.Runtime.Uwp.Interop;

internal sealed partial class UwpCoreWindowAdapter
{
	private DisplayInformation? _display;

	public double RawPixelsPerViewPixel { get; private set; } = 1.0;

	public float LogicalDpi { get; private set; } = 96f;

	public int ResolutionScale { get; private set; } = 100;

	public uint ScreenWidthInRawPixels { get; private set; }

	public uint ScreenHeightInRawPixels { get; private set; }

	public double? DiagonalSizeInInches { get; private set; }

	public int CurrentOrientation { get; private set; } = 1;

	public event EventHandler? DpiChanged;

	private void RefreshDisplay()
	{
		_display ??= DisplayInformation.GetForCurrentView();

		RawPixelsPerViewPixel = _display.RawPixelsPerViewPixel;
		LogicalDpi = _display.LogicalDpi;
		ResolutionScale = (int)_display.ResolutionScale;
		ScreenWidthInRawPixels = _display.ScreenWidthInRawPixels;
		ScreenHeightInRawPixels = _display.ScreenHeightInRawPixels;
		DiagonalSizeInInches = _display.DiagonalSizeInInches;
		CurrentOrientation = (int)_display.CurrentOrientation;
	}

	private void SubscribeDisplay()
	{
		_display!.DpiChanged += OnDisplayChanged;
		_display.OrientationChanged += OnDisplayChanged;
	}

	private void UnsubscribeDisplay()
	{
		_display!.DpiChanged -= OnDisplayChanged;
		_display.OrientationChanged -= OnDisplayChanged;
	}

	private void OnDisplayChanged(DisplayInformation sender, object args)
	{
		RefreshDisplay();
		DpiChanged?.Invoke(this, EventArgs.Empty);
	}
}
