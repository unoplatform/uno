// #define PRINT_FRAME_TIMES
#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Uno.Foundation.Logging;
using Uno.UI.Composition;
using Uno.UI.Dispatching;
using Windows.ApplicationModel.Core;
using Windows.UI;
using Windows.UI.Composition;

namespace Microsoft.UI.Composition;

public partial class Compositor
{
	private Dictionary<CompositionAnimation, ICompositionTarget> _runningAnimations = new();
	// Animations whose object isn't displayed yet: tracked once it is, as WinUI runs them from the start. Both weak, so
	// that an object dropped before being displayed is collected, with its animations.
	private readonly List<(WeakReference<CompositionAnimation> Animation, WeakReference<CompositionObject> Host)> _pendingAnimations = new();
	// Scratch collections for FindCompositionTarget, which runs for every pending animation each time a visual is attached.
	private readonly Stack<CompositionObject> _targetSearchStack = new();
	private readonly HashSet<CompositionObject> _targetSearchVisited = new();
	private Dictionary<ICompositionTarget, int> _runningTargets = new();
	private LinkedList<ColorBrushTransitionState> _backgroundTransitions = new();
#if PRINT_FRAME_TIMES
	private int _frameNumber;
#endif

	/// <summary>
	/// Whether the scene is rasterized on the CPU rather than by a GPU-backed surface.
	/// Set by the active render backend once its renderer is selected; null until then.
	/// Consulted while recording (e.g. by effect brushes to generate filters the target
	/// surface can rasterize) and temporarily overridden by RenderTargetBitmap.
	/// </summary>
	internal bool? IsSoftwareRenderer { get; set; }

	internal static bool SkipVisualTreePainting { get; set; }

	// Frame drivers are motion too, so "wait until animations settle" must cover them. Most live on the
	// CompositionTarget, which this assembly cannot name, so they are counted.
	private int _frameDriverCount;

	private CompositorFrameTickSource? _frameTicks;

	/// <summary>The frames that tick drivers with no visual of their own, such as a free-standing InteractionTracker.</summary>
	internal CompositorFrameTickSource FrameTicks => _frameTicks ??= new(this);

	internal void AddFrameDriver() => Interlocked.Increment(ref _frameDriverCount);

	internal void RemoveFrameDriver()
	{
		var count = Interlocked.Decrement(ref _frameDriverCount);
		Debug.Assert(count >= 0, "A frame driver was removed more times than it was added.");
	}

	internal bool IsAnimating => _runningAnimations.Count > 0 || Volatile.Read(ref _frameDriverCount) > 0;

	/// <summary>The timestamp of the frame being recorded, or null outside of a record.</summary>
	internal long? FrameTimestampInTicks { get; set; }

	/// <summary>The time animations evaluate against: the frame's while recording, the real clock otherwise.</summary>
	internal long AnimationTimestampInTicks => FrameTimestampInTicks ?? TimestampInTicks;

	internal void RegisterAnimation(CompositionAnimation animation, CompositionObject host)
	{
		// Feed the animation into the innermost active scoped batch so its Completed event waits
		// for the animation to actually stop instead of firing synchronously when batch.End() is
		// called.
		if (animation is KeyFrameAnimation keyFrameAnimation && _scopedBatchStack.Count > 0)
		{
			_scopedBatchStack.Peek().TrackAnimation(keyFrameAnimation);
		}

		if (!animation.IsTrackedByCompositor)
		{
			return;
		}

		RemovePendingAnimation(animation);
		if (FindCompositionTarget(host) is { } target)
		{
			TrackAnimation(animation, target);
		}
		else
		{
			_pendingAnimations.Add((new(animation), new(host)));
		}
	}

	private void TrackAnimation(CompositionAnimation animation, ICompositionTarget target)
	{
		_runningAnimations.Add(animation, target);

		if (_runningTargets.TryGetValue(target, out int count))
		{
			_runningTargets[target] = count + 1;
		}
		else
		{
			_runningTargets[target] = 1;
			target.RequestNewFrame();
		}

		if (this.Log().IsTraceEnabled())
		{
			this.Log().Trace($"Register running targets {target.GetHashCode():X8}={count} Animations={_runningAnimations.Count}");
		}
	}

