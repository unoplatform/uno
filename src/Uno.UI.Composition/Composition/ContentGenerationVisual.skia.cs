#nullable enable

namespace Microsoft.UI.Composition;

/// <summary>
/// A version shared by the content of many visuals, so that their owner invalidates all of them at once: the visuals
/// that follow it compare it with the version they recorded when the render walk reaches them, and record again when
/// it moved on. A visual the walk culls keeps its old recording until it is visible again.
/// </summary>
/// <remarks>
/// An advance can also make stale only the visuals from an order on (the bands from one band to the end): the generation
/// keeps the orders of its last advances, and a visual compares its own order with those it missed.
/// </remarks>
internal sealed class ContentGeneration
{
	// The orders of the last advances, by version: a visual that missed more than these records again.
	private const int History = 64;

	private readonly Visual _owner;
	private readonly int[] _fromOrders = new int[History];

	/// <param name="owner">The parent of the visuals that follow this generation.</param>
	internal ContentGeneration(Visual owner) => _owner = owner;

	internal int Value { get; private set; }

	/// <summary>
	/// Makes the content of every visual that follows this generation stale. The effects that
	/// <see cref="Visual.InvalidatePaint"/> has on the ancestors happen here, once for all of them; each visual drops
	/// its painted area when it records again.
	/// </summary>
	internal void Advance() => Advance(0);

	/// <summary>
	/// Makes the content of the visuals that follow this generation stale from <paramref name="fromOrder"/> on (see
	/// <see cref="ContentGenerationVisual.GenerationOrder"/>), in O(1) whatever their number.
	/// </summary>
	internal void Advance(int fromOrder)
	{
		Value++;
		_fromOrders[Value % History] = fromOrder;
		_owner.InvalidateParentChildrenPicture(includeSelf: true);
		_owner.InvalidateParentShadowCaches(includeSelf: true);
		_owner.CompositionTarget?.RequestNewFrame();
	}

	/// <summary>Whether a visual of <paramref name="order"/> that recorded at <paramref name="recorded"/> is stale.</summary>
	internal bool IsStale(int recorded, int order)
	{
		if (Value - recorded >= History)
		{
			return true;
		}

		for (var version = recorded + 1; version <= Value; version++)
		{
			if (_fromOrders[version % History] <= order)
			{
				return true;
			}
		}

		return false;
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

	/// <summary>Where the visual is among those of its generation, for an advance from an order on (0 for all).</summary>
	internal virtual int GenerationOrder => 0;

	private protected override void SyncContentGeneration()
	{
		if (_recordedGeneration != _generation.Value)
		{
			var stale = _generation.IsStale(_recordedGeneration, GenerationOrder);
			_recordedGeneration = _generation.Value;
			if (stale)
			{
				DiscardContentForNewGeneration();
			}
		}
	}
}
