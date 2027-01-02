using Microsoft.CodeAnalysis;
using Uno.HotReload.Diffing;

namespace Uno.HotReload.Tests.TestUtils;

/// <summary>An <see cref="ISolutionUpdater"/> whose update is the given delegate.</summary>
internal sealed class DelegateSolutionUpdater(Func<Solution, SolutionUpdateResult> update) : ISolutionUpdater
{
	public ValueTask<SolutionUpdateResult> UpdateAsync(Solution solution, ChangeSet changeSet, CancellationToken ct)
		=> ValueTask.FromResult(update(solution));
}