	/// <summary>
	/// The target that displays <paramref name="host"/>: a visual's own, a property set's owner's, and for anything
	/// else (a brush, a geometry, a gradient stop...) the target of a visual using it.
	/// </summary>
	private ICompositionTarget? FindCompositionTarget(CompositionObject host)
	{
		var toVisit = _targetSearchStack;
		var visited = _targetSearchVisited;
		try
		{
			toVisit.Push(host);
			while (toVisit.TryPop(out var current))
			{
				if (!visited.Add(current))
				{
					continue;
				}

				var target = current switch
				{
					Visual visual => visual.CompositionTarget,
					CompositionPropertySet { Owner: Visual ownerVisual } => ownerVisual.CompositionTarget,
					_ => null,
				};

				if (target is not null)
				{
					return target;
				}

				current.AddContextsTo(toVisit);
			}

			return null;
		}
		finally
		{
			toVisit.Clear();
			visited.Clear();
		}
	}

	/// <summary>
	/// Tracks the pending animations whose object is now displayed. Called when an object starts being used, or a
	/// visual is attached.
	/// </summary>
	internal void TrackPendingAnimations()
	{
		if (_pendingAnimations.Count == 0)
		{
			return;
		}

		// Tracking an animation only requests a frame, so nothing else changes the list during this pass.
		var kept = 0;
		for (var i = 0; i < _pendingAnimations.Count; i++)
		{
			var entry = _pendingAnimations[i];
			if (!entry.Animation.TryGetTarget(out var animation) || !entry.Host.TryGetTarget(out var host))
			{
				continue;
			}

			if (FindCompositionTarget(host) is { } target)
			{
				TrackAnimation(animation, target);
			}
			else
			{
				_pendingAnimations[kept++] = entry;
			}
		}

		_pendingAnimations.RemoveRange(kept, _pendingAnimations.Count - kept);
	}

	private void RemovePendingAnimation(CompositionAnimation animation)
	{
		if (_pendingAnimations.Count > 0)
		{
			_pendingAnimations.RemoveAll(entry => !entry.Animation.TryGetTarget(out var pending) || pending == animation);
		}
	}

	internal void UnregisterAnimation(CompositionAnimation animation, CompositionObject visual)
	{
		RemovePendingAnimation(animation);

		if (animation.IsTrackedByCompositor)
		{
			if (_runningAnimations.TryGetValue(animation, out var target))
			{
				_runningAnimations.Remove(animation);

				if (_runningTargets.TryGetValue(target, out int count))
				{
					if (this.Log().IsTraceEnabled())
					{
						this.Log().Trace($"Unregister running targets {target.GetHashCode():X8}={count - 1} Animations={_runningAnimations.Count}");
					}

					if (count == 1)
					{
						_runningTargets.Remove(target);
					}
					else
					{
						_runningTargets[target] = count - 1;
					}
				}
			}
			else
			{
				if (this.Log().IsDebugEnabled())
				{
					this.Log().Debug($"Cannot unregister unknown animation");
				}
			}
		}
	}

	/// <summary>
	/// Stops the animations of a target whose host is gone. They only evaluate on that target's record, which
	/// never comes again, so they would never complete and <see cref="IsAnimating"/> would report them forever.
	/// </summary>
	internal void StopAnimations(ICompositionTarget target)
	{
		if (!_runningTargets.ContainsKey(target))
		{
			return;
		}

		foreach (var (animation, animationTarget) in _runningAnimations.ToArray())
		{
			if (animationTarget == target)
			{
				animation.Stop();
			}
		}
	}

	// Number of background (brush) transitions still tracked by the compositor. Used by runtime tests.
	internal int PendingBackgroundTransitionsCount => _backgroundTransitions.Count;

	internal void DeactivateBackgroundTransition(BorderVisual visual)
	{
		for (var current = _backgroundTransitions.First; current != null; current = current.Next)
		{
			var transition = current.Value;
			var transitionVisual = transition.Visual;

			if (transitionVisual == visual)
			{
				current.Value = transition with { IsActive = false };
				break;
			}
		}
	}

	internal void RegisterBackgroundTransition(BorderVisual visual, Color fromColor, Color toColor, TimeSpan duration)
	{
		var start = TimestampInTicks;
		var end = start + duration.Ticks;

		for (var current = _backgroundTransitions.First; current != null; current = current.Next)
		{
			var transition = current.Value;
			var transitionVisual = transition.Visual;

			if (transition.Visual == visual)
			{
				// when the background changes when already in a transition, the new transition
				// picks up from where the preexisting transition stopped UNLESS the preexisting
				// transition was inactive (i.e. an animation started during the transition.
				// In that case, just reactivate the preexisting transition.

				if (!transition.IsActive)
				{
					current.Value = transition with { IsActive = true };
					return;
				}

				fromColor = transition.CurrentColor;
				_backgroundTransitions.Remove(current);
				break;
			}
		}

		_backgroundTransitions.AddLast(new ColorBrushTransitionState(visual, fromColor, toColor, start, end, true));
	}

