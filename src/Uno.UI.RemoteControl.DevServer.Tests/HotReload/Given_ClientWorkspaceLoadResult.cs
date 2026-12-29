using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RemoteControl.HotReload;
using Uno.UI.RemoteControl.HotReload.Messages;

namespace Uno.UI.RemoteControl.DevServer.Tests.HotReload;

/// <summary>
/// Unit tests for how <see cref="ClientHotReloadProcessor"/> records the server's workspace-load
/// result: the processor outlives a connection, so it must accept one result per connection
/// (a dev-server restart followed by a reconnect) and tolerate a result the server repeats.
/// </summary>
[TestClass]
public class Given_ClientWorkspaceLoadResult
{
	[TestMethod]
	[Description(
		"After a reconnect (the client initializes the same processor again), the new server's workspace-load "
		+ "result must be accepted, and WaitForWorkspaceLoaded must report it instead of the previous server's.")]
	[DataRow(true, false, DisplayName = "loaded, then failed on the new server")]
	[DataRow(false, true, DisplayName = "failed, then loaded on the new server")]
	[DataRow(true, true, DisplayName = "loaded on both servers")]
	public async Task When_ResultAfterReconnect_Then_AcceptedAndReported(bool firstLoaded, bool secondLoaded)
	{
		var sut = new ClientHotReloadProcessor(new StubRemoteControlClient());

		await sut.Initialize();
		await PublishWorkspaceLoadResult(sut, firstLoaded);

		await sut.Initialize();
		var publishOnSecondConnection = () => PublishWorkspaceLoadResult(sut, secondLoaded);

		await publishOnSecondConnection.Should().NotThrowAsync(
			because: "each connection is answered with its own workspace-load result");
		ResultOf(sut.WaitForWorkspaceLoaded(CancellationToken.None)).Should().Be(
			secondLoaded, because: "the current connection's result is the one that matters");
	}

	[TestMethod]
	[Description("Every reconnect starts over, not only the first one.")]
	public async Task When_ReconnectedTwice_Then_EachResultReported()
	{
		var sut = new ClientHotReloadProcessor(new StubRemoteControlClient());

		foreach (var loaded in new[] { true, false, true })
		{
			await sut.Initialize();
			sut.WaitForWorkspaceLoaded(CancellationToken.None).IsCompleted.Should().BeFalse(
				because: "this connection's server has not answered yet");

			await PublishWorkspaceLoadResult(sut, loaded);

			ResultOf(sut.WaitForWorkspaceLoaded(CancellationToken.None)).Should().Be(loaded);
		}
	}

	[TestMethod]
	[Description(
		"Between a reconnect and the new server's answer, WaitForWorkspaceLoaded must wait for that answer "
		+ "instead of returning the previous server's result.")]
	public async Task When_ReconnectedAndNoResultYet_Then_Waits()
	{
		var sut = new ClientHotReloadProcessor(new StubRemoteControlClient());
		await sut.Initialize();
		await PublishWorkspaceLoadResult(sut, workspaceInitialized: true);

		await sut.Initialize();
		var secondResult = sut.WaitForWorkspaceLoaded(CancellationToken.None);

		secondResult.IsCompleted.Should().BeFalse(because: "the new server has not loaded its workspace yet");

		await PublishWorkspaceLoadResult(sut, workspaceInitialized: false);

		ResultOf(secondResult).Should().BeFalse(because: "the wait ends with the new server's result");
	}

	[TestMethod]
	[Description(
		"Guard (passes without the fix): a caller that started waiting before any result keeps waiting across a "
		+ "reconnect and gets the first result that arrives. A connection lost before its workspace loaded must "
		+ "not strand the caller.")]
	public async Task When_WaitingAcrossReconnect_Then_GetsFirstResult()
	{
		var sut = new ClientHotReloadProcessor(new StubRemoteControlClient());
		await sut.Initialize();
		var waiter = sut.WaitForWorkspaceLoaded(CancellationToken.None);

		await sut.Initialize();
		waiter.IsCompleted.Should().BeFalse(because: "no server answered yet");
		await PublishWorkspaceLoadResult(sut, workspaceInitialized: true);

		ResultOf(waiter).Should().BeTrue(because: "the waiter must not be left on an abandoned task");
	}

