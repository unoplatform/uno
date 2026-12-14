#nullable enable

using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.Tests.CompositionTests;

// Boolean-combine edge cases on the SkiaSharp-free ManagedGeometry that used to misrender silently.
[UITestClass]
public class ManagedGeometryCombineTests
{
	private static readonly ManagedGeometryFactory _factory = new();

	private static IGeometry Rect(float x, float y, float w, float h)
	{
		var b = _factory.CreatePathBuilder();
		b.MoveTo(new Vector2(x, y));
		b.LineTo(new Vector2(x + w, y));
		b.LineTo(new Vector2(x + w, y + h));
		b.LineTo(new Vector2(x, y + h));
		b.Close();
		return b.Build();
	}

	private static IGeometry Empty() => _factory.CreatePathBuilder().Build();

	private static IGeometry Triangle(float x, float y, float size)
	{
		var b = _factory.CreatePathBuilder();
		b.MoveTo(new Vector2(x, y));
		b.LineTo(new Vector2(x + size, y));
		b.LineTo(new Vector2(x, y + size));
		b.Close();
		return b.Build();
	}

	[TestMethod]
	public void When_Shape_Inside_Rect_Then_Intersect_Is_The_Shape_And_Difference_Is_Empty()
	{
		var triangle = Triangle(10, 10, 20);
		var clip = Rect(0, 0, 100, 100);

		var intersect = triangle.Combine(clip, GeometryCombineMode.Intersect);
		Assert.IsTrue(intersect.FillContains(new Vector2(12, 12)));
		Assert.IsFalse(intersect.FillContains(new Vector2(28, 28)), "Intersect must keep the shape, not the rect");
		Assert.AreEqual(triangle.Bounds, intersect.Bounds);

		Assert.IsTrue(triangle.Combine(clip, GeometryCombineMode.Difference).IsEmpty);
		Assert.IsTrue(clip.Combine(triangle, GeometryCombineMode.Union).FillContains(new Vector2(80, 80)));
	}

	[TestMethod]
	public void When_Shapes_Apart_Then_Union_Fills_Both_And_Intersect_Is_Empty()
	{
		var a = Triangle(0, 0, 10);
		var b = Triangle(50, 50, 10);

		var union = a.Combine(b, GeometryCombineMode.Union);
		Assert.IsTrue(union.FillContains(new Vector2(2, 2)));
		Assert.IsTrue(union.FillContains(new Vector2(52, 52)));
		Assert.IsFalse(union.FillContains(new Vector2(30, 30)));

		Assert.IsTrue(a.Combine(b, GeometryCombineMode.Intersect).IsEmpty);
		Assert.IsTrue(a.Combine(b, GeometryCombineMode.Difference).FillContains(new Vector2(2, 2)));
	}

	[TestMethod]
	public void When_Difference_Empty_Minus_B_Is_Empty()
	{
		// Difference is A\B; with A empty the result must be empty (the bug returned B).
		var result = Empty().Combine(Rect(0, 0, 10, 10), GeometryCombineMode.Difference);
		Assert.IsFalse(result.FillContains(new Vector2(5, 5)), "Difference(∅, B) must not contain B's interior");
		Assert.AreEqual(0, result.Bounds.Width);
		Assert.AreEqual(0, result.Bounds.Height);
	}

	[TestMethod]
	public void When_Difference_A_Minus_Empty_Is_A()
	{
		// A\∅ == A.
		var result = Rect(0, 0, 10, 10).Combine(Empty(), GeometryCombineMode.Difference);
		Assert.IsTrue(result.FillContains(new Vector2(5, 5)), "Difference(A, ∅) must still contain A's interior");
	}

	[TestMethod]
	public void When_Intersect_With_Empty_Is_Empty()
	{
		Assert.IsFalse(Empty().Combine(Rect(0, 0, 10, 10), GeometryCombineMode.Intersect).FillContains(new Vector2(5, 5)));
		Assert.IsFalse(Rect(0, 0, 10, 10).Combine(Empty(), GeometryCombineMode.Intersect).FillContains(new Vector2(5, 5)));
	}

