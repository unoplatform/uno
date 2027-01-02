#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using Uno.Foundation.Logging;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// The result of a successful <see cref="GraphicsRegistry.Initialize"/>: the winning provider, the context that
/// was created for it, and the single device-bound <see cref="IDrawingFactory"/> backend bound to that context
/// (installed as <see cref="DrawingFactory.Current"/>).
/// </summary>
internal readonly struct GraphicsInitialization
{
	public GraphicsInitialization(IGraphicsProvider provider, ISwapChain context, IDrawingFactory backend)
	{
		Provider = provider;
		Context = context;
		Renderer = backend;
	}

	public IGraphicsProvider Provider { get; }
	public ISwapChain Context { get; }

	/// <summary>The backend — the host sets it as <c>CompositionTarget.Renderer</c>.</summary>
	public IDrawingFactory Renderer { get; }

	/// <summary>Alias for the backend (the drawing factory); the two are one object.</summary>
	public IDrawingFactory DrawingFactory => Renderer;
}

/// <summary>
/// Creates a window+context for a well-known <see cref="GraphicsContextKind"/>, or <see langword="null"/> to decline
/// (negotiation then tries the next kind). The host owns the native window and the GPU-API context/device, switches
/// purely on <paramref name="kind"/>, and never sees the render backend. Asynchronous because one kind (WASM WebGpu)
/// imports its device from JS off the JS thread; every native host returns an already-completed task.
/// </summary>
internal delegate Task<ISwapChain?> GraphicsContextFactory(GraphicsContextKind kind);

/// <summary>
/// Process-wide registry and negotiator for pluggable graphics backends. The app registers its ordered backend
/// preference; the host sets a single <see cref="ContextFactory"/> that turns a kind into a window+context.
/// <see cref="Initialize"/> binds the first kind the host can serve to the backend that accepts it.
/// </summary>
internal static class GraphicsRegistry
{
	private static readonly object _gate = new();
	private static IReadOnlyList<IGraphicsProvider> _backends = Array.Empty<IGraphicsProvider>();

	// Weak: a renderer belongs to the window that negotiated it and must be free to go with it.
	private static readonly ConditionalWeakTable<IDrawingFactory, GraphicsDescription> _descriptions = new();

	/// <summary>What <paramref name="renderer"/> was negotiated on, or null when it did not come from negotiation.</summary>
	public static GraphicsDescription? GetDescription(IDrawingFactory renderer)
		=> _descriptions.TryGetValue(renderer, out var description) ? description : null;

	/// <summary>
	/// The host's window+context creator (set once by the host): the <em>only</em> platform-specific, GPU-agnostic
	/// seam — it maps a neutral context kind to a window+context and never references a render backend.
	/// </summary>
	public static GraphicsContextFactory? ContextFactory { get; set; }

	/// <summary>
	/// Context kinds the host builder has excluded from negotiation, expressed as neutral kinds (the builder's
	/// rendering-backend choice: force one API by excluding the others, or disable specific APIs). Negotiation skips
	/// any kind in this set. Empty (the default) excludes nothing — every kind a registered backend prefers is tried.
	/// </summary>
	public static IReadOnlyCollection<GraphicsContextKind> DisabledContextKinds { get; set; } = Array.Empty<GraphicsContextKind>();

	/// <summary>
	/// Registers the app's backend preference, most-preferred first. Uniform across every platform (there is
	/// no fluent-builder dependency and no default backend). Replaces any previous registration.
	/// </summary>
	internal static void Register(IReadOnlyList<IGraphicsProvider> backendsInPreferenceOrder)
	{
		ArgumentNullException.ThrowIfNull(backendsInPreferenceOrder);
		lock (_gate)
		{
			_backends = backendsInPreferenceOrder;
		}
	}

	/// <summary>
	/// Registers <paramref name="backendsInPreferenceOrder"/> only if no backend preference is set yet, so a
	/// backend's implicit default (the Skia fallback) never clobbers a preference an app declared explicitly.
	/// </summary>
	internal static void RegisterDefault(IReadOnlyList<IGraphicsProvider> backendsInPreferenceOrder)
	{
		ArgumentNullException.ThrowIfNull(backendsInPreferenceOrder);
		lock (_gate)
		{
			if (_backends.Count == 0)
			{
				_backends = backendsInPreferenceOrder;
			}
		}
	}