	[TestMethod]
	[Description(
		"The server can send the workspace-load result twice on one connection (a synchronous workspace failure "
		+ "is reported by two code paths). The repeat must be ignored, not thrown, and the first result is kept.")]
	[DataRow(false, false, DisplayName = "same result twice")]
	[DataRow(true, false, DisplayName = "a different result the second time")]
	[DataRow(false, true, DisplayName = "a different result the second time (failed first)")]
	public async Task When_ResultRepeatedOnSameConnection_Then_FirstIsKept(bool firstLoaded, bool repeatLoaded)
	{
		var sut = new ClientHotReloadProcessor(new StubRemoteControlClient());
		await sut.Initialize();
		await PublishWorkspaceLoadResult(sut, firstLoaded);

		var repeat = () => PublishWorkspaceLoadResult(sut, repeatLoaded);

		await repeat.Should().NotThrowAsync(because: "a repeated result must not fail the frame");
		ResultOf(sut.WaitForWorkspaceLoaded(CancellationToken.None)).Should().Be(
			firstLoaded, because: "the first result on a connection wins");
	}

	[TestMethod]
	[Description(
		"When the client cannot configure the new server, that server will never answer: the result must be "
		+ "reported as not loaded instead of leaving callers waiting.")]
	public async Task When_ConfigureServerFailsAfterReconnect_Then_ReportedAsNotLoaded()
	{
		var client = new StubRemoteControlClient();
		var sut = new ClientHotReloadProcessor(client);
		await sut.Initialize();
		await PublishWorkspaceLoadResult(sut, workspaceInitialized: true);

		client.AppType = CreateAppTypeWithUnsupportedHotReloadMode();
		await sut.Initialize();

		ResultOf(sut.WaitForWorkspaceLoaded(CancellationToken.None)).Should().BeFalse(
			because: "the previous server's result no longer applies and the new one cannot arrive");
	}

	[TestMethod]
	[Description("A caller can stop waiting through the cancellation token when no server answers.")]
	public async Task When_WaitCancelled_Then_WaitEnds()
	{
		var sut = new ClientHotReloadProcessor(new StubRemoteControlClient());
		await sut.Initialize();
		using var cts = new CancellationTokenSource();
		var waiter = sut.WaitForWorkspaceLoaded(cts.Token);

		waiter.IsCompleted.Should().BeFalse(because: "no server answered yet");
		await cts.CancelAsync();

		waiter.IsCanceled.Should().BeTrue(because: "the caller asked to stop waiting");
		sut.WaitForWorkspaceLoaded(CancellationToken.None).IsCompleted.Should().BeFalse(
			because: "cancelling one wait must not complete the result for other callers");
	}

	// Fails the test instead of hanging it when the task is not completed.
	private static bool ResultOf(Task<bool> workspaceLoaded)
	{
		workspaceLoaded.IsCompletedSuccessfully.Should().BeTrue(because: "a server answered on this connection");

#pragma warning disable VSTHRD002 // Asserted completed on the line above.
		return workspaceLoaded.Result;
#pragma warning restore VSTHRD002
	}

	private static Task PublishWorkspaceLoadResult(ClientHotReloadProcessor sut, bool workspaceInitialized)
	{
		var result = new HotReloadWorkspaceLoadResult { WorkspaceInitialized = workspaceInitialized };

		return sut.ProcessFrame(Frame.Create(1, result.Scope, HotReloadWorkspaceLoadResult.Name, result));
	}

	// An application whose project configuration makes ConfigureServer throw before anything is sent.
	private static Type CreateAppTypeWithUnsupportedHotReloadMode()
	{
		var unsupportedMode = "UnoHotReloadMode=" + Convert.ToBase64String(Encoding.UTF8.GetBytes("NotAHotReloadMode"));
		var projectConfiguration = new CustomAttributeBuilder(
			typeof(ProjectConfigurationAttribute).GetConstructor([typeof(string), typeof(string[])])!,
			["App.csproj", new[] { unsupportedMode }]);

		var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("ConfiguredApp"), AssemblyBuilderAccess.Run);
		assembly.SetCustomAttribute(projectConfiguration);

		return assembly.DefineDynamicModule("ConfiguredApp").DefineType("App", TypeAttributes.Public).CreateType();
	}

	// By default AppType's assembly carries no ProjectConfigurationAttribute, so Initialize() sends nothing.
	private sealed class StubRemoteControlClient : IRemoteControlClient
	{
		public Type AppType { get; set; } = typeof(Given_ClientWorkspaceLoadResult);

		public Task SendMessage(IMessage message) => Task.CompletedTask;
	}
}
