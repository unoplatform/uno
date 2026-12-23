using System;
using Microsoft.UI.Composition;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.CompositionTests;

[TestClass]
public class Given_KeyFrameAnimation_Progress
{
	// The values are what WinUI shows for the same animations.
	[TestMethod]
	[DataRow(10, 0.0963f, 0f)]
	[DataRow(10, 0.1240f, 0.1f)]
	[DataRow(10.4, 0.0964f, 0f)]
	[DataRow(10.6, 0.0964f, 1 / 11f)]
	[DataRow(6093.75, 5 / 13f, 2343 / 6094f)]
	[DataRow(4000, 0.12f, 0.12f)]
	public void When_Controller_Sets_Progress_Then_Animation_Moves_In_Milliseconds(double milliseconds, float progress, float expected)
		=> Assert.AreEqual(expected, ValueAt(milliseconds, 1, progress), 1e-6f);

	[TestMethod]
	[DataRow(10, 0.31f, 0.375f, 0.37f)]
	[DataRow(10, 0.21f, 1 / 3f, 0.35f)]
	[DataRow(10, 0.21f, 0.2f, 0.45f)]
	[DataRow(10.5, 0.51f, 0.5f, 0.5f)]
	[DataRow(10, 0.91f, 0.5f, 0.96f)]
	[DataRow(10, 0.91f, 2 / 3f, 0.51f, 0.99f)]
	[DataRow(6, 0.81f, 0.2f * (3 + (2 / 3f)), 0.1f, 0.2f, 0.3f, 0.95f)]
	public void When_Key_Is_Between_Milliseconds_Then_It_Is_Moved(double milliseconds, float progress, float expected, params float[] keys)
		=> Assert.AreEqual(expected, ValueAt(milliseconds, 1, progress, keys), 1e-6f);

	[TestMethod]
	[DataRow(0.0689f, 1 / 11f)]
	[DataRow(0.25f, 5 / 11f)]
	[DataRow(0.5f, 0f)]
	[DataRow(0.75f, 5 / 11f)]
	[DataRow(1f, 1f)]
	public void When_Controller_Sets_Progress_Then_It_Covers_All_Iterations(float progress, float expected)
		=> Assert.AreEqual(expected, ValueAt(10.6, 2, progress), 1e-6f);

	private static float ValueAt(double milliseconds, int iterations, float progress, params float[] keys)
	{
		var compositor = Compositor.GetSharedCompositor();
		var animation = compositor.CreateScalarKeyFrameAnimation();
		animation.InsertKeyFrame(0, 0, compositor.CreateLinearEasingFunction());
		for (var i = 0; i < keys.Length; i++)
		{
			animation.InsertKeyFrame(keys[i], (i + 1f) / (keys.Length + 1), compositor.CreateLinearEasingFunction());
		}

		animation.InsertKeyFrame(1, 1, compositor.CreateLinearEasingFunction());
		animation.Duration = TimeSpan.FromTicks((long)(milliseconds * TimeSpan.TicksPerMillisecond));
		animation.IterationCount = iterations;

		var controller = compositor.CreateAnimationController();
		controller.Pause();
		controller.Progress = progress;

		var properties = compositor.CreatePropertySet();
		properties.InsertScalar("value", -1);
		properties.StartAnimation("value", animation, controller);
		properties.TryGetScalar("value", out var value);
		return value;
	}
}
