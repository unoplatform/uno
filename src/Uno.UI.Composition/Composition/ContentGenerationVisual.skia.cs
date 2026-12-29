#nullable enable

namespace Microsoft.UI.Composition;

/// <summary>
/// A version shared by the content of many visuals, so that their owner invalidates all of them at once: the visuals
/// that follow it compare it with the version they recorded when the render walk reaches them, and record again when
/// it moved on. A visual the walk culls keeps its old recording until it is visible again.
/// </summary>
internal sealed class ContentGeneration
{
	private readonly Visual _owner;

	/// <param name="owner">The parent of the visuals that follow this generation.</param>
	internal ContentGeneration(Visual owner) => _owner = owner;

	internal int Value { get; private set; }

	/// <summary>
	/// Makes the content of every visual that follows this generation stale. The effects that
	/// <see cref="Visual.InvalidatePaint"/> has on the ancestors happen here, once for all of them; each visual drops
	/// its painted area when it records again.
	/// </summary>
	internal void Advance()
	{
		Value++;
		_owner.InvalidateParentChildrenPicture(includeSelf: true);
		_owner.InvalidateParentShadowCaches(includeSelf: true);
		_owner.CompositionTarget?.RequestNewFrame();
	}
}

/// <summary>
/// A visual whose content also goes stale when its <see cref="ContentGeneration"/> moves on. No ancestor collapses a
/// subtree that holds one into a single picture, since that would replay every such visual unculled.
/// </summary>
internal abstract class ContentGenerationVisual : Visual
{
	private readonly ContentGeneration _generation;
	private int _recordedGeneration;

	internal ContentGenerationVisual(Compositor compositor, ContentGeneration generation) : base(compositor)
	{
		_generation = generation;
		_recordedGeneration = generation.Value;
		SetFollowsContentGeneration();
	}

	private protected override void SyncContentGeneration()
	{
		if (_recordedGeneration != _generation.Value)
		{
			_recordedGeneration = _generation.Value;
			DiscardContentForNewGeneration();
		}
	}
}
