using System;

namespace Microsoft.UI.Xaml.Media.Animation;

#if __SKIA__
[global::Uno.NotImplemented]
#endif
public partial class RepositionThemeAnimation : Timeline, ITimeline
{
	// RepositionThemeAnimation is currently not implemented.
	// But we need to call OnCompleted() so that whenever RepositionThemeAnimation is
	// included in a Storyboard, we want to allow the Storyboard to fire Completed event
	// This is important especially when RepositionThemeAnimation is part of a transition Storyboard.
	// Visual state setters aren't executed unless the transition is completed.
	void ITimeline.Begin() => OnCompleted();

	// It ends at once and applies nothing, so there is nothing to stop, pause, move or fill afterwards.
	void ITimeline.Stop()
	{
	}

	void ITimeline.Pause()
	{
	}

	void ITimeline.Resume()
	{
	}

	void ITimeline.Seek(TimeSpan offset)
	{
	}

	void ITimeline.SeekAlignedToLastTick(TimeSpan offset)
	{
	}

	void ITimeline.SkipToFill()
	{
	}

	void ITimeline.Deactivate()
	{
	}
}
