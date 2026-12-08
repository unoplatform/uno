#nullable enable

using System;
using Windows.UI.Core;
using Microsoft.UI.Xaml;
using Uno.Disposables;
using Uno.UI.Composition.Drawing;
using Uno.UI.Hosting;
using Uno.UI.Runtime.Uwp.Hosting;
using Uno.UI.Runtime.Uwp.Rendering;
using Uno.UI.Xaml.Controls;
using Windows.Graphics;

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
	private bool _closed;

	public UwpWindowWrapper(Window window, XamlRoot xamlRoot, UwpHostBuilder builder)
		: base(window, xamlRoot)
	{
		_builder = builder;
		_adapter = builder.Adapter;
		_metrics = UwpViewMetrics.Compute(builder);

		_renderer = new UwpRenderer(this, builder);

		// The XamlRoot is already associated (base ctor), so the bounds can be published synchronously.
		ApplyMetrics();
		IsVisible = _adapter.IsVisible;

		_adapter.SizeChanged += OnAdapterSizeChanged;
		_adapter.DpiChanged += OnAdapterDpiChanged;
		_adapter.Activated += OnAdapterActivated;
		_adapter.VisibilityChanged += OnAdapterVisibilityChanged;
		_adapter.Closed += OnAdapterClosed;

		InitializeKeyboard();
		InitializePointers();

		// Registered last: it asks this wrapper for any frame requested before it existed, which needs the renderer.
		XamlRootMap.Register(xamlRoot, this);

		UwpDemoScript.TryStart(this, _adapter);
	}

	public override object? NativeWindow => null;

	internal UwpViewMetrics Metrics => _metrics;

	public override string Title
	{
		get => base.Title;
		set
		{
			base.Title = value;
			_adapter.SetTitle(value);
		}
	}

	IDrawingFactory? IXamlRootHost.Renderer => _renderer.Factory;

	UIElement? IXamlRootHost.RootElement => Window?.RootElement;

	void IXamlRootHost.InvalidateRender() => _renderer.Invalidate();

	public override void Resize(SizeInt32 size)
	{
		if (size.Width > 0 && size.Height > 0)
		{
			var viewPerPhysical = 1 / _adapter.RawPixelsPerViewPixel;
			_adapter.TryResize(size.Width * viewPerPhysical, size.Height * viewPerPhysical);
		}
	}

	protected override IDisposable ApplyFullScreenPresenter()
	{
		_adapter.TryEnterFullScreen();
		return Disposable.Create(_adapter.ExitFullScreen);
	}

	protected override void ShowCore() => _renderer.Invalidate();

	protected override void CloseCore()
	{
		TearDown();

		// The CoreWindow is the app's only window and can't be closed on its own, so closing it ends the app.
		if (Application.Current?.DispatcherShutdownMode != DispatcherShutdownMode.OnExplicitShutdown)
		{
			_adapter.Exit();
		}
	}

	private void TearDown()
	{
		if (_closed)
		{
			return;
		}

		_closed = true;

		_adapter.SizeChanged -= OnAdapterSizeChanged;
		_adapter.DpiChanged -= OnAdapterDpiChanged;
		_adapter.Activated -= OnAdapterActivated;
		_adapter.VisibilityChanged -= OnAdapterVisibilityChanged;
		_adapter.Closed -= OnAdapterClosed;

		if (XamlRoot is { } xamlRoot)
		{
			XamlRootMap.Unregister(xamlRoot);
		}

		_renderer.Dispose();
	}

	private void ApplyMetrics()
	{
		_metrics = UwpViewMetrics.Compute(_builder);
		RasterizationScale = (float)_metrics.RasterizationScale;
		SetBoundsAndVisibleBounds(_metrics.Bounds, _metrics.VisibleBounds);
		SetSizes(_metrics.PhysicalSize, _metrics.PhysicalSize);
	}

	private void OnAdapterSizeChanged(object? sender, EventArgs e)
	{
		ApplyMetrics();
		_renderer.Invalidate();
	}

	private void OnAdapterDpiChanged(object? sender, EventArgs e)
	{
		ApplyMetrics();
		_displayInformation?.NotifyDpiChanged();
		_renderer.Invalidate();
	}

	private void OnAdapterActivated(object? sender, UwpActivationState state)
		=> ActivationState = state switch
		{
			UwpActivationState.Deactivated => CoreWindowActivationState.Deactivated,
			UwpActivationState.PointerActivated => CoreWindowActivationState.PointerActivated,
			_ => CoreWindowActivationState.CodeActivated,
		};

	private void OnAdapterVisibilityChanged(object? sender, bool visible)
	{
		IsVisible = visible;
		if (visible)
		{
			// Frames skipped while hidden are only presented by the next tick.
			_renderer.Invalidate();
		}
	}

	// The system is closing the CoreWindow: there is nothing to cancel, so this only informs the listeners.
	private void OnAdapterClosed(object? sender, EventArgs e)
	{
		RaiseClosing();
		TearDown();
	}
}
