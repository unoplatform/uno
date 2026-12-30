using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_System
{
	[TestClass]
	public class Given_DispatcherQueue
	{
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // https://github.com/unoplatform/uno/issues/22862
		public void When_GetForCurrentThreadFromDispatcher()
		{
			Assert.IsNotNull(DispatcherQueue.GetForCurrentThread());
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)] // Wasm does not have bg threads yet ...
		public void When_GetForCurrentThreadFromBackgroundThread()
		{
			Assert.IsNull(DispatcherQueue.GetForCurrentThread());
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_NativeDispatcherSynchronizationContext_Continuation_Scheduling()
		{
			var list = new List<int>();
			DispatcherQueue.GetForCurrentThread().TryEnqueue(DispatcherQueuePriority.High, async () =>
			{
				list.Add(1);
				await Task.Yield();
				list.Add(2);
			});
			DispatcherQueue.GetForCurrentThread().TryEnqueue(DispatcherQueuePriority.Normal, () => list.Add(3));
			await UITestHelper.WaitForIdle();
			CollectionAssert.AreEqual(new[] { 1, 3, 2 }, list);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // https://github.com/unoplatform/uno/issues/22862
		public async Task When_Enqueued_Same_Priority_Runs_In_Fifo_Order()
		{
			var queue = DispatcherQueue.GetForCurrentThread();
			var list = new List<int>();
			const int count = 50;

			for (var i = 0; i < count; i++)
			{
				var value = i;
				queue.TryEnqueue(() =>
				{
					list.Add(value);
					if (value == 0)
					{
						queue.TryEnqueue(() => list.Add(-1));
					}
				});
			}

			await UITestHelper.WaitForIdle();

			CollectionAssert.AreEqual(Enumerable.Range(0, count).Append(-1).ToArray(), list);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Self_Rescheduling_Loop_Timers_Are_Not_Starved()
		{
			// Dispatcher wake-ups must be macrotasks: a microtask-based wake-up would never let the timer run.
			var queue = DispatcherQueue.GetForCurrentThread();
			var timerFired = false;
			var hops = 0;
			const int maxHops = 100_000;
			var loopDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

			void Loop()
			{
				if (timerFired || ++hops >= maxHops)
				{
					loopDone.SetResult();
					return;
				}

				queue.TryEnqueue(Loop);
			}

			var timer = Task.Delay(20).ContinueWith(_ => timerFired = true, TaskScheduler.Default);
			queue.TryEnqueue(Loop);

			await loopDone.Task;
			await timer;

			Assert.IsTrue(hops < maxHops, $"The timer did not fire while the dispatcher loop ran ({hops} hops).");
		}
	}
}
