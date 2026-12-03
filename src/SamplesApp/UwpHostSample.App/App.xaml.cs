#nullable enable

using Microsoft.UI.Xaml;

namespace UwpHostSample;

public sealed partial class App : Application
{
	private Window? _window;

	public App()
	{
		InitializeComponent();
	}

	protected override void OnLaunched(LaunchActivatedEventArgs args)
	{
		_window = new Window
		{
			Content = new MainPage(args.Arguments ?? ""),
		};
		_window.Activate();
	}
}
