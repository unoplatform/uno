#nullable enable

using System;
using Uno.Helpers.Theming;

namespace Uno.UI.Runtime.Uwp.Extensions;

internal sealed class UwpSystemThemeHelperExtension : ISystemThemeHelperExtension
{
	private readonly IUwpCoreWindowAdapter _adapter;

	public UwpSystemThemeHelperExtension(IUwpCoreWindowAdapter adapter)
	{
		_adapter = adapter;
		_adapter.ThemeChanged += (_, _) =>
		{
			SystemThemeChanged?.Invoke(this, EventArgs.Empty);
			HighContrastChanged?.Invoke(this, EventArgs.Empty);
		};
	}

	public event EventHandler? SystemThemeChanged;

	public event EventHandler? HighContrastChanged;

	public SystemTheme GetSystemTheme() => _adapter.IsDarkTheme ? SystemTheme.Dark : SystemTheme.Light;

	public bool IsHighContrastEnabled() => _adapter.IsHighContrast;
}
