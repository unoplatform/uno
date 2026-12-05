#nullable enable

using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.Tests.CompositionTests;

[UITestClass]
public class Given_GlyphRunCache
{
	private static readonly GlyphRun _run = new([1], [Vector2.Zero], [10f], [0]);

	[TestMethod]
	[DataRow(1, true)]
	[DataRow(64, true)] // A sentence-length label, which UnicodeText shapes in one run with its spaces and punctuation.
	[DataRow(65, false)]
	public void When_Text_Is_Added_Then_Short_Text_Is_Cached(int length, bool expectCached)
	{
		var cache = new GlyphRunCache();
		var text = new string('a', length);

		cache.Add(text, TextDirection.LeftToRight, enableLigatures: true, _run);

		Assert.AreEqual(expectCached, cache.TryGet(text, TextDirection.LeftToRight, enableLigatures: true, out _));
	}

	[TestMethod]
	public void When_Direction_Or_Ligatures_Differ_Then_The_Run_Is_Not_Shared()
	{
		var cache = new GlyphRunCache();

		cache.Add("abc", TextDirection.LeftToRight, enableLigatures: true, _run);

		Assert.IsTrue(cache.TryGet("abc", TextDirection.LeftToRight, enableLigatures: true, out var run));
		Assert.AreSame(_run.Glyphs, run.Glyphs);
		Assert.IsFalse(cache.TryGet("abc", TextDirection.RightToLeft, enableLigatures: true, out _));
		Assert.IsFalse(cache.TryGet("abc", TextDirection.LeftToRight, enableLigatures: false, out _));
	}

	[TestMethod]
	public void When_Long_Runs_Fill_The_Cache_Then_It_Holds_No_More_Text_Than_Short_Ones_Did()
	{
		// 4096 runs of 32 characters bound the memory; 2048 runs of 64 characters reach the same bound.
		var cache = new GlyphRunCache();
		for (var i = 0; i < 2048; i++)
		{
			cache.Add(Text(i, 64), TextDirection.LeftToRight, enableLigatures: true, _run);
		}

		Assert.IsTrue(cache.TryGet(Text(0, 64), TextDirection.LeftToRight, enableLigatures: true, out _));

		cache.Add(Text(2048, 64), TextDirection.LeftToRight, enableLigatures: true, _run);

		Assert.IsFalse(cache.TryGet(Text(0, 64), TextDirection.LeftToRight, enableLigatures: true, out _));
		Assert.IsTrue(cache.TryGet(Text(2048, 64), TextDirection.LeftToRight, enableLigatures: true, out _));
	}

	[TestMethod]
	public void When_Short_Runs_Fill_The_Cache_Then_It_Is_Bounded_By_Count()
	{
		var cache = new GlyphRunCache();
		for (var i = 0; i < 4096; i++)
		{
			cache.Add(Text(i, 8), TextDirection.LeftToRight, enableLigatures: true, _run);
		}

		Assert.IsTrue(cache.TryGet(Text(0, 8), TextDirection.LeftToRight, enableLigatures: true, out _));

		cache.Add(Text(4096, 8), TextDirection.LeftToRight, enableLigatures: true, _run);

		Assert.IsFalse(cache.TryGet(Text(0, 8), TextDirection.LeftToRight, enableLigatures: true, out _));
		Assert.IsTrue(cache.TryGet(Text(4096, 8), TextDirection.LeftToRight, enableLigatures: true, out _));
	}

	private static string Text(int index, int length) => index.ToString("D" + length, System.Globalization.CultureInfo.InvariantCulture);
}
