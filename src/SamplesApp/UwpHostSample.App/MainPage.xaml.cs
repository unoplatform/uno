#nullable enable

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace UwpHostSample;

public sealed partial class MainPage : Page
{
	private int _count;

	public MainPage()
	{
		InitializeComponent();
	}

	private void OnLoaded(object sender, RoutedEventArgs e) => Button1.Focus(FocusState.Programmatic);

	private void OnButtonClick(object sender, RoutedEventArgs e)
	{
		_count++;
		var name = (sender as FrameworkElement)?.Tag as string;
		CounterText.Text = $"Presses: {_count} (last: {name})";
	}
}
