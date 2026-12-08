#nullable enable

using System;
using Microsoft.UI.Xaml;
using Uno.UI.Runtime.Uwp;

namespace Uno.UI.Hosting;

public sealed class UwpHostBuilder : IPlatformHostBuilder
{
	internal const string XboxDeviceFamily = "Windows.Xbox";

	// Matches UWP XAML apps on Xbox: 1920x1080 lays out as 960x540.
	internal const double XboxLayoutScale = 2.0;

	// Title-safe inset: 48x27 physical pixels at 1080p, i.e. 2.5% of each dimension.
	internal const double XboxSafeAreaFraction = 0.025;

	internal const string SoftwareRenderingFlagFileName = "uno-software-rendering";
	internal const string SoftwareRenderingEnvironmentVariable = "UNO_UWP_SOFTWARE_RENDERING";

	private double? _rasterizationScale;
	private bool _forceSoftwareRendering;
	private Thickness? _safeAreaInsets;

	internal UwpHostBuilder(IUwpCoreWindowAdapter adapter)
	{
		Adapter = adapter;
	}

	internal IUwpCoreWindowAdapter Adapter { get; }

	bool IPlatformHostBuilder.IsSupported => true;

	UnoPlatformHost IPlatformHostBuilder.Create(Func<Application> appBuilder, Type appType)
		=> new Uno.UI.Runtime.Uwp.Hosting.UwpHost(appBuilder, this);

	/// <summary>
	/// Sets the rasterization scale: physical pixels per effective pixel. Defaults to the system scale, doubled
	/// on Xbox so a 1080p screen lays out as 960x540, as UWP XAML apps do there.
	/// </summary>
	public UwpHostBuilder WithRasterizationScale(double scale)
	{
		if (!double.IsFinite(scale) || scale <= 0)
		{
			throw new ArgumentOutOfRangeException(nameof(scale), "The rasterization scale must be a finite, strictly positive value.");
		}

		_rasterizationScale = scale;
		return this;
	}

	/// <summary>
	/// Sets the insets, in effective pixels, by which the visible bounds are shrunk inside the window. Defaults to
	/// the TV title-safe area on Xbox (2.5% of each dimension) and to none elsewhere.
	/// </summary>
	public UwpHostBuilder WithSafeArea(Thickness insets)
	{
		_safeAreaInsets = insets;
		return this;
	}

	/// <summary>Uses the system visible bounds as they are, with no TV safe area.</summary>
	public UwpHostBuilder WithoutSafeArea() => WithSafeArea(default);

	/// <summary>
	/// Renders on the CPU even when the GPU (OpenGL ES over ANGLE on D3D11) is available. A
	/// <c>LocalState\uno-software-rendering</c> file or <c>UNO_UWP_SOFTWARE_RENDERING=1</c> does the same without a rebuild.
	/// </summary>
	public UwpHostBuilder ForceSoftwareRendering()
	{
		_forceSoftwareRendering = true;
		return this;
	}

	/// <summary>Why software rendering is forced, or <see langword="null"/> when the GPU may be used.</summary>
	internal string? ResolveSoftwareRenderingReason()
	{
		if (_forceSoftwareRendering)
		{
			return "forced by UwpHostBuilder.ForceSoftwareRendering()";
		}

		if (Environment.GetEnvironmentVariable(SoftwareRenderingEnvironmentVariable) == "1")
		{
			return $"forced by {SoftwareRenderingEnvironmentVariable}=1";
		}

		try
		{
			if (System.IO.File.Exists(System.IO.Path.Combine(Adapter.ApplicationDataRootPath, "LocalState", SoftwareRenderingFlagFileName)))
			{
				return $"forced by LocalState\\{SoftwareRenderingFlagFileName}";
			}
		}
		catch
		{
		}

		return null;
	}

	internal bool IsXbox => string.Equals(Adapter.DeviceFamily, XboxDeviceFamily, StringComparison.OrdinalIgnoreCase);

	internal double ResolveRasterizationScale()
		=> _rasterizationScale ?? Adapter.RawPixelsPerViewPixel * (IsXbox ? XboxLayoutScale : 1.0);

	internal Thickness ResolveSafeAreaInsets(double effectiveWidth, double effectiveHeight)
	{
		if (_safeAreaInsets is { } insets)
		{
			return insets;
		}

		if (!IsXbox)
		{
			return default;
		}

		var horizontal = effectiveWidth * XboxSafeAreaFraction;
		var vertical = effectiveHeight * XboxSafeAreaFraction;
		return new Thickness(horizontal, vertical, horizontal, vertical);
	}
}
