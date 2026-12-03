#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;
using Windows.System.Profile;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Uno.UI.Runtime.Uwp.Interop;

internal sealed partial class UwpCoreWindowAdapter
{
	private UISettings? _uiSettings;
	private AccessibilitySettings? _accessibility;
	private bool _clipboardSubscribed;

	public string DeviceFamily { get; private set; } = "Windows.Desktop";

	public string DeviceForm { get; private set; } = "";

	public string ApplicationDataRootPath { get; private set; } = "";

	public string LaunchArguments { get; private set; } = "";

	public bool IsDarkTheme { get; private set; }

	public bool IsHighContrast { get; private set; }

	public uint AccentColor { get; private set; } = 0xFF0078D7;

	public double TextScaleFactor { get; private set; } = 1.0;

	public ulong AppMemoryUsage => MemoryManager.AppMemoryUsage;

	public ulong AppMemoryUsageLimit => MemoryManager.AppMemoryUsageLimit;

	public event EventHandler? ThemeChanged;

	public event EventHandler? ClipboardContentChanged;

	public Task<bool> LaunchUriAsync(string uri)
		=> Launcher.LaunchUriAsync(new Uri(uri)).AsTask();

	public async Task<bool> LaunchFileAsync(string path)
	{
		var file = await StorageFile.GetFileFromPathAsync(path);
		return await Launcher.LaunchFileAsync(file);
	}

	public Task<string?> GetClipboardTextAsync()
	{
		TaskCompletionSource<string?> tcs = new();

		RaiseOnViewThread(async () =>
		{
			try
			{
				var content = Clipboard.GetContent();
				tcs.SetResult(content.Contains(StandardDataFormats.Text) ? await content.GetTextAsync() : null);
			}
			catch
			{
				tcs.SetResult(null);
			}
		});

		return tcs.Task;
	}

	public bool TrySetClipboardText(string? text)
	{
		try
		{
			if (text is null)
			{
				Clipboard.Clear();
			}
			else
			{
				DataPackage package = new();
				package.SetText(text);
				Clipboard.SetContent(package);
			}

			return true;
		}
		catch
		{
			return false;
		}
	}

	private void RefreshSystem()
	{
		DeviceFamily = AnalyticsInfo.VersionInfo.DeviceFamily;
		DeviceForm = AnalyticsInfo.DeviceForm;

		var localFolder = ApplicationData.Current.LocalFolder.Path;
		ApplicationDataRootPath = Path.GetDirectoryName(localFolder.TrimEnd('\\', '/')) ?? localFolder;
	}

	private void RefreshTheme()
	{
		_uiSettings ??= new UISettings();
		_accessibility ??= new AccessibilitySettings();

		var background = _uiSettings.GetColorValue(UIColorType.Background);
		IsDarkTheme = background.R == 0 && background.G == 0 && background.B == 0;
		IsHighContrast = _accessibility.HighContrast;
		AccentColor = ToArgb(_uiSettings.GetColorValue(UIColorType.Accent));
		TextScaleFactor = _uiSettings.TextScaleFactor;
	}

	private static uint ToArgb(Color c) => ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

	private void SubscribeSystem()
	{
		_uiSettings!.ColorValuesChanged += OnColorValuesChanged;
		_uiSettings.TextScaleFactorChanged += OnTextScaleFactorChanged;
		_accessibility!.HighContrastChanged += OnHighContrastChanged;

		// The clipboard is not available on every device family (e.g. some Xbox configurations).
		try
		{
			Clipboard.ContentChanged += OnClipboardContentChanged;
			_clipboardSubscribed = true;
		}
		catch
		{
		}
	}

	private void UnsubscribeSystem()
	{
		_uiSettings!.ColorValuesChanged -= OnColorValuesChanged;
		_uiSettings.TextScaleFactorChanged -= OnTextScaleFactorChanged;
		_accessibility!.HighContrastChanged -= OnHighContrastChanged;

		if (_clipboardSubscribed)
		{
			Clipboard.ContentChanged -= OnClipboardContentChanged;
		}
	}

	private void OnColorValuesChanged(UISettings sender, object args) => RaiseThemeChanged();

	private void OnTextScaleFactorChanged(UISettings sender, object args) => RaiseThemeChanged();

	private void OnHighContrastChanged(AccessibilitySettings sender, object args) => RaiseThemeChanged();

	private void RaiseThemeChanged()
		=> RaiseOnViewThread(() =>
		{
			RefreshTheme();
			ThemeChanged?.Invoke(this, EventArgs.Empty);
		});

	private void OnClipboardContentChanged(object? sender, object e)
		=> ClipboardContentChanged?.Invoke(this, EventArgs.Empty);
}
