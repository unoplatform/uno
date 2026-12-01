using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.Tests.ViewLibraryProps;

/// <summary>
/// A control from a library without Themes/Generic.xaml, so its default style comes from the app's Generic.xaml.
/// </summary>
public partial class NoGenericXamlLibraryControl : Control
{
	public NoGenericXamlLibraryControl()
	{
		DefaultStyleKey = typeof(NoGenericXamlLibraryControl);
	}

	public string TestTag
	{
		get => (string)GetValue(TestTagProperty);
		set => SetValue(TestTagProperty, value);
	}

	public static DependencyProperty TestTagProperty { get; } =
		DependencyProperty.Register(nameof(TestTag), typeof(string), typeof(NoGenericXamlLibraryControl), new PropertyMetadata("NotApplied"));
}
