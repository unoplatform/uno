#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using DirectUI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;
using Uno.UI.Dispatching;
using Uno.UI.Helpers;
using Uno.UI.Hosting;

namespace Microsoft.UI.Xaml.Media;

public partial class CompositionTarget
{
	internal static (bool invertNativeElementClipPath, bool applyScalingToNativeElementClipPath) FrameRenderingOptions { get; set; } = (false, true);

	/// <summary>
	/// Set by a host that masks each native element on its own: each recorded frame then also carries every native
	/// element's own visible area, handed to the host with the frame in <see cref="PresentedNativeElementRegions"/>.
	/// </summary>
	internal static bool CollectNativeElementRegions { get; set; }

	// Only read and set from the native rendering thread, like the clip geometry fields below.
	private FrameHold? _presentedRegionsFrame;
	private float _presentedRegionsScale;
	private List<(Visual Visual, IGeometry Region)>? _presentedNativeElementRegions;

	/// <summary>
	/// Releases the areas of the last present. For a host closing its window, once its presenting thread has stopped.
	/// </summary>
	internal void ReleasePresentedNativeElementRegions()
	{
		if (_presentedNativeElementRegions is { } presented)
		{
			foreach (var (_, region) in presented)
			{
				region.Release();
			}
		}

		_presentedNativeElementRegions = null;
		_presentedRegionsFrame = null;
		PresentedNativeElementRegions = null;
	}

	/// <summary>
	/// The native element areas of the frame the last <see cref="OnNativePlatformFrameRequested"/> presented, scaled as
	/// its returned clip is, or null when that call presented no frame or <see cref="CollectNativeElementRegions"/> is off.
	/// Owned by this target and valid until the next call on the same thread.
	/// </summary>
	internal List<(Visual Visual, IGeometry Region)>? PresentedNativeElementRegions { get; private set; }

	// Per-window backend factory: each CompositionTarget presents through the factory bound to its OWN window's
	// graphics context. This must be per-window (not a process-wide static) because a GRContext is bound to the
	// context it was created on (e.g. one GL/Vulkan context per X11 window), so a single renderer cannot be shared
	// across windows — doing so crashes when one window's context is torn down.
	private IDrawingFactory? _renderer;

	// Resolved once, on the UI thread: a window keeps its host, so the render thread can read the host's backend
	// without walking the visual tree.
	private IXamlRootHost? _host;

	/// <summary>
	/// The rendering backend that owns this window's frame record/present lifecycle.
	/// </summary>
	internal IDrawingFactory Renderer
		=> ResolveRenderer()
			?? throw new global::System.InvalidOperationException(
				"No graphics backend registered for this window. The host must negotiate one and expose it as IXamlRootHost.Renderer.");

	/// <summary>
	/// The backend for this window, read from its host whenever one is needed.
	/// <para>
	/// Pulled rather than pushed: a host that assigned it while drawing would be claiming the backend AFTER a frame
	/// could already have been recorded without one. Reading it here cannot race the recording that needs it, so no
	/// frame is ever recorded under a backend other than the one that presents it.
	/// </para>
	/// <para>
	/// A host can replace its backend, as Android does when a surface is re-created and the old backend disposed.
	/// Whatever was recorded for the old one is then dropped.
	/// </para>
	/// </summary>
	private IDrawingFactory? ResolveRenderer()
	{
		if (_host is null)
		{
			var xamlRoot = ContentRoot.VisualTree.RootElement?.XamlRoot;
			_host = xamlRoot is not null ? XamlRootMap.GetHostForRoot(xamlRoot) : null;
			if (_host is null)
			{
				return null;
			}
		}

		var current = _host.Renderer;
		var previous = Interlocked.Exchange(ref _renderer, current);
		if (previous is not null && !ReferenceEquals(previous, current))
		{
			OnRendererReplaced();
		}

		return current;
	}

	private void OnRendererReplaced()
	{
		(FrameHold frame, IGeometry nativeElementClipPath, Rect[]? damage)? staleFrame;
		lock (_frameGate)
		{
			staleFrame = _lastRenderedFrame;
			_lastRenderedFrame = null;
		}
		staleFrame?.frame.OnPipelineReleased();

		// This can be the render thread, and walking the tree from there races the UI thread changing it.
		if (NativeDispatcher.Main.HasThreadAccess)
		{
			InvalidateRecordings();
		}
		else
		{
			NativeDispatcher.Main.Enqueue(InvalidateRecordings, NativeDispatcherPriority.Normal);
		}
	}

	private void InvalidateRecordings()
	{
		if (ContentRoot?.VisualTree?.RootElement?.Visual is { } rootVisual)
		{
			rootVisual.InvalidatePaintRecursive();
		}

		((ICompositionTarget)this).RequestNewFrame();

		// A request still latched from before the swap absorbs the one above without asking the host for a frame,
		// and a swap is exactly when the view that request went to may have stopped drawing.
		AskHostForFrame();
	}

