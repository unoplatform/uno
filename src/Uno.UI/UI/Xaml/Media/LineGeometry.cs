using System.Numerics;
using Microsoft.UI.Composition;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Media;

public partial class LineGeometry : Geometry
{
	/// <summary>
	/// Identifies the <see cref="StartPoint"/> dependency property.
	/// </summary>
	public static DependencyProperty StartPointProperty { get; } =
		DependencyProperty.Register(
			nameof(StartPoint),
			typeof(Point),
			typeof(LineGeometry),
			new FrameworkPropertyMetadata(default(Point), FrameworkPropertyMetadataOptions.AffectsMeasure, OnPointChanged));

	/// <summary>
	/// Identifies the <see cref="EndPoint"/> dependency property.
	/// </summary>
	public static DependencyProperty EndPointProperty { get; } =
		DependencyProperty.Register(
			nameof(EndPoint),
			typeof(Point),
			typeof(LineGeometry),
			new FrameworkPropertyMetadata(default(Point), FrameworkPropertyMetadataOptions.AffectsMeasure, OnPointChanged));

	/// <summary>
	/// Gets or sets the start point of the line.
	/// </summary>
	public Point StartPoint
	{
		get => (Point)GetValue(StartPointProperty);
		set => SetValue(StartPointProperty, value);
	}

	/// <summary>
	/// Gets or sets the end point of a line.
	/// </summary>
	public Point EndPoint
	{
		get => (Point)GetValue(EndPointProperty);
		set => SetValue(EndPointProperty, value);
	}

	// Every path that uses the geometry has to follow, not only the last one it was set on.
	private static void OnPointChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
		=> ((LineGeometry)sender).RaiseGeometryChanged();

	internal override IGeometry GetGeometry() => CompositionGeometry.BuildLineGeometry(StartPoint.ToVector2(), EndPoint.ToVector2());
}