	/// <summary>
	/// True once the app has declared a graphics backend through the host builder (<see cref="Register"/>), so the
	/// implicit Skia auto-registration stays out of the seams a declared backend owns — even while that backend is
	/// still initializing (e.g. the WASM/WebGPU async device import).
	/// </summary>
	public static bool HasRegisteredBackends
	{
		get
		{
			lock (_gate)
			{
				return _backends.Count > 0;
			}
		}
	}

	/// <summary>
	/// Whether any registered backend accepts <paramref name="kind"/>. A neutral pre-negotiation signal for a host
	/// that must choose a native window/view type up front when that choice is tied to the kind (e.g. Android's plain
	/// SurfaceView for WebGpu vs a GLSurfaceView for GLES) — reading the kind, never a backend type or env var.
	/// </summary>
	public static bool HasBackendPreferring(GraphicsContextKind kind)
	{
		lock (_gate)
		{
			foreach (var backend in _backends)
			{
				foreach (var supported in backend.PreferredContexts)
				{
					if (supported == kind)
					{
						return true;
					}
				}
			}

			return false;
		}
	}

	/// <summary>
	/// The kind <see cref="InitializeAsync"/> will ask the host for first, so a host can start preparing it before the
	/// first window exists; null when every kind is excluded.
	/// </summary>
	public static GraphicsContextKind? FirstCandidateKind
	{
		get
		{
			IReadOnlyList<IGraphicsProvider> backends;
			lock (_gate)
			{
				backends = _backends;
			}

			foreach (var (_, kind, isDisabled) in EnumerateCandidates(backends, DisabledContextKinds))
			{
				if (!isDisabled)
				{
					return kind;
				}
			}

			return null;
		}
	}

	// The negotiation order, shared so FirstCandidateKind cannot drift from what InitializeAsync tries.
	private static IEnumerable<(IGraphicsProvider Backend, GraphicsContextKind Kind, bool IsDisabled)> EnumerateCandidates(
		IReadOnlyList<IGraphicsProvider> backends,
		IReadOnlyCollection<GraphicsContextKind> disabledKinds)
	{
		foreach (var backend in backends)
		{
			foreach (var kind in backend.PreferredContexts)
			{
				yield return (backend, kind, disabledKinds.Contains(kind));
			}
		}
	}

	/// <summary>
	/// Synchronous entry for hosts whose context creation completes synchronously (every kind except WASM/WebGpu):
	/// the async core finishes inline on already-completed tasks, so this neither blocks nor deadlocks. A host that
	/// creates the WASM/WebGpu context must use <see cref="InitializeAsync"/> instead.
	/// </summary>
	public static GraphicsInitialization Initialize()
		=> InitializeAsync().GetAwaiter().GetResult();

