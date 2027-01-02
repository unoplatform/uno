using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.Tests.ViewLibrary;

/// <summary>
/// A control from a library with a Themes/Generic.xaml that has no style for it.
/// </summary>
public partial class UnstyledLibraryControl : Control
{
	public UnstyledLibraryControl()
	{
		DefaultStyleKey = typeof(UnstyledLibraryControl);
	}

	public string TestTag
	{
		get => (string)GetValue(TestTagProperty);
		set => SetValue(TestTagProperty, value);
	}

	public static DependencyProperty TestTagProperty { get; } =
		DependencyProperty.Register(nameof(TestTag), typeof(string), typeof(UnstyledLibraryControl), new PropertyMetadata("NotApplied"));
}
