using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Windows_UI_Xaml_Media_Animation;

[UITestClass]
public class Given_KeyFrameOrdering
{
	private sealed record Frame(string Name, int Ms)
	{
		public TimeSpan Time => TimeSpan.FromMilliseconds(Ms);
	}

	private static List<Frame> Frames(params (string name, int ms)[] frames)
	{
		var list = new List<Frame>();
		foreach (var (name, ms) in frames)
		{
			list.Add(new Frame(name, ms));
		}

		return list;
	}

	private static string Names(IEnumerable<Frame> frames) => string.Join(",", System.Linq.Enumerable.Select(frames, f => f.Name));

	[TestMethod]
	public void When_Frames_Are_Unordered()
	{
		var frames = Frames(("c", 300), ("a", 100), ("d", 400), ("b", 200));

		Assert.AreEqual("a,b,c,d", Names(KeyFrameOrdering.ByKeyTime(frames, f => f.Time)));
		Assert.AreEqual(TimeSpan.FromMilliseconds(400), KeyFrameOrdering.MaxKeyTime(frames, f => f.Time));
	}

	[TestMethod]
	public void When_Frames_Share_A_Key_Time()
	{
		var frames = Frames(("b1", 200), ("a", 100), ("b2", 200), ("c1", 300), ("b3", 200), ("c2", 300));

		// Stable like OrderBy: equal key times keep their collection order.
		Assert.AreEqual("a,b1,b2,b3,c1,c2", Names(KeyFrameOrdering.ByKeyTime(frames, f => f.Time)));

		// OrderBy(...).LastOrDefault() and MaxBy(...) respectively.
		Assert.AreEqual("c2", KeyFrameOrdering.LastAtMaxKeyTime(frames, f => f.Time)!.Name);
		Assert.AreEqual("c1", KeyFrameOrdering.FirstAtMaxKeyTime(frames, f => f.Time)!.Name);
	}

	[TestMethod]
	public void When_There_Are_No_Frames()
	{
		var frames = new List<Frame>();

		Assert.IsEmpty(KeyFrameOrdering.ByKeyTime(frames, f => f.Time));
		Assert.IsNull(KeyFrameOrdering.MaxKeyTime(frames, f => f.Time));
		Assert.IsNull(KeyFrameOrdering.LastAtMaxKeyTime(frames, f => f.Time));
		Assert.IsNull(KeyFrameOrdering.FirstAtMaxKeyTime(frames, f => f.Time));
	}

	[TestMethod]
	public void When_There_Is_One_Frame_At_Zero()
	{
		var frames = Frames(("only", 0));

		Assert.AreEqual("only", Names(KeyFrameOrdering.ByKeyTime(frames, f => f.Time)));
		Assert.AreEqual(TimeSpan.Zero, KeyFrameOrdering.MaxKeyTime(frames, f => f.Time));
		Assert.AreEqual("only", KeyFrameOrdering.LastAtMaxKeyTime(frames, f => f.Time)!.Name);
		Assert.AreEqual("only", KeyFrameOrdering.FirstAtMaxKeyTime(frames, f => f.Time)!.Name);
	}
}
