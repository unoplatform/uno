using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.X11;

namespace Uno.UI.Tests.Hosting;

/// <summary>
/// Tests for <see cref="X11ConfigureThrottle"/>, the pure part of the configure-event
/// throttle used to coalesce resize/move notifications onto frame boundaries.
/// </summary>
[UITestClass]
public class Given_X11ConfigureThrottle
{
	private const double Tolerance = 0.0001;
	private const double FrameIntervalMs = 1000.0 / 60.0;

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26161")]
	public void When_ElapsedIsInsideFrame_Then_ReturnsRemainingFrameTime()
	{
		var result = X11ConfigureThrottle.GetRemainingFrameInterval(FrameIntervalMs, elapsedMs: 10);

		Assert.AreEqual(FrameIntervalMs - 10, result.TotalMilliseconds, Tolerance);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26161")]
	public void When_NoTimeHasElapsed_Then_ReturnsFullFrameInterval()
	{
		var result = X11ConfigureThrottle.GetRemainingFrameInterval(FrameIntervalMs, elapsedMs: 0);

		Assert.AreEqual(FrameIntervalMs, result.TotalMilliseconds, Tolerance);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26161")]
	public void When_FrameBoundaryHasPassed_Then_ClampsToSmallPositiveDelay()
	{
		var result = X11ConfigureThrottle.GetRemainingFrameInterval(FrameIntervalMs, elapsedMs: 17);

		Assert.AreEqual(TimeSpan.FromMilliseconds(1), result);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26161")]
	public void When_FrameIntervalHasElapsedSinceLastConfigure_Then_RunsImmediately()
	{
		var decision = X11ConfigureThrottle.GetScheduleDecision(FrameIntervalMs, nowMs: 17, lastConfigureTimeMs: 0);

		Assert.IsTrue(decision.RunImmediately);
		Assert.AreEqual(TimeSpan.Zero, decision.TimerInterval);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26161")]
	public void When_ConfigureTimeIsStampedAtCallback_Then_EventAtSeventeenWaitsForNextFrame()
	{
		var secondDecision = X11ConfigureThrottle.GetScheduleDecision(FrameIntervalMs, nowMs: 5, lastConfigureTimeMs: 0);
		var thirdDecision = X11ConfigureThrottle.GetScheduleDecision(FrameIntervalMs, nowMs: 17, lastConfigureTimeMs: 16.6666667);
		var eventTimeDecision = X11ConfigureThrottle.GetScheduleDecision(FrameIntervalMs, nowMs: 17, lastConfigureTimeMs: 5);

		Assert.IsFalse(secondDecision.RunImmediately);
		Assert.AreEqual(11.6666667, secondDecision.TimerInterval.TotalMilliseconds, Tolerance);
		Assert.IsFalse(thirdDecision.RunImmediately);
		Assert.AreEqual(16.3333333, thirdDecision.TimerInterval.TotalMilliseconds, Tolerance);
		Assert.AreEqual(4.6666667, eventTimeDecision.TimerInterval.TotalMilliseconds, Tolerance);
	}
}
