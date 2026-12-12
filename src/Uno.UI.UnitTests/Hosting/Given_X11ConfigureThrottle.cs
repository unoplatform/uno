using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.X11;

namespace Uno.UI.Tests.Hosting;

/// <summary>
/// Tests for <see cref="X11ConfigureThrottle.GetRemainingFrameInterval"/>, the pure part of the
/// configure-event throttle used to coalesce resize/move notifications onto frame boundaries.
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
	public void When_EventsArriveAtZeroFiveAndSeventeen_Then_ConfigureCallbacksAreFrameSpaced()
	{
		const double firstConfigureTime = 0;
		const double secondEventTime = 5;
		const double thirdEventTime = 17;

		var secondDelay = X11ConfigureThrottle.GetRemainingFrameInterval(FrameIntervalMs, secondEventTime - firstConfigureTime);
		var secondConfigureTime = secondEventTime + secondDelay.TotalMilliseconds;
		var thirdDelay = X11ConfigureThrottle.GetRemainingFrameInterval(FrameIntervalMs, thirdEventTime - secondConfigureTime);
		var thirdConfigureTime = thirdEventTime + thirdDelay.TotalMilliseconds;

		Assert.AreEqual(FrameIntervalMs, secondConfigureTime - firstConfigureTime, Tolerance);
		Assert.AreEqual(FrameIntervalMs, thirdConfigureTime - secondConfigureTime, Tolerance);
	}
}
