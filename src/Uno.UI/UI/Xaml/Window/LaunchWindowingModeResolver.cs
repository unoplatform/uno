#nullable enable

using Windows.UI.ViewManagement;

namespace Uno.UI.Xaml.Core;

internal enum LaunchWindowingDecision
{
	/// <summary>Not the main window: the launch mode does not apply.</summary>
	NotMainWindow,
	/// <summary>The launch mode was already applied once.</summary>
	AlreadyApplied,
	/// <summary>The app chose its own presenter, which is kept.</summary>
	CustomPresenter,
	/// <summary>Nothing to change (Auto, or an unhandled mode).</summary>
	Keep,
	FullScreen,
	Maximize,
	/// <summary>Requested but not supported by the host.</summary>
	CompactOverlayUnsupported,
}

internal static class LaunchWindowingModeResolver
{
	public static LaunchWindowingDecision Resolve(ApplicationViewWindowingMode mode, bool isMainWindow, bool alreadyApplied, bool hasOverlappedPresenter)
	{
		if (!isMainWindow)
		{
			return LaunchWindowingDecision.NotMainWindow;
		}

		if (alreadyApplied)
		{
			return LaunchWindowingDecision.AlreadyApplied;
		}

		if (!hasOverlappedPresenter)
		{
			return LaunchWindowingDecision.CustomPresenter;
		}

		return mode switch
		{
			ApplicationViewWindowingMode.FullScreen => LaunchWindowingDecision.FullScreen,
			ApplicationViewWindowingMode.Maximized => LaunchWindowingDecision.Maximize,
			ApplicationViewWindowingMode.CompactOverlay => LaunchWindowingDecision.CompactOverlayUnsupported,
			_ => LaunchWindowingDecision.Keep,
		};
	}
}
