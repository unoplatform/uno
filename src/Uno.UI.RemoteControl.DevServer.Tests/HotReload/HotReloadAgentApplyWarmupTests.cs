using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Uno.UI.RemoteControl.HotReload.MetadataUpdater;

namespace Uno.UI.RemoteControl.DevServer.Tests.HotReload;

/// <summary>
/// Guards the load-context warm-up run before each delta is applied (issue #27699); see specs/062-hotreload-apply-alc-resolve-warmup.
/// </summary>
[TestClass]
public class HotReloadAgentApplyWarmupTests
{
	private const string WarmupLogPrefix = "log:Load context warm-up";

	[TestMethod]
	public void When_DeltaAppliedToAssemblyInCustomContext_Then_ContextResolvesReferenceBeforeApply()
	{
		var events = new List<string>();
		var context = new RecordingLoadContext(events, throwOnLoad: false);
		using var agent = new HotReloadAgent(message => events.Add("log:" + message));
		try
		{
			var assembly = context.LoadFromAssemblyPath(typeof(HotReloadAgent).Assembly.Location);

			agent.ApplyDeltas(assembly, new[] { CreateDelta() });

			var loadIndex = events.FindIndex(e => e.StartsWith("load:", StringComparison.Ordinal));
			loadIndex.Should().BeGreaterThanOrEqualTo(0, "the agent must resolve a reference through the assembly's own load context");
			var applyLogIndex = events.FindIndex(e => e.StartsWith("log:", StringComparison.Ordinal) && !e.StartsWith(WarmupLogPrefix, StringComparison.Ordinal));
			applyLogIndex.Should().BeGreaterThan(loadIndex, "the warm-up must run before ApplyUpdate, whose outcome is the next log line");
		}
		finally
		{
			context.Unload();
		}
	}

	[TestMethod]
	public void When_TwoDeltasApplied_Then_ContextResolvesBeforeEach()
	{
		var events = new List<string>();
		var context = new RecordingLoadContext(events, throwOnLoad: false);
		using var agent = new HotReloadAgent(message => events.Add("log:" + message));
		try
		{
			var assembly = context.LoadFromAssemblyPath(typeof(HotReloadAgent).Assembly.Location);

			agent.ApplyDeltas(assembly, new[] { CreateDelta() });
			agent.ApplyDeltas(assembly, new[] { CreateDelta() });

			events.Count(e => e.StartsWith("load:", StringComparison.Ordinal)).Should().Be(2,
				"a shared reference is not cached in the context, so every warm-up reaches its Load");
		}
		finally
		{
			context.Unload();
		}
	}

	[TestMethod]
	public void When_WarmupRuns_Then_ResolvedReferenceIsLoadedInDefaultContext()
	{
		var events = new List<string>();
		var context = new RecordingLoadContext(events, throwOnLoad: false);
		try
		{
			var assembly = context.LoadFromAssemblyPath(typeof(HotReloadAgent).Assembly.Location);

			var warmed = HotReloadAgent.TryWarmUpLoadContext(assembly, _ => { });

			warmed.Should().BeTrue();
			var resolvedName = events.Single(e => e.StartsWith("load:", StringComparison.Ordinal))["load:".Length..];
			AssemblyLoadContext.Default.Assemblies.Should().Contain(a => a.GetName().Name == resolvedName,
				"resolving an already-loaded shared reference never loads a new assembly");
		}
		finally
		{
			context.Unload();
		}
	}

	[TestMethod]
	public void When_AssemblyInDefaultContext_Then_NoWarmup()
	{
		var assembly = typeof(HotReloadAgentApplyWarmupTests).Assembly;

		var warmed = HotReloadAgent.TryWarmUpLoadContext(assembly, _ => { });

		warmed.Should().BeFalse("the default context resolves already-loaded references natively");
	}

	[TestMethod]
	public void When_WarmupThrows_Then_FailureLoggedAndDeltaStillApplied()
	{
		var events = new List<string>();
		var context = new RecordingLoadContext(events, throwOnLoad: true);
		using var agent = new HotReloadAgent(message => events.Add("log:" + message));
		try
		{
			var assembly = context.LoadFromAssemblyPath(typeof(HotReloadAgent).Assembly.Location);

			agent.ApplyDeltas(assembly, new[] { CreateDelta() });

			events.Should().Contain(e => e.StartsWith(WarmupLogPrefix + " before applying", StringComparison.Ordinal) && e.Contains("failed: ", StringComparison.Ordinal) && e.Contains("Exception:", StringComparison.Ordinal),
				"a warm-up failure is logged with its exception type");
			events.Should().Contain(e => e.StartsWith("log:", StringComparison.Ordinal) && !e.StartsWith(WarmupLogPrefix, StringComparison.Ordinal) && !e.Contains("load failure for the test", StringComparison.Ordinal),
				"ApplyUpdate is still attempted after a failed warm-up");
		}
		finally
		{
			context.Unload();
		}
	}

	private static UpdateDelta CreateDelta()
		=> new()
		{
			ModuleId = Guid.NewGuid(),
			MetadataDelta = Array.Empty<byte>(),
			ILDelta = Array.Empty<byte>(),
		};

	private sealed class RecordingLoadContext(List<string> events, bool throwOnLoad)
		: AssemblyLoadContext(nameof(HotReloadAgentApplyWarmupTests), isCollectible: true)
	{
		protected override Assembly? Load(AssemblyName assemblyName)
		{
			events.Add("load:" + assemblyName.Name);
			if (throwOnLoad)
			{
				throw new InvalidProgramException("load failure for the test");
			}

			return null;
		}
	}
}
