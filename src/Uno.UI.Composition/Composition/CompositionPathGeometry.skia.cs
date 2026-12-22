#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Interop;
using static Uno.FoundationFeatureConfiguration;
using Windows.Graphics.Interop.Direct2D;


namespace Microsoft.UI.Composition;

public partial class CompositionPathGeometry : CompositionGeometry, ID2D1GeometrySink
{
	private IGeometry? _geometrySource2D;
	private List<CompositionPathCommand> _commands = new();

	internal override IGeometrySource2D? BuildGeometry() => _geometrySource2D as IGeometrySource2D;

	// The built geometry for this geometry's current Path, used by PathKeyFrameAnimation to morph between
	// keyframe geometries.
	internal IGeometry? GetBuiltGeometry() => _geometrySource2D;

	private void InternalBuildGeometry()
	{
		IGeometry? geometrySource = null;

		if (Path?.GeometrySource is IGeometrySource2DInterop geometrySourceInterop)
		{
			switch (geometrySourceInterop.GetGeometry())
			{
				case ID2D1RectangleGeometry rectangleGeometry:
					{
						var rect = rectangleGeometry.GetRect();
						geometrySource = BuildRectangleGeometry(rect.Location.ToVector2(), rect.Size.ToVector2());
						break;
					}
				case ID2D1RoundedRectangleGeometry roundedRectangleGeometry:
					{
						var rect = roundedRectangleGeometry.GetRoundedRect();
						geometrySource = BuildRoundedRectangleGeometry(rect.Rect.Location.ToVector2(), rect.Rect.Size.ToVector2(), new(rect.RadiusX, rect.RadiusY));
						break;
					}
				case ID2D1EllipseGeometry ellipseGeometry:
					{
						var ellipse = ellipseGeometry.GetEllipse();
						geometrySource = BuildEllipseGeometry(ellipse.Point.ToVector2(), new(ellipse.RadiusX, ellipse.RadiusY));
						break;
					}
				case ID2D1PathGeometry pathGeometry:
					{
						if (pathGeometry is ICompositionPathCommandsProvider { Commands: List<CompositionPathCommand> commands })
						{
							_commands.AddRange(commands);
						}
						else
						{
							pathGeometry.Stream(this);
						}

						geometrySource = InternalBuildPathGeometry();
						_commands.Clear();

						break;
					}
				default:
					throw new InvalidOperationException($"Path geometry source type {geometrySourceInterop.GetType().Name} is no supported");
			}

			_geometrySource2D?.Dispose();
		}
		else if (Path?.GeometrySource is IGeometryProvider provider)
		{
			// A reference of its own, as the source may be disposed once the path was created from it.
			geometrySource = provider.Geometry.Transform(Matrix3x2.Identity);
			_geometrySource2D?.Dispose();
		}
		else if (Path?.GeometrySource is IGeometry geometry)
		{
			geometrySource = geometry;
		}
		else
		{
			throw new InvalidOperationException($"Path geometry source type doesn't implement IGeometrySource2DInterop");
		}

		_geometrySource2D = geometrySource;
	}

