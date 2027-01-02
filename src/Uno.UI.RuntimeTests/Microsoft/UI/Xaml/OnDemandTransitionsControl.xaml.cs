using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

public sealed partial class OnDemandTransitionsControl : UserControl
{
	public OnDemandTransitionsControl()
	{
		InitializeComponent();
	}

	internal StackPanel RootPanelElement => RootPanel;

	internal ContentControl ContentHostElement => ContentHost;

	internal ItemsControl ItemsHostElement => ItemsHost;

	internal Border BorderHostElement => BorderHost;
}