	[TestMethod]
	public void When_Union_With_Empty_Is_The_Other()
	{
		Assert.IsTrue(Empty().Combine(Rect(0, 0, 10, 10), GeometryCombineMode.Union).FillContains(new Vector2(5, 5)));
		Assert.IsTrue(Rect(0, 0, 10, 10).Combine(Empty(), GeometryCombineMode.Union).FillContains(new Vector2(5, 5)));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26278")]
	public void When_Difference_Of_Identical_Rects_Is_Empty()
	{
		// Every edge of each operand lies on the other's boundary.
		var result = Rect(0, 0, 200, 200).Combine(Rect(0, 0, 200, 200), GeometryCombineMode.Difference);
		Assert.IsFalse(result.FillContains(new Vector2(100, 100)));
		Assert.IsFalse(result.FillContains(new Vector2(2, 100)));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26278")]
	public void When_Difference_Shares_Edges_With_A_Rounded_Rect()
	{
		var rounded = Primitive(b => b.AddRoundedRectangle(new Windows.Foundation.Rect(0, 0, 200, 200), 60, 60));
		var result = Rect(0, 0, 200, 200).Combine(rounded, GeometryCombineMode.Difference);
		Assert.IsFalse(result.FillContains(new Vector2(100, 100)), "The rounded rect's interior must be cut out.");
		Assert.IsFalse(result.FillContains(new Vector2(2, 100)), "Its straight sides lie on the rect's: nothing may remain there.");
		Assert.IsTrue(result.FillContains(new Vector2(3, 3)), "Outside the rounded corner, the rect remains.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26278")]
	[DataRow("ellipse")]
	[DataRow("rounded")]
	[DataRow("rect")]
	public void When_Union_With_Its_Own_Stroke_Outline_Keeps_The_Interior(string shape)
	{
		// The stroke outline is a union of overlapping stamps: its edges inside itself must not survive.
		var painted = shape switch
		{
			"ellipse" => Primitive(b => b.AddEllipse(new Vector2(100, 100), 100, 100)),
			"rounded" => Primitive(b => b.AddRoundedRectangle(new Windows.Foundation.Rect(0, 0, 200, 200), 60, 60)),
			_ => Rect(0, 0, 200, 200),
		};
		var outline = painted.GetStrokeFillGeometry(new StrokeStyle { Thickness = 2, StartCap = StrokeCap.Round, EndCap = StrokeCap.Round, LineJoin = StrokeJoin.Round });

		var result = painted.Combine(outline, GeometryCombineMode.Union);

		Assert.IsTrue(result.FillContains(new Vector2(100, 100)), "The interior must stay filled.");
		Assert.IsTrue(result.FillContains(new Vector2(-0.5f, 100)), "The outline extends the shape by a pixel.");
		Assert.IsFalse(result.FillContains(new Vector2(-2, 100)), "Nothing beyond the outline.");
	}

	[TestMethod]
	public void When_Union_With_An_EvenOdd_Ring_Keeps_Its_Hole()
	{
		var ring = Primitive(b =>
		{
			b.FillRule = GeometryFillRule.EvenOdd;
			b.AddRectangle(new Windows.Foundation.Rect(0, 0, 200, 200));
			b.AddRectangle(new Windows.Foundation.Rect(10, 10, 180, 180));
		});

		var result = ring.Combine(Rect(50, 50, 100, 100), GeometryCombineMode.Union);

		Assert.IsTrue(result.FillContains(new Vector2(5, 5)));
		Assert.IsFalse(result.FillContains(new Vector2(30, 30)), "The ring's hole outside the added rect stays empty.");
		Assert.IsTrue(result.FillContains(new Vector2(100, 100)));
	}

	[TestMethod]
	public void When_Xor_Of_Overlapping_Ellipses()
	{
		var result = Primitive(b => b.AddEllipse(new Vector2(100, 100), 100, 100))
			.Combine(Primitive(b => b.AddEllipse(new Vector2(150, 100), 100, 100)), GeometryCombineMode.Xor);

		Assert.IsFalse(result.FillContains(new Vector2(125, 100)), "The overlap is excluded.");
		Assert.IsTrue(result.FillContains(new Vector2(20, 100)));
		Assert.IsTrue(result.FillContains(new Vector2(230, 100)));
	}

	[TestMethod]
	public void When_Combine_Result_Is_An_Operand_Twice_Then_Both_Results_Hold()
	{
		var union = Rect(0, 0, 100, 100).Combine(Triangle(50, 50, 100), GeometryCombineMode.Union);
		var cut = Rect(40, 40, 40, 40);

		var inside = union.Combine(cut, GeometryCombineMode.Intersect);
		var outside = union.Combine(cut, GeometryCombineMode.Difference);
		var again = union.Combine(cut, GeometryCombineMode.Intersect);

		Assert.IsTrue(inside.FillContains(new Vector2(60, 60)));
		Assert.IsFalse(inside.FillContains(new Vector2(10, 10)));
		Assert.IsTrue(outside.FillContains(new Vector2(10, 10)));
		Assert.IsFalse(outside.FillContains(new Vector2(60, 60)));
		Assert.AreEqual(inside.Bounds, again.Bounds, "Reusing an operand must not change what it combines to.");
		Assert.IsTrue(union.FillContains(new Vector2(120, 60)), "The operand keeps its own fill after being combined.");
		Assert.IsTrue(union.FillContains(new Vector2(10, 10)));
	}

	[TestMethod]
	public void When_Shapes_Only_Touch_Then_Union_Fills_Both()
	{
		var union = Rect(0, 0, 50, 50).Combine(Rect(50, 0, 50, 50), GeometryCombineMode.Union);

		Assert.IsTrue(union.FillContains(new Vector2(25, 25)));
		Assert.IsTrue(union.FillContains(new Vector2(75, 25)));
		Assert.IsTrue(union.FillContains(new Vector2(50, 25)), "The shared edge is inside the union.");
	}

	[TestMethod]
	public void When_Apart_Shapes_Have_Different_Fill_Rules_Then_Union_Keeps_Each_Fill()
	{
		var ring = Primitive(b =>
		{
			b.FillRule = GeometryFillRule.EvenOdd;
			b.AddRectangle(new Windows.Foundation.Rect(0, 0, 100, 100));
			b.AddRectangle(new Windows.Foundation.Rect(20, 20, 60, 60));
		});

		var union = ring.Combine(Rect(200, 0, 50, 50), GeometryCombineMode.Union);

		Assert.IsTrue(union.FillContains(new Vector2(10, 10)));
		Assert.IsFalse(union.FillContains(new Vector2(50, 50)), "The ring's hole stays empty.");
		Assert.IsTrue(union.FillContains(new Vector2(225, 25)));
	}

	[TestMethod]
	public void When_Xor_Of_Shapes_Apart_Then_Both_Are_Filled()
	{
		var xor = Triangle(0, 0, 10).Combine(Triangle(50, 50, 10), GeometryCombineMode.Xor);

		Assert.IsTrue(xor.FillContains(new Vector2(2, 2)));
		Assert.IsTrue(xor.FillContains(new Vector2(52, 52)));
		Assert.IsFalse(xor.FillContains(new Vector2(30, 30)));
	}

	[TestMethod]
	public void When_Rect_Contains_The_Other_Then_Rect_As_Receiver_Intersects_To_It_And_Subtracts_It()
	{
		var clip = Rect(0, 0, 100, 100);
		var triangle = Triangle(10, 10, 20);

		var intersect = clip.Combine(triangle, GeometryCombineMode.Intersect);
		Assert.IsTrue(intersect.FillContains(new Vector2(12, 12)));
		Assert.IsFalse(intersect.FillContains(new Vector2(80, 80)), "Intersect is the shape, not the rect.");

		var difference = clip.Combine(triangle, GeometryCombineMode.Difference);
		Assert.IsFalse(difference.FillContains(new Vector2(12, 12)), "The shape is cut out of the rect.");
		Assert.IsTrue(difference.FillContains(new Vector2(80, 80)));
	}

	private static IGeometry Primitive(System.Action<IPrimitiveGeometryBuilder> build)
	{
		var builder = _factory.CreatePrimitiveGeometryBuilder();
		build(builder);
		return builder.Build();
	}
}
