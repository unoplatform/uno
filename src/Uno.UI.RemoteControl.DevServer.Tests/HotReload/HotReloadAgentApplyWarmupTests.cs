using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Uno.UI.RemoteControl.HotReload.MetadataUpdater;

namespace Uno.UI.RemoteControl.DevServer.Tests.HotReload;

/// <summary>
/// Guards the load-context warm-up the agent runs before each MetadataUpdater.ApplyUpdate (issue #27699,
/// specs/062-hotreload-apply-alc-resolve-warmup). On Mono, managed code compiled during an apply moves the
/// applying thread back to the previous generation, so a nested class added by the delta can lose its
/// enclosing type. Resolving a reference through the target's load context before the apply keeps that
/// context's managed Load path compiled.
/// </summary>
[TestClass]
public class HotReloadAgentApplyWarmupTests
{
	[TestMethod]
	public void When_DeltaAppliedToAssemblyInCustomContext_Then_ContextResolvesReferenceBeforeApply()
	{
		var events = new List<string>();
		var context = new RecordingLoadContext(events, throwOnLoad: false);
		try
		{
			var assembly = context.LoadFromAssemblyPath(typeof(HotReloadAgent).Assembly.Location);
			var firstReference = assembly.GetReferencedAssemblies()[0].Name;
			var agent = new HotReloadAgent(message => events.Add("log:" + message));

			agent.ApplyDeltas(assembly, new[] { CreateDelta() });

			var loadIndex = events.IndexOf("load:" + firstReference);
			loadIndex.Should().BeGreaterThanOrEqualTo(0, "the agent must resolve a reference through the assembly's own load context");
			var applyFailureIndex = events.FindIndex(e => e.StartsWith("log:", StringComparison.Ordinal) && e.Contains(nameof(InvalidOperationException)));
			applyFailureIndex.Should().BeGreaterThan(loadIndex, "the warm-up must run before ApplyUpdate, which fails here because the test assembly is not editable");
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
		try
		{
			var assembly = context.LoadFromAssemblyPath(typeof(HotReloadAgent).Assembly.Location);
			var agent = new HotReloadAgent(message => events.Add("log:" + message));

			agent.ApplyDeltas(assembly, new[] { CreateDelta() });

			events.Should().Contain(e => e.StartsWith("log:", StringComparison.Ordinal) && e.Contains("warm", StringComparison.OrdinalIgnoreCase),
				"a warm-up failure is logged");
			events.Should().Contain(e => e.StartsWith("log:", StringComparison.Ordinal) && e.Contains(nameof(InvalidOperationException)),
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