	// Non-throwing peek at renderer availability. False while a declared backend initializes asynchronously (WASM
	// WebGPU device import): Render() must SKIP the frame rather than force the throwing renderer getter.
	private bool HasRenderer => ResolveRenderer() is not null;

	// Visuals record through their own target's backend rather than the process-wide factory.
	global::Uno.UI.Composition.Drawing.IDrawingFactory? ICompositionTarget.Renderer => ResolveRenderer();

	// Neutral→typed narrowing for phase-2 present: downcast the target to its bound kind and dispatch to the
	// backend's typed IDrawingFactory<TTarget>.BeginPresent, keeping the single cast Uno-side.
	private static IPresentSession BeginPresent(IDrawingFactory backend, IRenderTarget target, ReadOnlySpan<Rect> damage)
		=> target switch
		{
			IGLRenderTarget gl when backend is IDrawingFactory<IGLRenderTarget> b => b.BeginPresent(gl, damage),
			ISoftwareRenderTarget sw when backend is IDrawingFactory<ISoftwareRenderTarget> b => b.BeginPresent(sw, damage),
			IMetalRenderTarget m when backend is IDrawingFactory<IMetalRenderTarget> b => b.BeginPresent(m, damage),
			IVulkanRenderTarget vk when backend is IDrawingFactory<IVulkanRenderTarget> b => b.BeginPresent(vk, damage),
			IWebGpuRenderTarget w when backend is IDrawingFactory<IWebGpuRenderTarget> b => b.BeginPresent(w, damage),
			_ => throw new global::System.NotSupportedException(
				$"The active backend cannot present onto a render target of type {target.GetType().Name}."),
		};

	private static readonly long _startTimestamp = Compositor.GetSharedCompositor().TimestampInTicks;
	// We're using this table as a set with weakref keys. values are always null
	private static readonly ConditionalWeakTable<CompositionTarget, object> _targets = new();
	private static bool _isRenderingActive;

	static CompositionTarget()
	{
		// Some hosts unregister from a background thread (X11 does from a task continuation).
		XamlRootMap.Unregistered += static (_, xamlRoot) =>
		{
			if (NativeDispatcher.Main.HasThreadAccess)
			{
				xamlRoot.VisualTree.ContentRoot.CompositionTarget.OnHostGone();
			}
			else
			{
				NativeDispatcher.Main.Enqueue(() => xamlRoot.VisualTree.ContentRoot.CompositionTarget.OnHostGone(), NativeDispatcherPriority.High);
			}
		};
	}

	private readonly FrameRenderHelper.FpsHelper _fpsHelper = new();
	private readonly Lock _frameGate = new();
	private readonly Lock _xamlRootBoundsGate = new();

	// Only read and set from the native rendering thread in OnNativePlatformFrameRequested.
	// The two clip geometry fields must not be static: each composition target (window) has its own
	// clip, keyed on its own frame, so a static cache lets one window overwrite another's.
	// On hosts that render each window on its own thread it is also a data race.
	private Size _lastCanvasSize = Size.Empty;
	private IGeometry? _lastNativeClipPath;
	private float _lastRasterizationScale = 1;
	private IGeometry? _lastScaledNativeClipPath;
	// Weak: only compared by identity, so it must not keep a swapchain the host has torn down alive.
	private readonly WeakReference<ISwapChain?> _lastSwapChain = new(null);

	// only set on the UI thread and under _frameGate, only read under _frameGate
	// UNO_FORCE_FULL_REPAINT=1 disables damage-clipped partial repaints (benchmarking: measures true full-frame cost).
	private static readonly bool _forceFullRepaint =
		Environment.GetEnvironmentVariable("UNO_FORCE_FULL_REPAINT") is "1" or "true";

	// UNO_LOG_FRAME_PHASES=1 prints per-phase frame timing averages every 60 frames (benchmarking).
	private static readonly bool _logFramePhases =
		Environment.GetEnvironmentVariable("UNO_LOG_FRAME_PHASES") is "1" or "true";

	// UNO_FORCE_CONTINUOUS_RENDER=1 re-requests a frame after every render (benchmarking: saturates the pipeline).
	private static readonly bool _forceContinuousRender =
		Environment.GetEnvironmentVariable("UNO_FORCE_CONTINUOUS_RENDER") is "1" or "true";
	private static long _phaseRecordTicks, _phaseFinishTicks, _phaseDrawTicks, _phaseGapTicks, _phaseLastRenderEnd;
	private static int _phaseRenderFrames, _phaseDrawFrames;
	// Itemization of the between-render "gap": Rendering-event handlers (the app's per-frame tick), the layout
	// pass (CoreServices.OnTick's UpdateLayout), GC activity, and a frame-interval histogram for vsync misses.
	private static long _phaseTickTicks, _phaseLayoutTicks, _phaseLastRenderStart, _phaseMaxIntervalTicks;
	private static int _phaseLayoutRuns, _phaseOver20, _phaseOver33;
	private static int _phaseGc0, _phaseGc1, _phaseGc2;
	private static TimeSpan _phaseGcPause;

