#nullable enable

using Uno.UI.Composition.Drawing;

namespace Uno.UI.Runtime.Uwp.Rendering;

internal interface IUwpSwapChain : ISwapChain
{
	/// <summary>Stopwatch ticks the last <see cref="ISwapChain.Present"/> spent presenting, for <see cref="UwpRenderStats"/>.</summary>
	long LastPresentTicks { get; }

	/// <summary>Whether recorded frames still wait for the GPU; the render loop then calls <see cref="FlushCapture"/> when idle.</summary>
	bool HasPendingCapture { get; }

	void FlushCapture();
}
