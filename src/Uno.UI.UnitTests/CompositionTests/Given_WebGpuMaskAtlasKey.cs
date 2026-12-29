#nullable enable

using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Composition.WebGpu;

namespace Uno.UI.Tests.CompositionTests;

[UITestClass]
public class Given_WebGpuMaskAtlasKey
{
	// A cached recording keeps its atlas entries wherever it is replayed at the same fraction of a pixel
	// (WebGpuFrame.AtlasPhase), so the key of a shape must not change when its placement moves by whole pixels. A phase
	// a hair above the edge between two snapped phases (0.125 of a pixel, between the first two of four) used to round
	// to one of them at a small placement and to the other at a large one, where the sum loses the hair.
	[TestMethod]
	[DataRow(0f, 50f)]
	[DataRow(0f, 1024f)]
	[DataRow(3f, -4093f)]
	public void When_Placement_Moves_By_Whole_Pixels_Then_Key_Is_Unchanged(float from, float to)
	{
		var bbMin = new Vector2(0.12500001f, 0.12500001f);
		var bbMax = bbMin + new Vector2(3, 3);
		var (keyFrom, originFrom) = Key(bbMin, bbMax, new Vector2(from, from));
		var (keyTo, originTo) = Key(bbMin, bbMax, new Vector2(to, to));
		Assert.AreEqual(keyFrom, keyTo, $"placed at {from} and at {to}");
		Assert.AreEqual(originFrom, originTo, "the slot's origin in the shape's space");
	}

	// The same for any phase: shapes at a spread of fractions, placed at a spread of whole-pixel offsets with a fraction.
	[TestMethod]
	public void When_Many_Placements_Move_By_Whole_Pixels_Then_Keys_Are_Unchanged()
	{
		var random = new Random(26733);
		for (var i = 0; i < 2000; i++)
		{
			var bbMin = new Vector2((float)random.NextDouble() * 400, (float)random.NextDouble() * 4000);
			var bbMax = bbMin + new Vector2(2 + (float)random.NextDouble() * 6, 2 + (float)random.NextDouble() * 6);
			var fraction = new Vector2((float)random.Next(0, 16) / 16, (float)random.Next(0, 16) / 16);
			var (key0, origin0) = Key(bbMin, bbMax, fraction);
			var whole = new Vector2(random.Next(-5000, 5000), random.Next(-5000, 5000));
			var (key1, origin1) = Key(bbMin, bbMax, fraction + whole);
			Assert.AreEqual(key0, key1, $"shape at {bbMin}, placed at {fraction} and at {fraction + whole}");
			Assert.AreEqual(origin0, origin1, $"origin of the shape at {bbMin}, placed at {fraction} and at {fraction + whole}");
		}
	}

	private static (WebGpuMaskAtlas.Key key, Vector2 origin) Key(Vector2 bbMin, Vector2 bbMax, Vector2 place)
	{
		Assert.IsTrue(WebGpuMaskAtlas.TryKey(1234, Matrix4x4.Identity, bbMin, bbMax, Vector2.One, out var key, out _, out _, out var originX, out var originY, out _, place: place, phases: WebGpuMaskAtlas.FillPhases));
		return (key, new Vector2(originX, originY));
	}
}
