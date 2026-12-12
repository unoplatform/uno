#nullable enable

using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.Tests.CompositionTests;

[UITestClass]
public class ManagedPathBuilderArcTests
{
	private static readonly ManagedGeometryFactory _factory = new();

	[TestMethod]
	public void When_Nearly_Closed_Large_Arc_Covers_Full_Ring()
	{
		// Endpoints 0.01 apart on a 45-radius circle: the large arc is ~360°, so the bounds must span the full diameter.
		var b = _factory.CreatePathBuilder();
		b.MoveTo(new Vector2(50, 5));
		b.ArcTo(new Vector2(45, 45), 0, isLargeArc: true, clockwise: true, new Vector2(49.99f, 5));
		var bounds = b.Build().Bounds;

		Assert.IsTrue(bounds.Height > 80, $"Expected ring height ~90 but got bounds height {bounds.Height}");
		Assert.IsTrue(bounds.Width > 80, $"Expected ring width ~90 but got bounds width {bounds.Width}");
	}
}