	/// <summary>
	/// Negotiates a backend + context: for each registered backend (registration order) and each context kind it
	/// accepts (the backend's own order), asks the host <see cref="ContextFactory"/> for a window+context. The first
	/// non-null context wins and its drawing factory is installed as <see cref="DrawingFactory.Current"/>.
	/// </summary>
	public static async Task<GraphicsInitialization> InitializeAsync()
	{
		IReadOnlyList<IGraphicsProvider> backends;
		lock (_gate)
		{
			backends = _backends;
		}

		if (backends.Count == 0)
		{
			// The host builder resolves the default backend (Skia, if present) eagerly in Build() and throws there when
			// none can be. Reaching negotiation with nothing registered means the app bypassed that path.
			throw new InvalidOperationException(
				"No graphics backend registered. Call GraphicsRegistry.Register(...) during app initialization.");
		}

		var factory = ContextFactory
			?? throw new InvalidOperationException(
				"No host graphics context factory set. The host must set GraphicsRegistry.ContextFactory before initializing.");

		var attempts = new StringBuilder();
		foreach (var (backend, kind, isDisabled) in EnumerateCandidates(backends, DisabledContextKinds))
		{
			if (isDisabled)
			{
				attempts.Append($"\n  - {backend.GetType().Name}/{kind}: excluded by the host builder");
				continue;
			}

			ISwapChain? context;
			try
			{
				// The host creates the window+context for this kind (or null to decline). WebGpu/Vulkan redirect
				// to a shared GPU-API helper inside the host; GL/software are the host's own.
				context = await factory(kind).ConfigureAwait(true);
			}
			catch (Exception e)
			{
				attempts.Append($"\n  - {backend.GetType().Name}/{kind}: context factory threw ({e.GetType().Name})");
				if (typeof(GraphicsRegistry).Log().IsEnabled(LogLevel.Debug))
				{
					typeof(GraphicsRegistry).Log().Debug($"Graphics negotiation: {backend.GetType().Name}/{kind} context factory threw: {e}");
				}
				continue;
			}

			if (context is null)
			{
				attempts.Append($"\n  - {backend.GetType().Name}/{kind}: host declined (kind unavailable or opted out)");
				continue;
			}

			try
			{
				// Narrow the context to the device face this kind implies and hand it to the matching typed
				// provider. Null when the backend doesn't implement that instantiation → decline.
				var backendFactory = CreateGraphics(kind, backend, context);
				if (backendFactory is null)
				{
					attempts.Append($"\n  - {backend.GetType().Name}/{kind}: backend does not implement IGraphicsProvider<T> for this kind");
					context.Dispose();
					continue;
				}

				// Capability gate: the backend must also implement the typed IDrawingFactory<TTarget> matching
				// this kind, else it could win a kind it can't present (crashing at the first frame).
				if (!CanPresent(kind, backendFactory))
				{
					attempts.Append($"\n  - {backend.GetType().Name}/{kind}: backend does not implement IDrawingFactory<T> for this kind");
					(backendFactory as IDisposable)?.Dispose();
					context.Dispose();
					continue;
				}

				if (typeof(GraphicsRegistry).Log().IsEnabled(LogLevel.Information))
				{
					typeof(GraphicsRegistry).Log().Info($"Graphics backend '{backend.GetType().Name}' won negotiation on context kind '{kind}'.");
				}

				// A WebGPU renderer is shared by every window on its device, so it can come back more than once.
				_descriptions.AddOrUpdate(backendFactory, context.Description);
				return new GraphicsInitialization(backend, context, backendFactory);
			}
			catch (Exception e)
			{
				attempts.Append($"\n  - {backend.GetType().Name}/{kind}: CreateGraphics threw ({e.GetType().Name}: {e.Message})");
				context.Dispose();
			}
		}

		throw new InvalidOperationException(
			$"No registered backend could initialize on this host. Attempts:{attempts}");
	}

	// The closed kind → device-context narrowing: hand the typed provider the context's device face. The `?.`
	// short-circuits before the cast, so a declining provider (null) never triggers an InvalidCast.
	private static IDrawingFactory? CreateGraphics(GraphicsContextKind kind, IGraphicsProvider provider, ISwapChain context) => kind switch
	{
		GraphicsContextKind.OpenGL or GraphicsContextKind.OpenGLES or GraphicsContextKind.WebGL
			=> (provider as IGraphicsProvider<IGLDeviceContext>)?.CreateGraphics((IGLDeviceContext)context),
		GraphicsContextKind.Metal
			=> (provider as IGraphicsProvider<IMetalDeviceContext>)?.CreateGraphics((IMetalDeviceContext)context),
		GraphicsContextKind.Vulkan
			=> (provider as IGraphicsProvider<IVulkanDeviceContext>)?.CreateGraphics((IVulkanDeviceContext)context),
		GraphicsContextKind.WebGpu
			=> (provider as IGraphicsProvider<IWebGpuDeviceContext>)?.CreateGraphics((IWebGpuDeviceContext)context),
		_ => (provider as IGraphicsProvider<IGraphicsContext>)?.CreateGraphics(context),
	};

	// The closed kind → typed-present capability mapping (kind ⇒ the IDrawingFactory<TTarget> a backend must implement).
	private static bool CanPresent(GraphicsContextKind kind, IDrawingFactory backend) => kind switch
	{
		GraphicsContextKind.OpenGL or GraphicsContextKind.OpenGLES or GraphicsContextKind.WebGL => backend is IDrawingFactory<IGLRenderTarget>,
		GraphicsContextKind.Metal => backend is IDrawingFactory<IMetalRenderTarget>,
		GraphicsContextKind.Vulkan => backend is IDrawingFactory<IVulkanRenderTarget>,
		GraphicsContextKind.Software => backend is IDrawingFactory<ISoftwareRenderTarget>,
		GraphicsContextKind.WebGpu => backend is IDrawingFactory<IWebGpuRenderTarget>,
		_ => false,
	};
}
