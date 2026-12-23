using System;
using AwesomeAssertions.Execution;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

#if __SKIA__
using System.Numerics;
using SkiaSharp;
using Uno.Media;
using Uno.UI.RuntimeTests.Helpers;
#endif

using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_Geometry
	{
		[TestMethod]
		public void RectangleGeometry_CheckBounds_CompositeTransform()
		{
			var geometry = new RectangleGeometry
			{
				Rect = new Rect(0, 0, 100, 100),
				Transform = new CompositeTransform { CenterX = 50, CenterY = 50, Rotation = 45 }
			};

			geometry.Bounds.Should().Be(new Rect(-20.7, -20.7, 141.4, 141.4), 0.1);
			WindowHelper.WindowContent = new PathIcon() { Data = geometry };
		}

		[TestMethod]
		public void RectangleGeometry_CheckBounds_TranslateTransform()
		{
			var geometry = new RectangleGeometry
			{
				Rect = new Rect(0, 0, 100, 100),
				Transform = new TranslateTransform { X = 20, Y = 40 }
			};

			geometry.Bounds.Should().Be(new Rect(20, 40, 100, 100));
		}

		[TestMethod]
		public void RectangleGeometry_CheckBounds_ScaleTransform()
		{
			var geometry = new RectangleGeometry
			{
				Rect = new Rect(0, 0, 100, 100),
				Transform = new ScaleTransform { CenterX = 50, CenterY = 150, ScaleX = 2, ScaleY = 0.5 }
			};

			geometry.Bounds.Should().Be(new Rect(-50, 75, 200, 50), 0.1);
		}

		[TestMethod]
		public void RectangleGeometry_CheckBounds_Origin()
		{
			var geometry = new RectangleGeometry
			{
				Rect = new Rect(100, 100, 100, 100)
			};

			geometry.Bounds.Should().Be(new Rect(100, 100, 100, 100), 0.1);
		}

		[TestMethod]
		public void RectangleGeometry_CheckBounds_Origin_CompositeTransform()
		{
			var geometry = new RectangleGeometry
			{
				Rect = new Rect(100, 100, 100, 100),
				Transform = new CompositeTransform { CenterX = 150, CenterY = 150, Rotation = 45 }
			};

			geometry.Bounds.Should().Be(new Rect(79.3, 79.3, 141.4, 141.4), 0.1);
		}

		[TestMethod]
		public void Composite_RectangleGeometry_CheckBounds_Origin()
		{
			var geometry1 = new RectangleGeometry
			{
				Rect = new Rect(100, 100, 100, 100)
			};
			var geometry2 = new RectangleGeometry
			{
				Rect = new Rect(10, 10, 10, 10)
			};

			var geometry = new GeometryGroup();
			geometry.Children.Add(geometry1);
			geometry.Children.Add(geometry2);

			using var _ = new AssertionScope();

			geometry1.Bounds.Should().Be(new Rect(100, 100, 100, 100), 0.1);
			geometry2.Bounds.Should().Be(new Rect(10, 10, 10, 10), 0.1);
			geometry.Bounds.Should().Be(new Rect(10, 10, 190, 190), 0.1);
		}

		[TestMethod]
		public void Composite_RectangleGeometry_CheckBounds_Origin_CompositeTransform()
		{
			var geometry1 = new RectangleGeometry
			{
				Rect = new Rect(100, 100, 100, 100),
				Transform = new CompositeTransform { CenterX = 150, CenterY = 150, Rotation = 45, TranslateX = 100, TranslateY = -100 }
			};
			var geometry2 = new RectangleGeometry
			{
				Rect = new Rect(200, 200, 100, 100),
				Transform = new CompositeTransform { CenterX = 350, CenterY = 350, ScaleX = 2, ScaleY = 0.5 }
			};

			var geometry = new GeometryGroup();
			geometry.Children.Add(geometry1);
			geometry.Children.Add(geometry2);

			using var _ = new AssertionScope();

			geometry1.Bounds.Should().Be(new Rect(179, -21, 141.5, 141.5), 0.5);
			geometry2.Bounds.Should().Be(new Rect(50, 275, 200, 50), 0.5);
			geometry.Bounds.Should().Be(new Rect(50, -21, 271, 346), 0.5);
		}

		[TestMethod]
		public void EmptyGeometryGroup_CheckBounds()
		{
			(new GeometryGroup()).Bounds.Should().Be(default(Rect));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		public void EmptyGeometry_CheckBounds()
		{
			// PathGeometry.ComputeBounds is implemented under __SKIA__ only, so this test is restricted to Skia heads.
			// (Native WinUI also throws "Catastrophic Failure" on UWP/WinAppSDK for Geometry.Empty.Bounds.)
			Geometry.Empty.Bounds.Should().Be(default(Rect));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		public void Geometry_Empty_Returns_Empty_PathGeometry()
		{
			// Native WinUI's GeometryFactory::get_EmptyImpl creates the instance as a raw
			// ctl::ComObject<PathGeometry>, bypassing BetterCoreObjectActivationFactory and
			// the DXamlCore peer setup. Property accessors (get_Figures, get_Bounds, ...)
			// route through GetValueByKnownIndex, which needs the core peer and fails with
			// E_UNEXPECTED ("Catastrophic failure") on this naked instance. The reference
			// type is observable, but the empty-figures invariant can only be verified on
			// Uno's Skia implementation. Same root cause as EmptyGeometry_CheckBounds above.
			var empty = Geometry.Empty;

			Assert.IsInstanceOfType(empty, typeof(PathGeometry));
			Assert.AreEqual(0, ((PathGeometry)empty).Figures.Count);
		}

		[TestMethod]
		public void Geometry_Empty_Returns_Distinct_Instances()
		{
			Assert.AreNotSame(Geometry.Empty, Geometry.Empty);
		}

		[TestMethod]
		public void Geometry_StandardFlatteningTolerance_Is_QuarterPixel()
		{
			Assert.AreEqual(0.25, Geometry.StandardFlatteningTolerance);
		}

#if __SKIA__
		[TestMethod]
		public void When_Circle_Is_Streamed_Then_Its_Curves_Stay_On_The_Circle()
		{
			using var builder = new SKPathBuilder();
			builder.AddCircle(0, 0, 1000);
			using var circle = builder.Detach();
			Uno.UI.Composition.Drawing.IGeometry geometry = new Microsoft.UI.Composition.SkiaGeometrySource2D(circle);

			RadiusSink sink = new();
			geometry.StreamSegments(sink);

			Assert.AreEqual(1000, sink.Smallest, 0.01f);
			Assert.AreEqual(1000, sink.Largest, 0.01f);
		}

		[TestMethod]
		public void When_Stroke_Is_Outlined_For_A_Scale_Then_It_Is_As_Accurate()
		{
			using var builder = new SKPathBuilder();
			builder.AddCircle(0, 0, 1000);
			using var circle = builder.Detach();
			Uno.UI.Composition.Drawing.IGeometry geometry = new Microsoft.UI.Composition.SkiaGeometrySource2D(circle);

			using var stroke = geometry.GetStrokeFillGeometry(new Uno.UI.Composition.Drawing.StrokeStyle { Thickness = 500, MiterLimit = 1 }, 100);
			RadiusSink sink = new();
			stroke.StreamSegments(sink);

			Assert.AreEqual(750, sink.Smallest, 0.01f);
			Assert.AreEqual(1250, sink.Largest, 0.01f);
		}

		/// <summary>Tracks how far the points of the curves are from the origin.</summary>
		private sealed class RadiusSink : Uno.UI.Composition.Drawing.IGeometrySink
		{
			private Vector2 _current;

			public float Smallest { get; private set; } = float.MaxValue;

			public float Largest { get; private set; }

			public void BeginFigure(Vector2 start) => _current = start;

			public void LineTo(Vector2 point) => CubicTo(Vector2.Lerp(_current, point, 1 / 3f), Vector2.Lerp(_current, point, 2 / 3f), point);

			public void QuadTo(Vector2 control, Vector2 point) => CubicTo(Vector2.Lerp(_current, control, 2 / 3f), Vector2.Lerp(point, control, 2 / 3f), point);

			public void CubicTo(Vector2 control1, Vector2 control2, Vector2 point)
			{
				for (var i = 0; i <= 32; i++)
				{
					var t = i / 32f;
					var u = 1 - t;
					var radius = ((u * u * u * _current) + (3 * u * u * t * control1) + (3 * u * t * t * control2) + (t * t * t * point)).Length();
					Smallest = Math.Min(Smallest, radius);
					Largest = Math.Max(Largest, radius);
				}

				_current = point;
			}

			public void EndFigure(bool closed)
			{
			}
		}

		[TestMethod]
		public void StreamGeometry_GetGeometry_CheckFillType()
		{
			var streamGeometry = new StreamGeometry();
			using (var context = streamGeometry.Open())
			{
				context.BeginFigure(new Point(0, 0), isFilled: true);
				context.LineTo(new Point(10, 10), isStroked: true, isSmoothJoin: true);
			}

			// Backend-neutral: verify the default EvenOdd fill rule regardless of the active geometry backend.
			var geometry = streamGeometry.GetGeometry()!;
			if (geometry is Microsoft.UI.Composition.SkiaGeometrySource2D skiaGeometry)
			{
				skiaGeometry.Geometry.FillType.Should().Be(SKPathFillType.EvenOdd);
			}
			else if (geometry is Uno.UI.Composition.Drawing.ManagedGeometry managedGeometry)
			{
				managedGeometry.FillRule.Should().Be(Uno.UI.Composition.Drawing.GeometryFillRule.EvenOdd);
			}
			else
			{
				Assert.Fail($"Unexpected geometry backend type {geometry.GetType()}");
			}
		}

		[TestMethod]
		public void RectangleGeometry_Transform_Applies_To_Geometry()
		{
			var geometry = new RectangleGeometry
			{
				Rect = new Rect(0, 0, 100, 50),
				Transform = new TranslateTransform { X = 30, Y = 20 }
			};

			var untransformed = geometry.GetGeometry()!.Bounds;
			var transformed = geometry.GetTransformedGeometry()!.Bounds;

			// Untransformed geometry should have bounds at origin
			Assert.AreEqual(0, untransformed.Left, 0.1f);
			Assert.AreEqual(0, untransformed.Top, 0.1f);

			// Transformed geometry should be offset by the translation
			Assert.AreEqual(30, transformed.Left, 0.1f);
			Assert.AreEqual(20, transformed.Top, 0.1f);
			Assert.AreEqual(130, transformed.Right, 0.1f);
			Assert.AreEqual(70, transformed.Bottom, 0.1f);
		}

		[TestMethod]
		public void RectangleGeometry_NoTransform_Returns_Same_Geometry()
		{
			var geometry = new RectangleGeometry
			{
				Rect = new Rect(10, 20, 100, 50)
			};

			var untransformed = geometry.GetGeometry()!.Bounds;
			var transformed = geometry.GetTransformedGeometry()!.Bounds;

			// Without a transform, both should have the same bounds
			Assert.AreEqual(untransformed.Left, transformed.Left, 0.1f);
			Assert.AreEqual(untransformed.Top, transformed.Top, 0.1f);
			Assert.AreEqual(untransformed.Right, transformed.Right, 0.1f);
			Assert.AreEqual(untransformed.Bottom, transformed.Bottom, 0.1f);
		}

		[TestMethod]
		public void RectangleGeometry_Transform_Updates_TransformedGeometry()
		{
			var geometry = new RectangleGeometry
			{
				Rect = new Rect(0, 0, 100, 50),
				Transform = new TranslateTransform { X = 50, Y = 0 }
			};

			var bounds = geometry.GetTransformedGeometry()!.Bounds;

			// The transformed geometry should include the transform
			Assert.AreEqual(50, bounds.Left, 0.1f);
			Assert.AreEqual(150, bounds.Right, 0.1f);
		}

		[TestMethod]
		public void GlyphRun_Shaping_Produces_NonEmpty_Geometry()
		{
			// Exercises the font-shaping -> glyph-outline -> IGeometry path text rendering uses
			// (SkiaFont.BuildGlyphRunOutline).
			using var skFont = new SkiaSharp.SKFont { Size = 14 };
			const string text = "120.0";
			var glyphs = skFont.GetGlyphs(text);
			Assert.IsTrue(glyphs.Length > 0, "expected the font to produce glyphs");

			var positions = System.Runtime.InteropServices.MemoryMarshal.Cast<SkiaSharp.SKPoint, System.Numerics.Vector2>(
				skFont.GetGlyphPositions(text, new SkiaSharp.SKPoint(0, 0)));
			var font = new Uno.UI.Composition.Drawing.SkiaFont(skFont, new Uno.UI.Composition.Drawing.SkiaFontFace(skFont.Typeface));
			var elements = new System.Collections.Generic.List<Uno.UI.Composition.Drawing.GlyphRunElement>();
			font.BuildGlyphRun(new global::Uno.UI.Composition.Drawing.ManagedGeometryFactory(), glyphs, positions, 0f, elements);
			// Per-glyph elements, and the geometry is the font's cache-owned outline: take the last glyph and do
			// NOT dispose it (see GlyphOutlineRef).
			var geometry = ((Uno.UI.Composition.Drawing.GlyphOutlineRef)elements[^1]).Outline;
			var bounds = geometry.Bounds;
			Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0, $"expected non-empty glyph geometry, got {bounds}");
		}

		[TestMethod]
		public void ColorGlyph_Rasterizes_To_Image()
		{
			// Color glyphs (emoji: COLR/CBDT/sbix/SVG) have no outline; SkiaFont must rasterize them to images.
			using var typeface = SkiaSharp.SKFontManager.Default.MatchCharacter(0x1F600);
			if (typeface is null)
			{
				// No emoji font in this environment — nothing to exercise.
				return;
			}

			using var skFont = new SkiaSharp.SKFont(typeface, 32);
			var glyphs = skFont.GetGlyphs("\U0001F600"); // grinning face
			if (glyphs.Length == 0 || glyphs[0] == 0)
			{
				return; // the matched font doesn't actually carry this emoji glyph
			}

			var font = new Uno.UI.Composition.Drawing.SkiaFont(skFont, new Uno.UI.Composition.Drawing.SkiaFontFace(skFont.Typeface));
			var positions = System.Runtime.InteropServices.MemoryMarshal.Cast<SkiaSharp.SKPoint, System.Numerics.Vector2>(
				skFont.GetGlyphPositions("\U0001F600", new SkiaSharp.SKPoint(0, 0)));

			if (!font.HasColorGlyphs)
			{
				return; // matched a non-color font
			}

			var elements = new System.Collections.Generic.List<Uno.UI.Composition.Drawing.GlyphRunElement>();
			font.BuildGlyphRun(new global::Uno.UI.Composition.Drawing.ManagedGeometryFactory(), glyphs, positions, 0f, elements);

			var imageCount = 0;
			foreach (var element in elements)
			{
				if (element is Uno.UI.Composition.Drawing.GlyphImage image)
				{
					imageCount++;
					Assert.IsTrue(image.PixelWidth > 0 && image.PixelHeight > 0, "expected the rasterized glyph image to have a positive size");
				}
				else if (element is Uno.UI.Composition.Drawing.GlyphOutline outline)
				{
					outline.Outline.Dispose();
				}
			}

			Assert.IsTrue(imageCount > 0, "expected the color emoji glyph to rasterize to at least one image");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26670")]
		public async System.Threading.Tasks.Task ColrFont_PlainGlyph_Outlines_And_ColorGlyph_Rasterizes_To_Image()
		{
			// Skia's CoreText scaler gives no outline for any glyph of a font with COLR, plain ones included; those must still
			// come out as outlines (filled with the text's brush), not as colour-glyph images.
			using var data = SKData.CreateCopy(await AppPackageAssetHelper.ReadAllBytesAsync(Given_SkiaColrOutlineSource.ColrFontUri));
			using var typeface = SKTypeface.FromData(data, 0);
			using var skFont = new SKFont(typeface, 32);
			var font = new Uno.UI.Composition.Drawing.SkiaFont(skFont, new Uno.UI.Composition.Drawing.SkiaFontFace(typeface));

			// Glyph 1 is a plain square, glyph 3 a COLR colour glyph (see Given_SkiaColrOutlineSource).
			ushort[] glyphs = [1, 3];
			System.Numerics.Vector2[] positions = [new(0, 0), new(32, 0)];
			var elements = new System.Collections.Generic.List<Uno.UI.Composition.Drawing.GlyphRunElement>();
			font.BuildGlyphRun(new global::Uno.UI.Composition.Drawing.ManagedGeometryFactory(), glyphs, positions, 0f, elements);

			Assert.HasCount(2, elements);
			Assert.IsInstanceOfType<Uno.UI.Composition.Drawing.GlyphOutlineRef>(elements[0], "expected the plain glyph to give an outline");
			Assert.IsInstanceOfType<Uno.UI.Composition.Drawing.GlyphImage>(elements[1], "expected the colour glyph to rasterize to an image");
		}
#endif
	}
}
