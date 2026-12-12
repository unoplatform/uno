using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Uno.UI.Tests.Foundation
{
	[UITestClass]
	public class Given_AsyncOperation
	{
		[TestMethod]
		public async Task When_Completed_Handler_Throws_Then_Operation_Stays_Completed()
		{
			var work = new TaskCompletionSource<int>();
			var operation = new AsyncOperation<int>((ct, _) => work.Task);
			var statuses = new List<AsyncStatus>();
			operation.Completed = (_, status) =>
			{
				statuses.Add(status);
				throw new InvalidOperationException("Thrown by the handler");
			};

			work.SetResult(42);
			await IgnoreHandlerException(operation.Task);

			CollectionAssert.AreEqual(new[] { AsyncStatus.Completed }, statuses);
			Assert.AreEqual(AsyncStatus.Completed, operation.Status);
			Assert.IsNull(operation.ErrorCode);
		}

		[TestMethod]
		public async Task When_Action_Completed_Handler_Throws_Then_Action_Stays_Completed()
		{
			var work = new TaskCompletionSource();
			var action = AsyncAction.FromTask(ct => work.Task);
			var statuses = new List<AsyncStatus>();
			action.Completed = (_, status) =>
			{
				statuses.Add(status);
				throw new InvalidOperationException("Thrown by the handler");
			};

			work.SetResult();
			await IgnoreHandlerException(action.Task);

			CollectionAssert.AreEqual(new[] { AsyncStatus.Completed }, statuses);
			Assert.AreEqual(AsyncStatus.Completed, action.Status);
			Assert.IsNull(action.ErrorCode);
		}

		private static async Task IgnoreHandlerException(Task task)
		{
			try
			{
				await task;
			}
			catch (InvalidOperationException)
			{
			}
		}
	}
}