	internal static bool IsFramePhaseLoggingEnabled => _logFramePhases;

	/// <summary>Accumulates the duration of one layout pass (see CoreServices.OnTick) into the frame-phase log.</summary>
	internal static void PhaseAddLayout(long ticks)
	{
		_phaseLayoutTicks += ticks;
		_phaseLayoutRuns++;
	}

	private (FrameHold frame, IGeometry nativeElementClipPath, Rect[]? damage)? _lastRenderedFrame;

	// The frame handed to Rendering subscribers as FrameData, kept only while one is subscribed. A target that
	// does not re-record still resends its last frame, so this outlives the pipeline's own reference.
	private FrameHold? _renderingFrame;
	// Damage (dirty region) accumulated between frames from AddDamage; folded into each frame's own damage during
	// Render. Guarded by _frameGate.
	private readonly DamageRegion _pendingDamage = new();
	// only set and read under _xamlRootBoundsGate
	private Size _xamlRootBounds;
	// only set and read under _xamlRootBoundsGate
	private float _xamlRootRasterizationScale;

	/// <summary>The display scale this window's frames are presented at.</summary>
	internal float PresentScale
	{
		get
		{
			lock (_xamlRootBoundsGate)
			{
				return _xamlRootRasterizationScale;
			}
		}
	}

	// only set and read on the UI thread
	private List<Visual> _nativeVisualsInZOrder = new();

	internal event Action? FrameRendered;

	/// <summary>
	/// Raised on the presenting thread once a frame reached the swapchain. Diagnostics only (scroll smoothness probe);
	/// a repeated <see cref="FramePresentedInfo.Sequence"/> means the previous frame was shown again.
	/// </summary>
	internal event EventHandler<FramePresentedInfo>? FramePresented;

	private long _recordSequence;

	// Set by Draw, raised once the swapchain presented; only touched from the presenting thread.
	private (long Sequence, bool Unchanged, bool Partial)? _pendingPresent;

	private void RaiseFramePresented()
	{
		if (_pendingPresent is { } pending)
		{
			_pendingPresent = null;
			FramePresented?.Invoke(this, new FramePresentedInfo(pending.Sequence, Stopwatch.GetTimestamp(), pending.Unchanged, pending.Partial));
		}
	}

	/// <summary>Sequence number of the frame most recently recorded by <see cref="Render"/>; UI thread only.</summary>
	internal long LastRecordedSequence => _recordSequence;

	private static event EventHandler<object>? _rendering;

	public static event EventHandler<object>? Rendering
	{
		add
		{
			NativeDispatcher.CheckThreadAccess();
			_rendering += value;
			if (!_isRenderingActive)
			{
				_isRenderingActive = true;
				foreach (var (target, _) in _targets)
				{
					((ICompositionTarget)target).RequestNewFrame();
				}
			}
		}
		remove
		{
			NativeDispatcher.CheckThreadAccess();
			_rendering -= value;
			if (_rendering == null)
			{
				_isRenderingActive = false;
				foreach (var (target, _) in _targets)
				{
					var held = target._renderingFrame;
					target._renderingFrame = null;
					held?.Release(dataAccessed: false);
				}
			}
		}
	}

	private void Render()
	{
		this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(Render)} begins with timestamp {Stopwatch.GetTimestamp()}");

		NativeDispatcher.CheckThreadAccess();

		if (!HasRenderer)
		{
			// Declared backend still initializing (async WebGPU device import on WASM); skip the frame rather than
			// fall back to another backend — a fresh frame is requested once the host has one to expose.
			return;
		}

		var rootElement = ContentRoot.VisualTree.RootElement;
		var bounds = ContentRoot.VisualTree.Size;

		// Phase 1 (UI thread): record the visual tree into a backend session, finishing to an opaque frame. The
		// per-frame damage accumulator (seeded with carried-over damage) is clamped to drive a partial repaint at present.
		var frameDamage = new DamageRegion();
		var frameRect = new Rect(0, 0, bounds.Width, bounds.Height);
		lock (_frameGate)
		{
			frameDamage.Union(_pendingDamage);
			_pendingDamage.Reset();
		}