	private IGeometry InternalBuildPathGeometry()
	{
		var builder = GeometryFactory.Current.CreatePathBuilder();
		foreach (var command in _commands)
		{
			switch (command.Type)
			{
				case CompositionPathCommandType.SetFillMode:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 1);
						builder.FillRule = (D2D1FillMode)parameters[0] is D2D1FillMode.Alternate ? GeometryFillRule.EvenOdd : GeometryFillRule.NonZero;
						break;
					}
				case CompositionPathCommandType.SetSegmentFlags:
					break; // TODO
				case CompositionPathCommandType.BeginFigure:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 2);
						var point = (Point)parameters[0];
						builder.MoveTo(point.ToVector2());
						break;
					}
				case CompositionPathCommandType.AddLine:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 1);
						var point = (Point)parameters[0];
						builder.LineTo(point.ToVector2());
						break;
					}
				case CompositionPathCommandType.AddLines:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 1);
						var points = (Point[])parameters[0];

						foreach (var point in points)
						{
							builder.LineTo(point.ToVector2());
						}

						break;
					}
				case CompositionPathCommandType.AddBezier:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 1);
						var bezier = (D2D1BezierSegment)parameters[0];
						builder.CubicTo(bezier.Point1.ToVector2(), bezier.Point2.ToVector2(), bezier.Point3.ToVector2());
						break;
					}
				case CompositionPathCommandType.AddBeziers:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 1);
						var beziers = (D2D1BezierSegment[])parameters[0];

						foreach (var bezier in beziers)
						{
							builder.CubicTo(bezier.Point1.ToVector2(), bezier.Point2.ToVector2(), bezier.Point3.ToVector2());
						}

						break;
					}
				case CompositionPathCommandType.AddQuadraticBezier:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 1);
						var bezier = (D2D1QuadraticBezierSegment)parameters[0];
						builder.QuadraticTo(bezier.Point1.ToVector2(), bezier.Point2.ToVector2());
						break;
					}
				case CompositionPathCommandType.AddQuadraticBeziers:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 1);
						var beziers = (D2D1QuadraticBezierSegment[])parameters[0];

						foreach (var bezier in beziers)
						{
							builder.QuadraticTo(bezier.Point1.ToVector2(), bezier.Point2.ToVector2());
						}

						break;
					}
				case CompositionPathCommandType.AddArc:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 1);
						var arc = (D2D1ArcSegment)parameters[0];
						builder.ArcTo(
							new Vector2((float)arc.Size.Width, (float)arc.Size.Height),
							arc.RotationAngle,
							arc.ArcSize is D2D1ArcSize.Large,
							arc.SweepDirection is D2D1SweepDirection.Clockwise,
							arc.Point.ToVector2());
						break;
					}
				case CompositionPathCommandType.EndFigure:
					{
						var parameters = ValidateCommandParameters(command, expectedParameterCount: 1);
						var end = (D2D1FigureEnd)parameters[0];

						if (end is D2D1FigureEnd.Closed)
						{
							builder.Close();
						}

						break;
					}
				case CompositionPathCommandType.Close:
					break; // We don't actually have a sink to close, so we can ignore this
			}
		}

		return builder.Build();
	}

	private static object[] ValidateCommandParameters(CompositionPathCommand command, int expectedParameterCount)
	{
		if (command.Parameters is null || command.Parameters.Length != expectedParameterCount)
		{
			throw new InvalidOperationException("Unexpected path command parameters value");
		}

		return command.Parameters;
	}

	private protected override void OnPropertyChangedCore(string? propertyName, bool isSubPropertyChange)
	{
		if (propertyName is nameof(Path))
		{
			_commands.Clear();

			if (Path is not null)
			{
				InternalBuildGeometry();
			}
			else
			{
				_geometrySource2D?.Dispose();
				_geometrySource2D = null;
			}
		}

		base.OnPropertyChangedCore(propertyName, isSubPropertyChange);
	}

	private protected override void DisposeInternal()
	{
		_geometrySource2D?.Dispose();
		base.DisposeInternal();

		_geometrySource2D = null;
	}

	void ID2D1GeometrySink.AddLine(Point point) => _commands.Add(CompositionPathCommand.Create(point));

	void ID2D1GeometrySink.AddBezier(D2D1BezierSegment bezier) => _commands.Add(CompositionPathCommand.Create(bezier));

	void ID2D1GeometrySink.AddQuadraticBezier(D2D1QuadraticBezierSegment bezier) => _commands.Add(CompositionPathCommand.Create(bezier));

	void ID2D1GeometrySink.AddQuadraticBeziers(D2D1QuadraticBezierSegment[] beziers) => _commands.Add(CompositionPathCommand.Create(beziers));

	void ID2D1GeometrySink.AddArc(D2D1ArcSegment arc) => _commands.Add(CompositionPathCommand.Create(arc));

	void ID2D1SimplifiedGeometrySink.SetFillMode(D2D1FillMode fillMode) => _commands.Add(CompositionPathCommand.Create(fillMode));

	void ID2D1SimplifiedGeometrySink.SetSegmentFlags(D2D1PathSegment vertexFlags) => _commands.Add(CompositionPathCommand.Create(vertexFlags));

	void ID2D1SimplifiedGeometrySink.BeginFigure(Point startPoint, D2D1FigureBegin figureBegin) => _commands.Add(CompositionPathCommand.Create(startPoint, figureBegin));

	void ID2D1SimplifiedGeometrySink.AddLines(Point[] points) => _commands.Add(CompositionPathCommand.Create(points));

	void ID2D1SimplifiedGeometrySink.AddBeziers(D2D1BezierSegment[] beziers) => _commands.Add(CompositionPathCommand.Create(beziers));

	void ID2D1SimplifiedGeometrySink.EndFigure(D2D1FigureEnd figureEnd) => _commands.Add(CompositionPathCommand.Create(figureEnd));

	void ID2D1SimplifiedGeometrySink.Close() => _commands.Add(CompositionPathCommand.Create());
}
