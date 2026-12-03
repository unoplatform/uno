#nullable enable

using Microsoft.UI.Xaml;
using Uno.UI.Composition.Drawing;
using Uno.UI.Hosting;
using Uno.UI.Runtime.Uwp.Hosting;
using Uno.UI.Runtime.Uwp.Rendering;
using Uno.UI.Xaml.Controls;

namespace Uno.UI.Runtime.Uwp.UI;

/// <summary>
/// The single Uno window, backed by the app's <c>CoreWindow</c>. Input and display information are in the
/// <c>.Keyboard</c>, <c>.Pointers</c> and <c>.DisplayInformation</c> partials.
/// </summary>
internal sealed partial class UwpWindowWrapper : NativeWindowWrapperBase, IXamlRootHost
{
	private readonly UwpHostBuilder _builder;
	private readonly IUwpCoreWindowAdapter _adapter;
	private readonly UwpRenderer _renderer;
	private UwpViewMetrics _metrics;

	public UwpWindowWrapper(Window window, XamlRoot xamlRoot, UwpHostBuilder builder)
		: base(window, xamlRoot)
	{
		_builder = builder;
		_adapter = builder.Adapter;
		_metrics = UwpViewMetrics.Compute(builder);

		_renderer = new UwpRenderer(this, _adapter);

		// TODO (P2): publish bounds (RasterizationScale, SetBoundsAndVisibleBounds, SetSizes) from _metrics and
		// recompute on adapter SizeChanged/DpiChanged; forward Activated/VisibilityChanged/Closed.
		InitializeKeyboard();
		InitializePointers();

		XamlRootMap.Register(xamlRoot, this);
	}

	public override object? NativeWindow => null;

	internal UwpViewMetrics Metrics => _metrics;

	IDrawingFactory? IXamlRootHost.Renderer => _renderer.Factory;

	UIElement? IXamlRootHost.RootElement => Window?.RootElement;

	void IXamlRootHost.InvalidateRender() => _renderer.Invalidate();

	protected override void ShowCore() => _renderer.Invalidate();

	protected override void CloseCore()
	{
		if (XamlRoot is { } xamlRoot)
		{
			XamlRootMap.Unregister(xamlRoot);
		}

		_renderer.Dispose();
	}
}