		var phaseT0 = _logFramePhases ? Stopwatch.GetTimestamp() : 0;
		if (_logFramePhases && _phaseLastRenderEnd != 0)
		{
			_phaseGapTicks += phaseT0 - _phaseLastRenderEnd;
		}
		if (_logFramePhases)
		{
			if (_phaseLastRenderStart != 0)
			{
				var interval = phaseT0 - _phaseLastRenderStart;
				if (interval > _phaseMaxIntervalTicks) { _phaseMaxIntervalTicks = interval; }
				var intervalMs = interval * 1000.0 / Stopwatch.Frequency;
				if (intervalMs > 20) { _phaseOver20++; }
				if (intervalMs > 33.4) { _phaseOver33++; }
			}
			_phaseLastRenderStart = phaseT0;
		}
		var recording = Renderer.CreateRecording();
		var compositor = Compositor.GetSharedCompositor();
		// A record between vsyncs (from the layout tick) reuses the last frame's timestamp, which after an idle
		// gap is as old as the gap: an animation starting there would play the whole gap out on the next frame.
		compositor.FrameTimestampInTicks = _frameTimestamp != 0
			? Math.Max(_frameTimestamp, compositor.TimestampInTicks - FrameIntervalInTicks)
			: null;
		IGeometry path;
		List<Visual> nativeVisualsInZOrder;
		var nativeElementRegions = CollectNativeElementRegions ? new List<(Visual Visual, IGeometry Region)>() : null;
		try
		{
			// The present applies the display scale after recording, so the recording never carries it.
			using var presentScale = CompositionBrush.SetPresentScale(PresentScale);
			(path, nativeVisualsInZOrder) = FrameRenderHelper.RecordFrame(
				recording,
				(float)bounds.Width,
				(float)bounds.Height,
				rootElement.Visual,
				FrameRenderingOptions.invertNativeElementClipPath,
				frameDamage,
				nativeElementRegions);
		}
		finally
		{
			compositor.FrameTimestampInTicks = null;
		}
		var phaseT1 = _logFramePhases ? Stopwatch.GetTimestamp() : 0;
		// Only the frame itself is handed to Rendering subscribers: the visuals' own recordings, finished during the
		// walk above, keep the cheaper native form.
		global::Uno.UI.Composition.Drawing.RenderRecordingOptions.CaptureFrameData = _isRenderingActive;
		IRenderRecord frame;
		try
		{
			frame = recording.Finish();
		}
		finally
		{
			global::Uno.UI.Composition.Drawing.RenderRecordingOptions.CaptureFrameData = false;
		}
		if (_logFramePhases)
		{
			var phaseT2 = Stopwatch.GetTimestamp();
			_phaseRecordTicks += phaseT1 - phaseT0;
			_phaseFinishTicks += phaseT2 - phaseT1;
		}
		// The FPS overlay paints translucent, antialiased pixels straight onto the target after the replay, so its
		// area has to be damaged too — left out, it would composite over a region this frame never cleared and
		// accumulate on top of the previous frame's panel.
		if (_fpsHelper.TryGetOverlayBounds() is { } overlayBounds)
		{
			frameDamage.UnionRect(overlayBounds);
		}

		// Snapped with the scale the present path will apply. If the scale changes before the frame is presented,
		// that present sees `resized` and skips the damage clip entirely, so a stale value here cannot be used.
		var damageScale = PresentScale;
		var previousFrame = default((FrameHold frame, IGeometry nativeElementClipPath, Rect[]? damage)?);
		lock (_frameGate)
		{
			previousFrame = _lastRenderedFrame;

			// A previous frame that was recorded but never presented (its slot was still occupied) is being
			// dropped, and this one replaces it on screen, so it has to repaint what that one would have.
			// Presented frames carry no damage (see Draw).
			if (previousFrame is { damage: { } carried })
			{
				foreach (var r in carried)
				{
					frameDamage.UnionRect(r);
				}
			}

			frameDamage.ClampTo(frameRect);

			_lastRenderedFrame = (new FrameHold(frame) { Sequence = ++_recordSequence, NativeElementRegions = nativeElementRegions }, path, frameDamage.Detach(damageScale));
		}

		_fpsHelper.OnFrameRecorded();

		if (_isRenderingActive && _lastRenderedFrame is { frame: { } recorded })
		{
			recorded.Retain();
			var replaced = _renderingFrame;
			_renderingFrame = recorded;
			replaced?.Release(dataAccessed: false);
		}

		previousFrame?.frame.OnPipelineReleased();

		if (_isRenderingActive || _forceContinuousRender)
		{
			((ICompositionTarget)this).RequestNewFrame();
		}

		if (rootElement.XamlRoot is not null)
		{
			XamlRootMap.GetHostForRoot(rootElement.XamlRoot)?.InvalidateRender();
		}

		var nativeVisualsZOrderChanged = _nativeVisualsInZOrder.Count != nativeVisualsInZOrder.Count;
		if (!nativeVisualsZOrderChanged)
		{
			for (int i = 0; i < nativeVisualsInZOrder.Count; i++)
			{
				if (nativeVisualsInZOrder[i] != _nativeVisualsInZOrder[i])
				{
					nativeVisualsZOrderChanged = true;
					break;
				}
			}
		}

