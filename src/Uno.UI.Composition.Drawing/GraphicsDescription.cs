#nullable enable

namespace Uno.UI.Composition.Drawing;

/// <summary>What a window renders with, for diagnostics.</summary>
/// <param name="Kind">The negotiated context kind.</param>
/// <param name="Library">The library implementing the API, when there is a choice (Dawn or wgpu-native for WebGPU).</param>
/// <param name="NativeApi">The platform API underneath, when <paramref name="Kind"/> is itself a layer (D3D12 under WebGPU).</param>
/// <param name="Adapter">The GPU's name, when known.</param>
internal sealed record GraphicsDescription(
	GraphicsContextKind Kind,
	string? Library = null,
	string? NativeApi = null,
	string? Adapter = null);
