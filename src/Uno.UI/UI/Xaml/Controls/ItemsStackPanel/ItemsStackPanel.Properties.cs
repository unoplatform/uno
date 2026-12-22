#nullable enable

using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

partial class ItemsStackPanel
{
	public static DependencyProperty CacheLengthProperty { get; } = DependencyProperty.Register(
		nameof(CacheLength),
		typeof(double),
		typeof(ItemsStackPanel),
		new FrameworkPropertyMetadata(Boxer.Box(4.0), FrameworkPropertyMetadataOptions.AffectsMeasure));

	public double CacheLength
	{
		get => (double)GetValue(CacheLengthProperty);
		set => SetValue(CacheLengthProperty, Boxer.Box(value));
	}
}