		if (nativeVisualsZOrderChanged)
		{
			_nativeVisualsInZOrder = nativeVisualsInZOrder;
			ContentPresenter.OnNativeHostsRenderOrderChanged(this, nativeVisualsInZOrder);
		}

		FrameRendered?.Invoke();

		if (_logFramePhases)
		{
			_phaseLastRenderEnd = Stopwatch.GetTimestamp();
			if (++_phaseRenderFrames >= 60)
			{
				double Ms(long t, int c) => c == 0 ? 0 : t * 1000.0 / Stopwatch.Frequency / c;
				var gc0 = GC.CollectionCount(0);
				var gc1 = GC.CollectionCount(1);
				var gc2 = GC.CollectionCount(2);
				var pause = TimeSpan.Zero;
				try
				{
					var total = GC.GetTotalPauseDuration();
					pause = _phaseGcPause == TimeSpan.Zero ? TimeSpan.Zero : total - _phaseGcPause;
					_phaseGcPause = total;
				}
				catch (Exception) { /* not available on every runtime */ }
				var measures = UIElement.LayoutMeasureCoreCount;
				var arranges = UIElement.LayoutArrangeCoreCount;
				UIElement.LayoutMeasureCoreCount = 0;
				UIElement.LayoutArrangeCoreCount = 0;
				Console.WriteLine(
					$"[frame-phases] record={Ms(_phaseRecordTicks, _phaseRenderFrames):F1}ms finish={Ms(_phaseFinishTicks, _phaseRenderFrames):F1}ms draw={Ms(_phaseDrawTicks, Math.Max(_phaseDrawFrames, 1)):F1}ms tick={Ms(_phaseTickTicks, _phaseRenderFrames):F1}ms layout={Ms(_phaseLayoutTicks, Math.Max(_phaseLayoutRuns, 1)):F1}ms({_phaseLayoutRuns}) gap={Ms(_phaseGapTicks, _phaseRenderFrames):F1}ms"
					+ $" | measures={measures} arranges={arranges}"
					+ $" | >20ms={_phaseOver20} >33ms={_phaseOver33} max={_phaseMaxIntervalTicks * 1000.0 / Stopwatch.Frequency:F1}ms"
					+ $" | gc0=+{gc0 - _phaseGc0} gc1=+{gc1 - _phaseGc1} gc2=+{gc2 - _phaseGc2} pause={pause.TotalMilliseconds:F1}ms heap={GC.GetTotalMemory(false) / (1024 * 1024)}MB"
					+ $" (avg/frame, {_phaseRenderFrames} renders, {_phaseDrawFrames} draws)");
				_phaseGc0 = gc0;
				_phaseGc1 = gc1;
				_phaseGc2 = gc2;
				_phaseRecordTicks = _phaseFinishTicks = _phaseDrawTicks = _phaseGapTicks = _phaseTickTicks = _phaseLayoutTicks = _phaseMaxIntervalTicks = 0;
				_phaseRenderFrames = _phaseDrawFrames = _phaseLayoutRuns = _phaseOver20 = _phaseOver33 = 0;
			}
		}
		this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(Render)} ends");
	}

	// presentDamage receives what the frame repainted, for ISwapChain.Present: null unless the frame was drawn with damage.
	private IGeometry Draw(ISwapChain swapChain, out Rect[]? presentDamage, Matrix4x4? rootTransform = null, Action<IDrawingSession>? overlay = null)
	{
		presentDamage = null;
		this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(Draw)}");
		PresentedNativeElementRegions = null;
		var phaseDrawT0 = _logFramePhases ? Stopwatch.GetTimestamp() : 0;

		// Before borrowing the frame: if the backend was replaced, this drops the frame recorded for the old one.
		if (ResolveRenderer() is not { } renderer)
		{
			return FrameRenderHelper.EmptyClipPath;
		}

		(FrameHold frame, IGeometry nativeElementClipPath, Rect[]? damage)? lastRenderedFrameNullable;
		lock (_frameGate)
		{
			lastRenderedFrameNullable = _lastRenderedFrame;

			// Borrow frame temporarily
			_lastRenderedFrame = null;

			_fpsHelper.OnFramePresentRequested();
		}

		if (lastRenderedFrameNullable is not { } lastRenderedFrame)
		{
			return FrameRenderHelper.EmptyClipPath;
		}
		else
		{
			Size xamlRootBounds;
			float rasterizationScale;
			lock (_xamlRootBoundsGate)
			{
				xamlRootBounds = _xamlRootBounds;
				rasterizationScale = _xamlRootRasterizationScale;
			}
			if (xamlRootBounds.Width <= 0 || xamlRootBounds.Height <= 0)
			{
				ReturnFrame(lastRenderedFrame);

				// Besides being an optimization step, returning early here also avoids resizing
				// the canvas to 0x0 which may crash on some targets
				return lastRenderedFrame.nativeElementClipPath;
			}
			// The swapchain owns sizing/caching: acquire every frame at the DPI-scaled bounds; it returns the cached
			// target while the size is unchanged and recreates it on resize.
			var target = swapChain.AcquireRenderTarget(
				(int)Math.Round(xamlRootBounds.Width * rasterizationScale),
				(int)Math.Round(xamlRootBounds.Height * rasterizationScale));
			if (target is null)
			{
				ReturnFrame(lastRenderedFrame);
				return lastRenderedFrame.nativeElementClipPath;
			}
			// A new swapchain at the same size (an Android surface re-created on resume) holds none of the previous
			// frame's pixels, whatever its PreservesContents says, so it is repainted whole like a resize.
			var swapChainRecreated = !_lastSwapChain.TryGetTarget(out var lastSwapChain) || lastSwapChain != swapChain;
			if (swapChainRecreated)
			{
				_lastSwapChain.SetTarget(swapChain);
			}
			// Tolerance, not exact equality: DPI scales are floats, and a sub-epsilon difference is not a resize.
			var scaleChanged = !DoubleUtil.AreWithinTolerance(_lastRasterizationScale, rasterizationScale, 0.0001);
			var resized = swapChainRecreated || _lastCanvasSize != xamlRootBounds || scaleChanged;
			if (resized)
			{
				_lastCanvasSize = xamlRootBounds;
				_lastRasterizationScale = rasterizationScale;
				_lastScaledNativeClipPath = null;
			}

			var host = ContentRoot.XamlRoot is { } xamlRootForHost ? XamlRootMap.GetHostForRoot(xamlRootForHost) : null;

			// Partial repaint: when unresized and the host preserves the target's pixels, the present is told which
			// regions changed and may repaint only those. Settled before the session opens, because a backend may
			// confine the whole session to them -- so anything drawn outside the region rules it out.
			var hasDamage = !resized && lastRenderedFrame.damage is { Length: > 0 };
			var preservesContents = swapChain.PreservesContents;
			var damageEligible = hasDamage && preservesContents;
			// Debug overlay paints the would-be damage region on a full repaint; deliberately not gated on
			// PreservesContents so the viz works on full-repaint targets too.
			var overlayEnabled = global::Uno.UI.FeatureConfiguration.Rendering.DamageRegionOverlay;
			// The frame counter and a host overlay (e.g. the framebuffer cursor) draw wherever they like, which no
			// damage region accounts for; both are diagnostics or rare, so they simply repaint the frame whole.
			var drawsOutsideDamage = FrameRenderHelper.FpsHelper.IsEnabled || overlay is not null;
			// A host orientation transform would move the regions somewhere the session has not been told about,
			// and it is applied after the present opens, so damage is skipped while one is set.
			var useDamage = damageEligible && !overlayEnabled && !_forceFullRepaint && !drawsOutsideDamage && rootTransform is null;

			// Detach returns null both for "nothing was damaged" and for "no damage information", but a frame
			// is only ever recorded with tracking on, so on an unresized frame null means nothing changed. The
			// target still holds the previous frame, so the clear+replay is skipped rather than repainted whole.
			// Not under an overlay: it has to land on a fresh frame, or it blends into its last copy.
			var nothingChanged = !resized
				&& lastRenderedFrame.damage is null
				&& preservesContents
				&& !overlayEnabled
				&& !_forceFullRepaint
				&& !drawsOutsideDamage;
			var deviceDamage = useDamage ? ToDevicePixels(lastRenderedFrame.damage!, rasterizationScale) : null;
			presentDamage = nothingChanged ? [] : deviceDamage;

			using var fpsHelperDisposable = _fpsHelper.BeginFrame();
			var presentedUnchanged = nothingChanged;
			using (var present = BeginPresent(renderer, target, deviceDamage))
			{
				// Scaling (DPI) is applied through the neutral session so it works for any backend.
				present.Save();
				// A host may impose an outermost transform (e.g. framebuffer display orientation) that must wrap
				// the whole composition, applied before the DPI scale so content and scale rotate together.
				if (rootTransform is { } rt)
				{
					present.Concat(rt);
				}
				if (rasterizationScale != 1)
				{
					present.Scale(rasterizationScale, rasterizationScale);
				}
				// Clip clear+replay to the damage region so only the damaged area is repainted; FPS/overlay draw
				// outside this scope so they aren't restricted to it.
				present.Save();
				if (!nothingChanged)
				{
					// The window's own background, when it has one: content smaller than the window (or with no
					// background of its own) shows it, and a transparent clear would show through to nothing.
					present.Clear(host?.BackgroundColor ?? global::Microsoft.UI.Colors.Transparent);
					lastRenderedFrame.frame.Record.Replay(present);
				}

				present.Restore();
				if (overlayEnabled && hasDamage)
				{
					DrawDamageRegionOverlay(present, lastRenderedFrame.damage!);
				}
				_fpsHelper.DrawFps(present);
				// A host overlay (e.g. the framebuffer software cursor) draws on top of the frame, under the same
				// orientation + DPI transform as the content.
				overlay?.Invoke(present);
				present.Restore();
			}

			if (FramePresented is not null)
			{
				_pendingPresent = (lastRenderedFrame.frame.Sequence, presentedUnchanged, useDamage);
			}

			// This frame's damage is now presented; drop it so Render's carry-forward doesn't re-damage it next frame.
			lastRenderedFrame.damage = null;

			// While the frame is still borrowed: once returned, the UI thread may release it and its areas.
			if (lastRenderedFrame.frame.NativeElementRegions is { } regions)
			{
				PresentNativeElementRegions(lastRenderedFrame.frame, regions, FrameRenderingOptions.applyScalingToNativeElementClipPath ? rasterizationScale : 1);
			}

			ReturnFrame(lastRenderedFrame);

			if (_logFramePhases)
			{
				_phaseDrawTicks += Stopwatch.GetTimestamp() - phaseDrawT0;
				_phaseDrawFrames++;
			}

			if (FrameRenderingOptions.applyScalingToNativeElementClipPath && rasterizationScale != 1)
			{
				if (_lastNativeClipPath != lastRenderedFrame.nativeElementClipPath || _lastScaledNativeClipPath == null)
				{
					_lastScaledNativeClipPath = lastRenderedFrame
						.nativeElementClipPath
						.Transform(Matrix3x2.CreateScale(rasterizationScale, rasterizationScale));

					_lastNativeClipPath = lastRenderedFrame.nativeElementClipPath;
				}

				return _lastScaledNativeClipPath;
			}

			return lastRenderedFrame.nativeElementClipPath;
		}
	}


	// Copies the frame's areas at the present's scale, once per frame: the copies are this target's own, so they stay
	// valid for the host after the UI thread releases the frame.
	private void PresentNativeElementRegions(FrameHold frame, List<(Visual Visual, IGeometry Region)> regions, float scale)
	{
		if (ReferenceEquals(_presentedRegionsFrame, frame) && _presentedRegionsScale == scale && _presentedNativeElementRegions is { } current)
		{
			PresentedNativeElementRegions = current;
			return;
		}

		if (_presentedNativeElementRegions is { } previous)
		{
			foreach (var (_, region) in previous)
			{
				region.Release();
			}
		}

		var matrix = Matrix3x2.CreateScale(scale, scale);
		var presented = new List<(Visual Visual, IGeometry Region)>(regions.Count);
		foreach (var (visual, region) in regions)
		{
			presented.Add((visual, region.Transform(matrix)));
		}

		_presentedRegionsFrame = frame;
		_presentedRegionsScale = scale;
		_presentedNativeElementRegions = presented;
		PresentedNativeElementRegions = presented;
	}

	private void ReturnFrame((FrameHold frame, IGeometry nativeElementClipPath, Rect[]? damage) frame)
	{
		FrameHold? frameToDelete = null;

		lock (_frameGate)
		{
			// Put the frame back unless it has changed
			if (_lastRenderedFrame == null)
			{
				_lastRenderedFrame = frame;
			}
			else
			{
				// A frame returned unpresented (skipped draw) still owes its damage; fold it into the newer frame.
				if (frame.damage is { Length: > 0 } skippedDamage)
				{
					var newer = _lastRenderedFrame.Value;
					newer.damage = newer.damage is { Length: > 0 } newerDamage ? [.. newerDamage, .. skippedDamage] : skippedDamage;
					_lastRenderedFrame = newer;
				}

				// The damage is a plain rect array now; only the frame holds unmanaged state.
				frameToDelete = frame.frame;
			}
		}

		frameToDelete?.OnPipelineReleased();
	}

	void ICompositionTarget.AddDamage(Rect bounds)
	{
		NativeDispatcher.CheckThreadAccess();
		lock (_frameGate)
		{
			_pendingDamage.UnionRect(bounds);
		}
	}

	void ICompositionTarget.AddDamage(IGeometry region)
	{
		NativeDispatcher.CheckThreadAccess();
		lock (_frameGate)
		{
			_pendingDamage.Union(region);
		}
	}

	// The damage is tracked in logical coordinates, but reaches the present before it has a transform, so it is
	// handed over in device pixels. The recorded rects are left alone -- the debug overlay still draws them scaled.
	private static Rect[] ToDevicePixels(Rect[] regions, float scale)
	{
		if (scale == 1f)
		{
			return regions;
		}

		var scaled = new Rect[regions.Length];
		for (var i = 0; i < regions.Length; i++)
		{
			var r = regions[i];
			scaled[i] = new Rect(r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale);
		}

		return scaled;
	}

	// Debug viz (FeatureConfiguration.Rendering.DamageRegionOverlay): paints the damage region as a translucent
	// red fill + outline over the fully-repainted frame.
	private static void DrawDamageRegionOverlay(IPresentSession present, Rect[] damage)
	{
		// Debug-only: one translucent fill per damaged rect, so the overlay shows the real region rather than
		// its bounds. No geometry is built for the normal present path.
		foreach (var r in damage)
		{
			present.DrawRect(r, global::Windows.UI.Color.FromArgb(0x30, 0xFF, 0x00, 0x00));
		}
	}

	/// <summary>
	/// Owns a recorded frame. It is disposed once the pipeline is done with it and no in-flight Rendering raise
	/// still holds it -- unless a subscriber actually read it from the event args, in which case app code may
	/// keep it and the GC reclaims it instead.
	/// </summary>
	internal sealed class FrameHold(IRenderRecord record)
	{
		private readonly object _gate = new();
		private int _retainCount;
		private bool _publicized;
		private bool _pipelineReleased;
		private bool _disposed;

		public IRenderRecord Record { get; } = record;

		public long Sequence { get; init; }

		/// <summary>Each native element's own visible area, when <see cref="CollectNativeElementRegions"/> is set.</summary>
		public List<(Visual Visual, IGeometry Region)>? NativeElementRegions { get; init; }

		public void Retain()
		{
			lock (_gate)
			{
				_retainCount++;
			}
		}

		public void Release(bool dataAccessed)
		{
			bool dispose;
			lock (_gate)
			{
				_retainCount--;
				_publicized |= dataAccessed;
				dispose = ShouldDispose();
				_disposed |= dispose;
			}

			if (dispose)
			{
				Record.Dispose();
				ReleaseNativeElementRegions();
			}
		}

		public void OnPipelineReleased()
		{
			bool dispose;
			lock (_gate)
			{
				_pipelineReleased = true;
				dispose = ShouldDispose();
				_disposed |= dispose;
			}

			if (dispose)
			{
				Record.Dispose();
				ReleaseNativeElementRegions();
			}
		}

		private void ReleaseNativeElementRegions()
		{
			if (NativeElementRegions is { } regions)
			{
				foreach (var (_, region) in regions)
				{
					region.Release();
				}
			}
		}

		// Pure predicate: callers decide under the lock and dispose outside it.
		//
		// Being publicized suppresses disposal only when the record actually handed something out: the object a
		// subscriber may still hold is then a managed one the GC can reclaim. A record with nothing to expose has
		// only a native handle behind it, and leaving that undisposed would leak it for the process lifetime.
		private bool ShouldDispose()
			=> !_disposed && _pipelineReleased && _retainCount <= 0 && !(_publicized && Record.FrameData is not null);
	}

	/// <summary>
	/// Raises <see cref="Rendering"/> from the frame tick, after layout and before the record, so what a handler
	/// writes lands in the frame recorded by the same tick.
	/// </summary>
	private static void InvokeRendering(long frameTimestamp)
	{
		var t0 = _logFramePhases ? Stopwatch.GetTimestamp() : 0;

		// Every live target's latest frame, including targets that did not re-record since the last raise:
		// a subscriber reading FrameData expects one entry per window, not only the one that just drew.
		List<FrameHold>? held = null;
		List<(Window Window, object? Data)>? frameData = null;
		foreach (var (target, _) in _targets)
		{
			if (target._renderingFrame is not { } frame || target.ContentRoot.GetOwnerWindow() is not { } window)
			{
				continue;
			}

			frame.Retain();
			(held ??= new()).Add(frame);
			(frameData ??= new()).Add((window, frame.Record.FrameData));
		}

		var args = new RenderingEventArgs(TimeSpan.FromTicks(frameTimestamp - _startTimestamp), frameData);
		try
		{
			if (_rendering is { } rendering)
			{
				// Raised from the layout tick: a throwing handler must not skip the layout and record after it.
				foreach (var handler in Delegate.EnumerateInvocationList(rendering))
				{
					try
					{
						handler(null, args);
					}
					catch (Exception e) when (!IsFatalException(e))
					{
						Application.Current.RaiseRecoverableUnhandledExceptionOrLog(e, typeof(CompositionTarget));
					}
				}
			}
		}
		finally
		{
			if (held is not null)
			{
				foreach (var frame in held)
				{
					frame.Release(args.FrameDataAccessed);
				}
			}

			if (_logFramePhases)
			{
				_phaseTickTicks += Stopwatch.GetTimestamp() - t0;
			}
		}
	}
}

/// <param name="Sequence">The presented frame's <see cref="CompositionTarget.LastRecordedSequence"/>.</param>
/// <param name="Timestamp">A <see cref="Stopwatch.GetTimestamp"/> taken right after the swapchain presented.</param>
/// <param name="Unchanged">The frame carried no damage, so the target was left as it was.</param>
/// <param name="Partial">Only the frame's damage region was repainted; the rest of the target was kept.</param>
internal readonly record struct FramePresentedInfo(long Sequence, long Timestamp, bool Unchanged, bool Partial);