	internal bool TryGetEffectiveBackgroundColor(CompositionSpriteShape shape, out Color color)
	{
		foreach (var transition in _backgroundTransitions)
		{
			if (transition.Visual.IsMyBackgroundShape(shape))
			{
				if (transition.IsActive)
				{
					color = transition.CurrentColor;
					return true;
				}
				else
				{
					break;
				}
			}
		}

		color = default;
		return false;
	}

	// UNO_LOG_FRAME_PHASES=1 splits the record phase into animation-tick vs visual-walk time (benchmarking);
	// pairs with the frame-level [frame-phases] line in CompositionTarget.
	private static readonly bool _logRecordPhases =
		Environment.GetEnvironmentVariable("UNO_LOG_FRAME_PHASES") is "1" or "true";
	private static long _recAnimationTicks, _recWalkTicks;
	private static int _recPhaseFrames;

	internal void RenderRootVisual(Uno.UI.Composition.Drawing.IDrawingSession drawingSession, ContainerVisual rootVisual, DamageRegion? damage = null)
	{
		if (rootVisual is null)
		{
			throw new ArgumentNullException(nameof(rootVisual));
		}

		var target = rootVisual.CompositionTarget;
		var recPhaseT0 = _logRecordPhases ? Stopwatch.GetTimestamp() : 0;
		foreach (var (animation, animationTarget) in _runningAnimations.ToArray())
		{
			// The frame timestamp is this target's: another window's animations evaluate on their own record.
			if (animationTarget != target)
			{
				continue;
			}

			try
			{
				animation.RaiseAnimationFrame();
			}
			catch (Exception e)
			{
				// A single animation's expression must never wedge the render loop. Its failure is
				// deterministic, so stop it rather than throwing every frame and stalling rendering.
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().Error("Stopping animation after an unhandled evaluation error.", e);
				}
				animation.Stop();
			}
		}

#if PRINT_FRAME_TIMES
		var start = Stopwatch.GetTimestamp();
#endif
		var recPhaseT1 = _logRecordPhases ? Stopwatch.GetTimestamp() : 0;
		// Skip only the paint walk: animations above still tick and transitions/frame
		// re-requests below still run, so the scene stays live without producing pixels.
		if (!SkipVisualTreePainting)
		{
			rootVisual.RenderRootVisual(drawingSession, null, damage);
		}
		if (_logRecordPhases)
		{
			var recPhaseT2 = Stopwatch.GetTimestamp();
			_recAnimationTicks += recPhaseT1 - recPhaseT0;
			_recWalkTicks += recPhaseT2 - recPhaseT1;
			if (++_recPhaseFrames >= 60)
			{
				Console.WriteLine($"[record-phases] animations={_recAnimationTicks * 1000.0 / Stopwatch.Frequency / _recPhaseFrames:F1}ms walk={_recWalkTicks * 1000.0 / Stopwatch.Frequency / _recPhaseFrames:F1}ms (avg/frame, {_runningAnimations.Count} running animations)");
				_recAnimationTicks = _recWalkTicks = 0;
				_recPhaseFrames = 0;
			}
		}
#if PRINT_FRAME_TIMES
		var span = Stopwatch.GetElapsedTime(start);
		Console.WriteLine($"Rendered frame {_frameNumber++} in {span.TotalMilliseconds}ms");
#endif

		var transitionsCount = _backgroundTransitions.Count;
		for (var current = _backgroundTransitions.First; current != null;)
		{
			// Read Next before a possible Remove: Remove unlinks the node and clears its Next,
			// which would end the loop after the first finished transition.
			var next = current.Next;
			var transition = current.Value;
			var transitionVisual = transition.Visual;

			transitionVisual.InvalidatePaint();

			if (TimestampInTicks >= transition.EndTimestamp)
			{
				_backgroundTransitions.Remove(current);
			}

			current = next;
		}

		if ((target is not null && _runningTargets.ContainsKey(target)) || transitionsCount > 0)
		{
			target?.RequestNewFrame();
		}
	}

	partial void InvalidateRenderPartial(Visual visual, bool translationOnly)
	{
		visual.SetMatrixDirty(); // TODO: only invalidate matrix when specific properties are changed

		// A translation keeps the recording valid: it is made in the visual's own space and replayed under the new
		// matrix, and the paint walk damages both placements of a moved visual. SetMatrixDirty above already dropped
		// the ancestor caches holding the old placement. Scale and rotation do not qualify: brushes and geometry are
		// rasterized at the scale they are drawn under.
		if (!translationOnly)
		{
			visual.InvalidatePaint(); // TODO: only repaint when "dependent" properties are changed
		}

		visual.CompositionTarget?.RequestNewFrame();
	}
}
