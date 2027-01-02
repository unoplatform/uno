using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Uno.HotReload.Diffing;

namespace Uno.HotReload.Tests.TestUtils;

/// <summary>An <see cref="IChangesDetector"/> that reports every file as ignored.</summary>
internal sealed class NoChangesDetector : IChangesDetector
{
	public ValueTask<ChangeSet> DiscoverChangesAsync(Solution solution, ImmutableHashSet<string> files, CancellationToken ct)
		=> ValueTask.FromResult(ChangeSet.IgnoreAll([]));
}
