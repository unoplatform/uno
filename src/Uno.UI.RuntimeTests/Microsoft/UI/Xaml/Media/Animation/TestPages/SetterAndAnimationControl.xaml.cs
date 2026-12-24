using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation.TestPages;

public sealed partial class SetterAndAnimationControl : UserControl
{
	public SetterAndAnimationControl()
	{
		this.InitializeComponent();
	}
}

/// <summary>An element with a custom property, which WinUI animates outside of its tick.</summary>
public sealed partial class ProgressBorder : Grid
{
	public double Progress
	{
		get => (double)GetValue(ProgressProperty);
		set => SetValue(ProgressProperty, value);
	}

	public static DependencyProperty ProgressProperty { get; } =
		DependencyProperty.Register(nameof(Progress), typeof(double), typeof(ProgressBorder), new PropertyMetadata(0.0));
}
