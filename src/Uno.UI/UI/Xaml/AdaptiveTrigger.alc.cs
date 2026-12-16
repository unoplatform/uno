#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Uno.Foundation.Logging;
using Uno.UI.Xaml.Core;
using Windows.Foundation;

namespace Microsoft.UI.Xaml;

partial class AdaptiveTrigger
{
	// Immutable holder for a scoped override value (ConditionalWeakTable values must be reference
	// types). Updates replace the holder so the lock-free read path always sees a consistent Size.
	private sealed class ScopedSizeOverride
	{
		public ScopedSizeOverride(Size size) => Size = size;

		public Size Size { get; }
	}

	// Weakly keyed by the ALC so a scoped override can never keep a collectible guest context alive.
	private static readonly ConditionalWeakTable<AssemblyLoadContext, ScopedSizeOverride> _scopedWindowSizeOverrides = new();

	// Guards writers only — set/clear/unload, all cold control-plane paths. The per-evaluation read
	// path (GetEffectiveWindowSizeOverride) is deliberately lock-free.
	private static readonly object _scopedOverridesGate = new();

	// One WeakReference per ALC, shared by every trigger's owner cache, so re-resolution after
	// list-recycling detach/attach cycles doesn't allocate a fresh weak GC handle per trigger.
	private static readonly ConditionalWeakTable<AssemblyLoadContext, WeakReference<AssemblyLoadContext>> _sharedAlcWeakReferences = new();

	// Fast-path gate: while false (no scoped override anywhere in the process), triggers never walk
	// their ancestry nor touch the table — single-ALC apps pay one volatile read per evaluation.
	// Can stay latched true if an ALC unloads between the IsUnloadInitiated check and the Unloading
	// subscription (the weak entry is still collected) — a perf-only cost, never a correctness one.
	private static volatile bool _hasScopedWindowSizeOverrides;

	internal static bool HasScopedWindowSizeOverrides => _hasScopedWindowSizeOverrides;

	// Sentinel for "resolved, no secondary-ALC owner" so the ancestor walk runs at most once per attach.
	private static readonly object _noSecondaryAlc = new();

	// null = unresolved | _noSecondaryAlc | WeakReference<AssemblyLoadContext>. Weak so a trigger
	// instance leaked past its guest app's unload can never root the collectible ALC. Reset on
	// detach AND attach (ResetOwnerAlcCache): re-parenting can move the trigger across an ALC
	// boundary, and a pre-parenting evaluation may have cached "no ALC".
	private object? _ownerAlcCache;

	private void ResetOwnerAlcCache() => _ownerAlcCache = null;

