#nullable enable

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System.Profile;
using Windows.UI.Core;
using Windows.UI.ViewManagement;

namespace UwpHostSample;

public sealed partial class MainPage : Page
{
	private readonly string _launchArguments;
	private int _count;
	private int _backCount;

	public MainPage(string launchArguments)
	{
		_launchArguments = launchArguments;
		InitializeComponent();
	}

	private void OnLoaded(object sender, RoutedEventArgs e)
	{
		// The host draws edge to edge and reports the TV safe area (or any other unsafe area) through VisibleBounds.
		ApplicationView.GetForCurrentView().VisibleBoundsChanged += (_, _) => ApplyVisibleBounds();
		XamlRoot!.Changed += (_, _) => ApplyVisibleBounds();
		ApplyVisibleBounds();

		// The gamepad B button arrives here when no control handles it.
		SystemNavigationManager.GetForCurrentView().BackRequested += (_, args) =>
		{
			args.Handled = true;
			_backCount++;
			UpdateInfo();
		};
		UpdateInfo();

		Button1.Focus(FocusState.Programmatic);
	}

	private void UpdateInfo()
		=> InfoText.Text = $"{AnalyticsInfo.VersionInfo.DeviceFamily}, arguments \"{_launchArguments}\", back requests: {_backCount}";

	private void ApplyVisibleBounds()
	{
		if (XamlRoot is not { } xamlRoot)
		{
			return;
		}

		var size = xamlRoot.Size;
		var visible = ApplicationView.GetForCurrentView().VisibleBounds;
		Root.Margin = new Thickness(
			visible.Left,
			visible.Top,
			size.Width - visible.Right,
			size.Height - visible.Bottom);

		MetricsText.Text = $"{size.Width:0.#} x {size.Height:0.#} at {xamlRoot.RasterizationScale:0.##}x, " +
			$"visible {visible.Left:0.#},{visible.Top:0.#} {visible.Width:0.#} x {visible.Height:0.#}";
	}

	private void OnButtonClick(object sender, RoutedEventArgs e)
	{
		_count++;
		var name = (sender as FrameworkElement)?.Tag as string;
		CounterText.Text = $"Presses: {_count} (last: {name})";
	}
}
