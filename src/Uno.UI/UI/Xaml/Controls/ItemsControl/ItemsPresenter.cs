#nullable enable

using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI;
using Uno.UI.DataBinding;
using Uno.UI.Xaml;

namespace Microsoft.UI.Xaml.Controls;

public partial class ItemsPresenter : FrameworkElement, IScrollSnapPointsInfo
{
	internal ContentControl FooterContentControl { get; private set; } = null!; // set by Initialize

	internal ContentControl HeaderContentControl { get; private set; } = null!; // set by Initialize

	private static object? GetHeaderDefaultValue() => null;

	[GeneratedDependencyProperty]
	public partial object? Header { get; set; }

	private static object? GetFooterDefaultValue() => null;

	[GeneratedDependencyProperty]
	public partial object? Footer { get; set; }

	private static DataTemplate? GetHeaderTemplateDefaultValue() => null;

	[GeneratedDependencyProperty]
	public partial DataTemplate? HeaderTemplate { get; set; }

	private static DataTemplate? GetFooterTemplateDefaultValue() => null;

	[GeneratedDependencyProperty]
	public partial DataTemplate? FooterTemplate { get; set; }

	private static TransitionCollection GetHeaderTransitionsDefaultValue() => new TransitionCollection();

	[GeneratedDependencyProperty]
	public partial TransitionCollection? HeaderTransitions { get; set; }

	private static TransitionCollection GetFooterTransitionsDefaultValue() => new TransitionCollection();

	[GeneratedDependencyProperty]
	public partial TransitionCollection? FooterTransitions { get; set; }

	public Thickness Padding
	{
		get => (Thickness)GetValue(PaddingProperty);
		set => SetValue(PaddingProperty, value);
	}

	public static DependencyProperty PaddingProperty { get; } =
		DependencyProperty.Register(
			nameof(Padding),
			typeof(Thickness),
			typeof(ItemsPresenter),
			new FrameworkPropertyMetadata(default(Thickness), FrameworkPropertyMetadataOptions.AffectsMeasure));

	internal override bool CanHaveChildren() => true;
}
