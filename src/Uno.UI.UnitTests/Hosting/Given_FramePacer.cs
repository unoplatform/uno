using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.Hosting;

namespace Uno.UI.Tests.Hosting;

[UITestClass]
public class Given_FramePacer
{
	[TestMethod]
	public void When_Frame_Requested_After_Dispose_Then_Ignored()
	{
		var elapsed = 0;
		var pacer = new FramePacer(60, () => Interlocked.Increment(ref elapsed));
		pacer.Dispose();

		pacer.RequestFrame();
		pacer.UpdateTargetFps(30);

		Thread.Sleep(100);
		Assert.AreEqual(0, elapsed);
	}

	[TestMethod]
	public async Task When_Disposed_While_Frames_Requested_From_Another_Thread_Then_No_Exception()
	{
		// X11 delivers Expose (-> RequestFrame) on its event thread while the window closes (-> Dispose) on another.
		for (var i = 0; i < 200; i++)
		{
			var pacer = new FramePacer(1000, () => { });
			using var started = new ManualResetEventSlim();
			var requester = Task.Run(() =>
			{
				started.Set();
				for (var j = 0; j < 1000; j++)
				{
					pacer.RequestFrame();
				}
			});

			started.Wait();
			pacer.Dispose();
			await requester;
		}
	}

	[TestMethod]
	public void When_Disposed_During_Callback_Then_Waits_For_It()
	{
		// Hosts dispose the event the callback sets right after the pacer, so no callback may outlive Dispose.
		using var callbackStarted = new ManualResetEventSlim();
		using var releaseCallback = new ManualResetEventSlim();
		using var disposeStarted = new ManualResetEventSlim();
		var pacer = new FramePacer(60, () =>
		{
			callbackStarted.Set();
			releaseCallback.Wait(TimeSpan.FromSeconds(10));
		});

		pacer.RequestFrame();
		Assert.IsTrue(callbackStarted.Wait(TimeSpan.FromSeconds(10)));

		Thread disposeThread = new(() =>
		{
			disposeStarted.Set();
			pacer.Dispose();
		})
		{ IsBackground = true };
		disposeThread.Start();

		try
		{
			Assert.IsTrue(disposeStarted.Wait(TimeSpan.FromSeconds(10)));
			Assert.IsFalse(disposeThread.Join(200), "Dispose returned while the callback was still running.");
		}
		finally
		{
			releaseCallback.Set();
			disposeThread.Join(TimeSpan.FromSeconds(10));
		}

		Assert.IsFalse(disposeThread.IsAlive, "Dispose did not return after the callback completed.");
	}
}
