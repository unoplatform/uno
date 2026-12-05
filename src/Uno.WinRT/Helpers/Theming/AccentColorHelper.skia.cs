#nullable enable

using Uno.Foundation.Extensibility;

namespace Uno.Helpers.Theming;

internal static partial class AccentColorHelper
{
	private static IAccentColorExtension? _accentColorExtension;
	private static bool _extensionQueried;
	private static bool _isObservingAccentColorChanges;

	private static partial AccentColorPalette? GetPlatformAccentColorPalette() =>
		GetExtension()?.GetAccentColorPalette();

	static partial void ObserveAccentColorChanges()
	{
		// Subscribe to the platform extension exactly once, even if AccentColorChanged gains
		// multiple managed subscribers, to avoid duplicate RefreshAccentColor() calls per OS change.
		if (_isObservingAccentColorChanges)
		{
			return;
		}

		if (!_extensionQueried && !ApiExtensibility.IsRegistered<IAccentColorExtension>())
		{
			// The host hasn't registered its extension yet: don't cache the miss, a later subscription retries.
			return;
		}

		if (GetExtension() is { } extension)
		{
			extension.AccentColorChanged += OnPlatformAccentColorChanged;
			_isObservingAccentColorChanges = true;
		}
	}

	private static void OnPlatformAccentColorChanged(object? sender, System.EventArgs e) =>
		RefreshAccentColor();

	private static IAccentColorExtension? GetExtension()
	{
		// Query the extension at most once: on hosts without an IAccentColorExtension (e.g. WPF/GTK)
		// the field stays null, so without this guard every CurrentPalette access would re-run CreateInstance.
		if (!_extensionQueried)
		{
			ApiExtensibility.CreateInstance(typeof(AccentColorHelper), out _accentColorExtension);
			_extensionQueried = true;
		}

		return _accentColorExtension;
	}
}
