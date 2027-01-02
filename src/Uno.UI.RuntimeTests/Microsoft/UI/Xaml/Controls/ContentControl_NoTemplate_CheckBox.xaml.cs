using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	public sealed partial class ContentControl_NoTemplate_CheckBox : UserControl
	{
		public ContentControl_NoTemplate_CheckBox()
		{
			this.InitializeComponent();
		}
	}

	// Declared in XAML so that WinUI's XAML metadata knows the type: on WinUI, a subclass only
	// created from code gets the implicit style of its nearest WinRT base type, CheckBox.
	// ContentControl subclasses don't need this: XamlControlsResources has no implicit style for ContentControl.
	public partial class NoTemplateCheckBox : CheckBox
	{
		public NoTemplateCheckBox() => DefaultStyleKey = typeof(NoTemplateCheckBox);
	}
}
