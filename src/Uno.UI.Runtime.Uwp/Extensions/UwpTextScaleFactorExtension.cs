#nullable enable

using System;
using Windows.UI.ViewManagement;

namespace Uno.UI.Runtime.Uwp.Extensions;

internal sealed class UwpTextScaleFactorExtension : ITextScaleFactorExtension
{
	private readonly IUwpCoreWindowAdapter _adapter;

	public UwpTextScaleFactorExtension(IUwpCoreWindowAdapter adapter)
	{
		_adapter = adapter;
		_adapter.ThemeChanged += (_, _) => TextScaleFactorChanged?.Invoke(this, EventArgs.Empty);
	}

	public event EventHandler? TextScaleFactorChanged;

	public double GetTextScaleFactor() => _adapter.TextScaleFactor;
}
