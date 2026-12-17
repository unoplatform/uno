#nullable enable

#if HAS_UNO
using System.Collections.Generic;
using Private.Infrastructure;
using Uno.UI.Composition.Drawing;

namespace SampleControl.Presentation;

/// <summary>What the main window really renders with, which can differ from what was requested when a backend falls back.</summary>
internal static class RenderingInfo
{
	/// <summary>Null until the window has negotiated its renderer, which the browser does asynchronously.</summary>
	public static GraphicsDescription? Current
		=> TestServices.WindowHelper.CurrentTestWindow?.Content?.XamlRoot?.VisualTree.RootElement?.Visual.CompositionTarget?.Renderer is { } renderer
			? GraphicsRegistry.GetDescription(renderer)
			: null;

	public static string GetRendererName(GraphicsDescription description)
		=> description.Kind == GraphicsContextKind.WebGpu ? "WebGPU" : "Skia";

	/// <summary>For example "Vulkan, NVIDIA GeForce RTX 4090" or "Dawn on D3D12, NVIDIA GeForce RTX 4090"; empty when there is nothing to add to the renderer's name.</summary>
	public static string GetDetails(GraphicsDescription description)
	{
		List<string> parts = new();
		if (description.Kind != GraphicsContextKind.WebGpu)
		{
			parts.Add(description.Kind.ToString());
		}
		else if (description is { Library: { } library, NativeApi: { } nativeApi })
		{
			parts.Add($"{library} on {nativeApi}");
		}

		if (!string.IsNullOrEmpty(description.Adapter))
		{
			parts.Add(description.Adapter);
		}

		return string.Join(", ", parts);
	}
}
#endif
