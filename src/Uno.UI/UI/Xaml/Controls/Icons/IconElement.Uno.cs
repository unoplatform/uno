#nullable enable

namespace Microsoft.UI.Xaml.Controls;

partial class IconElement
{
	public IconElement()
	{
		// Lets theme resources set before the icon enters the tree re-resolve if the theme changed meanwhile.
		UpdateLastUsedTheme();
	}

	// Uno's replacement for the IconElement_Foreground cases of the WinUI OnPropertyChanged overrides.
	// Reads Foreground directly so a theme change can re-apply it (see OnThemeChanged).
	private protected virtual void OnForegroundChanged() { }

	// An icon without its own Foreground uses the default text brush, which a theme change replaces
	// without a change notification, so OnForegroundChanged never runs and the inner element keeps
	// the old color. Re-copy Foreground here, the way TextBlock handles the same case.
	void IThemeChangeAware.OnThemeChanged() => OnForegroundChanged();

	internal override void UpdateThemeBindings(Data.ResourceUpdateReason updateReason)
	{
		base.UpdateThemeBindings(updateReason);

		UpdateLastUsedTheme();
	}

	internal override bool CanHaveChildren() => true;
}
