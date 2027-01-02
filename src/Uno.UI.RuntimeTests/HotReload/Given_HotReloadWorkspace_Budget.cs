#if HAS_UNO
#nullable enable

using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Uno.Testing;

namespace Uno.UI.RuntimeTests.Tests.HotReload;

[TestClass]
public class Given_HotReloadWorkspace_Budget
{
	[TestMethod]
	public void When_Harness_Budget_Then_It_Outlives_Build_And_App()
	{
		// [Timeout] bounds [TestInitialize] (the build) and the body (the app) separately. The harness only abandons
		// a step, so each step has to run out of its own budget first for its process to be killed.
		var harnessBudget = TimeSpan.FromMilliseconds(
			typeof(Given_HotReloadWorkspace)
				.GetMethod(nameof(Given_HotReloadWorkspace.When_HotReloadScenario))!
				.GetCustomAttribute<TimeoutAttribute>()!
				.Timeout);

		Assert.IsTrue(Given_HotReloadWorkspace.BuildTimeout < harnessBudget, $"Build: {Given_HotReloadWorkspace.BuildTimeout}, harness: {harnessBudget}");
		Assert.IsTrue(Given_HotReloadWorkspace.TestAppTimeout < harnessBudget, $"App: {Given_HotReloadWorkspace.TestAppTimeout}, harness: {harnessBudget}");
	}

	[TestMethod]
	public async Task When_Run_Outlives_Budget_Then_Failure_Is_Not_Retryable()
	{
		var failure = await Assert.ThrowsExactlyAsync<NonRetryableTestFailureException>(
			() => Given_HotReloadWorkspace.RunWithinBudget(
				async ct =>
				{
					await Task.Delay(Timeout.Infinite, ct);
					return "unreachable";
				},
				TimeSpan.FromMilliseconds(50),
				() => "wedged"));

		Assert.AreEqual("wedged", failure.Message);
	}

	[TestMethod]
	public async Task When_Run_Cancels_Itself_Then_Cancellation_Propagates()
	{
		await Assert.ThrowsExactlyAsync<OperationCanceledException>(
			() => Given_HotReloadWorkspace.RunWithinBudget<string>(
				_ => throw new OperationCanceledException(),
				TimeSpan.FromMinutes(1),
				() => "wedged"));
	}

	[TestMethod]
	public async Task When_Run_Completes_Within_Budget_Then_Result_Is_Returned()
	{
		var result = await Given_HotReloadWorkspace.RunWithinBudget(
			_ => Task.FromResult("done"),
			TimeSpan.FromMinutes(1),
			() => "wedged");

		Assert.AreEqual("done", result);
	}
}
#endif
