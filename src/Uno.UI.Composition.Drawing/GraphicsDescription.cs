#nullable enable

namespace Uno.UI.Composition.Drawing;

/// <summary>What a window renders with, for diagnostics.</summary>
public sealed record GraphicsDescription
{
	internal GraphicsDescription(
		GraphicsContextKind Kind,
		string? Library = null,
		string? NativeApi = null,
		string? Adapter = null)
	{
		this.Kind = Kind;
		this.Library = Library;
		this.NativeApi = NativeApi;
		this.Adapter = Adapter;
	}

	/// <summary>The graphics API that was negotiated, after any fallback.</summary>
	public GraphicsContextKind Kind { get; }

	/// <summary>The library implementing the API, when there is a choice (Dawn or wgpu-native for WebGPU).</summary>
	public string? Library { get; }

	/// <summary>The platform API underneath, when <see cref="Kind"/> is itself a layer (D3D12 under WebGPU).</summary>
	public string? NativeApi { get; }

	/// <summary>The GPU's name, when known.</summary>
	public string? Adapter { get; }
}