	/// <summary>
	/// Overrides the size used by <see cref="AdaptiveTrigger"/>s owned by elements originating from
	/// <paramref name="assemblyLoadContext"/> — those whose nearest ancestor typed in a non-default
	/// load context belongs to it. Passing a <c>null</c> size clears that scoped override.
	/// </summary>
	/// <remarks>
	/// Uno-specific host-extensibility hook complementing the global <c>SetWindowSizeOverride(Size?)</c>
	/// overload: a host that loads a guest app into its own <c>AssemblyLoadContext</c> can simulate a
	/// form factor for the guest's triggers without affecting its own UI. A scoped override takes
	/// precedence over the global override for the triggers it applies to; nested contexts resolve
	/// to the innermost one. Triggers whose ancestry contains no guest-typed element — content built
	/// solely from shared framework types, including popup and flyout subtrees re-parented under the
	/// host's popup root — cannot be attributed and fall back to the global override. The association
	/// is weak: it never keeps a collectible context alive, and is dropped automatically when the
	/// context unloads. Call it on the UI thread: it synchronously re-evaluates every live trigger.
	/// </remarks>
	/// <param name="size">The simulated window size, or <c>null</c> to clear the scoped override.</param>
	/// <param name="assemblyLoadContext">The load context whose triggers the override applies to.</param>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static void SetWindowSizeOverride(Size? size, AssemblyLoadContext assemblyLoadContext)
	{
		ArgumentNullException.ThrowIfNull(assemblyLoadContext);
		if (ReferenceEquals(assemblyLoadContext, AssemblyLoadContext.Default))
		{
			throw new ArgumentException(
				"The default AssemblyLoadContext cannot be used as an override scope; use SetWindowSizeOverride(Size?) for a process-wide override.",
				nameof(assemblyLoadContext));
		}

		lock (_scopedOverridesGate)
		{
			var hasExisting = _scopedWindowSizeOverrides.TryGetValue(assemblyLoadContext, out var existing);

			if (size is { } newSize)
			{
				if (hasExisting)
				{
					if (existing!.Size == newSize)
					{
						return;
					}

					// Replace rather than mutate: GetEffectiveWindowSizeOverride reads lock-free.
					_scopedWindowSizeOverrides.AddOrUpdate(assemblyLoadContext, new ScopedSizeOverride(newSize));
				}
				else
				{
					// A post-Unloading entry could never self-clean (the event won't fire again) and
					// would silently never apply while latching the scoped-resolution path on for good.
					if (AlcStateHelper.IsUnloadInitiated(assemblyLoadContext, valueIfUnknown: false))
					{
						if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Warning))
						{
							typeof(AdaptiveTrigger).Log().Warn(
								$"Ignoring window-size override for ALC '{assemblyLoadContext.Name}': its unload has already been initiated");
						}

						return;
					}

					_scopedWindowSizeOverrides.Add(assemblyLoadContext, new ScopedSizeOverride(newSize));
					if (assemblyLoadContext.IsCollectible)
					{
						// Self-cleaning even if the host never clears the override: drop the entry (and
						// restore the fast path) when the guest context unloads. Symmetric with the
						// unsubscriptions on the clearing paths, so at most one subscription exists.
						assemblyLoadContext.Unloading += OnScopedOverrideAlcUnloading;
					}
				}

				_hasScopedWindowSizeOverrides = true;
			}
			else
			{
				if (!hasExisting)
				{
					return;
				}

				_scopedWindowSizeOverrides.Remove(assemblyLoadContext);
				if (assemblyLoadContext.IsCollectible)
				{
					assemblyLoadContext.Unloading -= OnScopedOverrideAlcUnloading;
				}

				RecomputeHasScopedOverrides();
			}
		}

		if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Debug))
		{
			typeof(AdaptiveTrigger).Log().Debug(
				$"Window-size override {(size is { } s ? $"set to {s}" : "cleared")} for ALC '{assemblyLoadContext.Name}'");
		}

		if (global::Uno.UI.Dispatching.NativeDispatcher.Main.HasThreadAccess)
		{
			WindowSizeOverrideChanged?.Invoke(null, EventArgs.Empty);
		}
		else
		{
			if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Warning))
			{
				typeof(AdaptiveTrigger).Log().Warn("SetWindowSizeOverride was called off the UI thread; triggers are re-evaluated on the UI thread instead.");
			}

			RaiseWindowSizeOverrideChangedOnUIThread();
		}
	}

	/// <summary>
	/// Removes the scoped override of <paramref name="dyingAlc"/> or, when it is unknown, those of every
	/// unloading ALC. Called from <c>Application.CleanupNonDefaultAlcCaches</c> during guest teardown, as a
	/// backstop to the per-ALC <c>Unloading</c> subscription.
	/// </summary>
	internal static void ClearScopedWindowSizeOverridesForNonDefaultAlc(AssemblyLoadContext? dyingAlc)
	{
		List<AssemblyLoadContext>? toRemove = null;
		lock (_scopedOverridesGate)
		{
			foreach (var (alc, _) in _scopedWindowSizeOverrides)
			{
				// Never strip a live sibling guest's override.
				if (dyingAlc is not null
					? ReferenceEquals(alc, dyingAlc)
					: AlcStateHelper.IsUnloadInitiated(alc, valueIfUnknown: false))
				{
					(toRemove ??= new()).Add(alc);
				}
			}

			if (toRemove is not null)
			{
				foreach (var alc in toRemove)
				{
					_scopedWindowSizeOverrides.Remove(alc);
					if (alc.IsCollectible)
					{
						alc.Unloading -= OnScopedOverrideAlcUnloading;
					}
				}

				RecomputeHasScopedOverrides();
			}
		}

		if (toRemove is not null)
		{
			if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Debug))
			{
				typeof(AdaptiveTrigger).Log().Debug(
					$"Scoped window-size overrides dropped for {toRemove.Count} unloading ALC(s) during application cleanup");
			}

			// Same reason as the Unloading path: still-live guest triggers must not stay frozen at
			// the simulated size once their scope is gone.
			RaiseWindowSizeOverrideChangedOnUIThread();
		}
	}

	private static void OnScopedOverrideAlcUnloading(AssemblyLoadContext alc)
	{
		// May run on the caller's thread OR the finalizer thread (GC-initiated unload of a dropped
		// collectible ALC) — an escaping exception there is process-fatal, so contain everything.
		try
		{
			bool removed;
			lock (_scopedOverridesGate)
			{
				removed = _scopedWindowSizeOverrides.TryGetValue(alc, out _);
				if (removed)
				{
					_scopedWindowSizeOverrides.Remove(alc);
					RecomputeHasScopedOverrides();
				}
			}

			if (!removed)
			{
				return;
			}

			if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Debug))
			{
				typeof(AdaptiveTrigger).Log().Debug($"Scoped window-size override dropped for unloading ALC '{alc.Name}'");
			}

			// Guest triggers can still be live when unload is initiated before the guest tree is
			// detached (the wrong-order host case); without a re-evaluation they'd stay frozen in the
			// simulated-size state. Re-evaluate on the UI thread — never from here directly, as this
			// can run on an arbitrary or finalizer thread.
			RaiseWindowSizeOverrideChangedOnUIThread();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Warning))
			{
				typeof(AdaptiveTrigger).Log().Warn($"Failure while handling the unload of ALC '{alc.Name}'", ex);
			}
		}
	}

	private static void RaiseWindowSizeOverrideChangedOnUIThread()
	{
		// Contained: when this runs enqueued (or on the finalizer thread), an escaping subscriber
		// exception would surface as an unhandled dispatcher exception with no ALC-unload context.
		static void RaiseChanged()
		{
			try
			{
				WindowSizeOverrideChanged?.Invoke(null, EventArgs.Empty);
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Warning))
				{
					typeof(AdaptiveTrigger).Log().Warn("Failed to re-evaluate adaptive triggers after a scoped window-size override was dropped", ex);
				}
			}
		}

		if (global::Uno.UI.Dispatching.NativeDispatcher.Main.HasThreadAccess)
		{
			RaiseChanged();
		}
		else
		{
			global::Uno.UI.Dispatching.NativeDispatcher.Main.Enqueue(static () => RaiseChanged());
		}
	}

	// Invoked under _scopedOverridesGate.
	private static void RecomputeHasScopedOverrides()
	{
		foreach (var _ in _scopedWindowSizeOverrides)
		{
			_hasScopedWindowSizeOverrides = true;
			return;
		}

		_hasScopedWindowSizeOverrides = false;
	}

	private Size? GetEffectiveWindowSizeOverride()
	{
		if (_hasScopedWindowSizeOverrides
			&& ResolveOwnerAssemblyLoadContext() is { } ownerAlc
			&& _scopedWindowSizeOverrides.TryGetValue(ownerAlc, out var scoped))
		{
			return scoped.Size;
		}

		return _windowSizeOverride;
	}

	private AssemblyLoadContext? ResolveOwnerAssemblyLoadContext()
	{
		if (_ownerAlcCache is WeakReference<AssemblyLoadContext> weak)
		{
			if (weak.TryGetTarget(out var cached))
			{
				return cached;
			}

			// The cached ALC was collected (its tree is gone); re-resolve against the current ancestry.
			_ownerAlcCache = null;
		}
		else if (ReferenceEquals(_ownerAlcCache, _noSecondaryAlc))
		{
			return null;
		}

		// Walk up from the trigger (VisualState → VisualStateGroup → owner element → ancestors) to the
		// nearest node whose type comes from a non-default ALC. The owner element itself is typically a
		// shared framework type (Grid, Border) from the default ALC, while a hosted guest app's pages
		// are types loaded in the guest ALC — nearest hit wins so nested hosts resolve to the innermost
		// guest. Runs once per attach (cached) and only while a scoped override exists.
		for (var node = (object)this; node is DependencyObject current; node = current.GetParent())
		{
			if (AssemblyLoadContext.GetLoadContext(node.GetType().Assembly) is { } alc
				&& !ReferenceEquals(alc, AssemblyLoadContext.Default))
			{
				_ownerAlcCache = _sharedAlcWeakReferences.GetValue(alc, static a => new WeakReference<AssemblyLoadContext>(a));

				if (!_scopedWindowSizeOverrides.TryGetValue(alc, out _))
				{
					if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Debug))
					{
						typeof(AdaptiveTrigger).Log().Debug(
							$"AdaptiveTrigger attributed to ALC '{alc.Name}' via ancestor '{node.GetType().Name}', which has no scoped window-size override; the global override applies");
					}
				}
				else if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Trace))
				{
					typeof(AdaptiveTrigger).Log().Trace($"AdaptiveTrigger attributed to ALC '{alc.Name}' via ancestor '{node.GetType().Name}'");
				}

				return alc;
			}
		}

		_ownerAlcCache = _noSecondaryAlc;

		if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Trace))
		{
			typeof(AdaptiveTrigger).Log().Trace(
				"AdaptiveTrigger has no ancestor typed in a non-default AssemblyLoadContext; scoped window-size overrides will not apply to it");
		}

		return null;
	}
}
