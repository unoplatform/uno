using System.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Uno.Disposables;
using Uno.UI.Dispatching;
using Uno.UI.UI.Input.Internal;
using Uno.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI.Core;

namespace Uno.UI.Runtime.MacOS;

internal class MacOSWindowWrapper : NativeWindowWrapperBase, INativeInputNonClientPointerSource
{
	private readonly MacOSWindowNative _nativeWindow;
	private readonly NonClientRegionSet _nonClientRegions = new();
	private bool _geometryUpdateQueued;
	private OverlappedPresenterState _presenterState = OverlappedPresenterState.Restored;

	public MacOSWindowWrapper(MacOSWindowNative nativeWindow, Window window, XamlRoot xamlRoot, Size initialSize) : base(window, xamlRoot)
	{
		_nativeWindow = nativeWindow;
		nativeWindow.Host.Closing += OnWindowClosing;
		nativeWindow.Host.RasterizationScaleChanged += (_, _) => QueueGeometryUpdate();
		nativeWindow.Host.ActivationChanged += (_, e) => OnNativeActivationChanged(e.IsActive, e.ByPointer);
		nativeWindow.Host.SizeChanged += (_, _) => QueueGeometryUpdate();
		nativeWindow.Host.PositionChanged += (_, _) => QueueGeometryUpdate();
		nativeWindow.Host.NonClientHitTest = HitTestNonClient;
		window.AppWindow.TitleBar.Changed += (_, _) => UpdateTitleBar();
		PublishGeometry(initialSize);
	}

	private void QueueGeometryUpdate()
	{
		// AppKit can invoke the move, resize and backing-scale callbacks in the same frame change.
		if (!_geometryUpdateQueued)
		{
			_geometryUpdateQueued = true;
			NativeDispatcher.Main.Enqueue(() =>
			{
				_geometryUpdateQueued = false;
				RefreshWindowGeometry();
			});
		}
	}

	private void RefreshWindowGeometry()
	{
		if (_nativeWindow.Handle is var handle && handle != nint.Zero)
		{
			NativeUno.uno_window_get_content_size(handle, out var width, out var height);
			PublishGeometry(new Size(width, height));
			UpdateTitleBarInsets();
		}
	}

	internal override bool HasNativeCaptionButtons => true;

	protected override void ShowCore() => UpdateTitleBar();

	// The native caption buttons (traffic lights) stay; the content extends under a transparent title bar.
	private void UpdateTitleBar()
	{
		if (_nativeWindow.Handle == nint.Zero || Window?.AppWindow is not { NativeAppWindow: not null } appWindow)
		{
			return;
		}

		var titleBar = appWindow.TitleBar;
		var extend = titleBar.ExtendsContentIntoTitleBar;
		NativeUno.uno_window_set_extends_content_into_title_bar(
			_nativeWindow.Handle,
			extend,
			extend ? titleBar.Height / RasterizationScale : 0,
			titleBar.PreferredHeightOption != TitleBarHeightOption.Collapsed);

		UpdateTitleBarInsets();
	}

	private void UpdateTitleBarInsets()
	{
		if (_nativeWindow.Handle == nint.Zero || Window?.AppWindow.TitleBar is not { } titleBar)
		{
			return;
		}

		var (left, right) = NativeUno.uno_window_get_caption_buttons_bounds(_nativeWindow.Handle, out var minX, out var maxX, out var width)
			? MacOSTitleBarMath.GetInsets(minX, maxX, width, RasterizationScale)
			: (0, 0);
		titleBar.SetInsets(left, right);
	}

	/// <summary>
	/// Visibility and enabled state of the traffic lights: bit 2i is "shown" and bit 2i+1 "enabled" for close, minimize and zoom.
	/// </summary>
	internal int GetCaptionButtonsState()
		=> _nativeWindow.Handle == nint.Zero ? 0 : NativeUno.uno_window_get_caption_buttons_state(_nativeWindow.Handle);

	/// <summary>
	/// What a left-button press at the given content point, in logical pixels, does while extended into the title bar.
	/// </summary>
	internal MacOSNonClientPointerAction HitTestNonClient(double x, double y)
		=> MacOSTitleBarMath.GetPointerAction(
			_nonClientRegions.HitTest(new PointInt32((int)(x * RasterizationScale), (int)(y * RasterizationScale))));

	public void ClearAllRegionRects() => _nonClientRegions.ClearAll();

	public void ClearRegionRects(NonClientRegionKind region) => _nonClientRegions.Clear(region);

	public RectInt32[] GetRegionRects(NonClientRegionKind region) => _nonClientRegions.Get(region);

	public void SetRegionRects(NonClientRegionKind region, RectInt32[] rects) => _nonClientRegions.Set(region, rects);

	internal void OnNativeActivationChanged(bool isActive, bool byPointer)
		=> ActivationState = !isActive
			? CoreWindowActivationState.Deactivated
			: byPointer ? CoreWindowActivationState.PointerActivated : CoreWindowActivationState.CodeActivated;

	public override object NativeWindow => _nativeWindow;

	public override string Title
	{
		get => NativeUno.uno_window_get_title(_nativeWindow.Handle);
		set => NativeUno.uno_window_set_title(_nativeWindow.Handle, value);
	}

	internal protected override void Activate()
	{
		NativeUno.uno_window_activate(_nativeWindow.Handle);
		RefreshWindowGeometry();
	}

	protected override void CloseCore()
	{
		NativeUno.uno_window_close(_nativeWindow.Handle);
	}

	public override void Move(PointInt32 position)
	{
		// user input in physical pixels transformed into logical pixels
		var x = position.X / RasterizationScale;
		var y = position.Y / RasterizationScale;
		NativeUno.uno_window_move(_nativeWindow.Handle, x, y);
	}

	public override void Resize(SizeInt32 size)
	{
		// user input in physical pixels transformed into logical pixels
		var w = size.Width / RasterizationScale;
		var h = size.Height / RasterizationScale;
		if (NativeUno.uno_window_resize(_nativeWindow.Handle, w, h))
		{
			// setFrame completes synchronously. Publish this size before the next Resize can replace it.
			RefreshWindowGeometry();
		}
	}

	public override PointInt32 ConvertLocalToScreen(Point localPoint)
		=> TryConvertLocalToScreen(localPoint, out var screenPoint)
			? screenPoint
			: base.ConvertLocalToScreen(localPoint);

	public override bool TryConvertLocalToScreen(Point localPoint, out PointInt32 screenPoint)
	{
		screenPoint = default;
		if (_nativeWindow.Handle == nint.Zero)
		{
			return false;
		}

		NativeUno.uno_window_convert_local_to_screen(_nativeWindow.Handle, localPoint.X, localPoint.Y, out var x, out var y);
		var scale = RasterizationScale == 0 ? 1 : RasterizationScale;
		screenPoint = new PointInt32((int)Math.Round(x * scale), (int)Math.Round(y * scale));
		return true;
	}

	public override Point ConvertScreenToLocal(PointInt32 screenPoint)
		=> TryConvertScreenToLocal(screenPoint, out var localPoint)
			? localPoint
			: base.ConvertScreenToLocal(screenPoint);

	public override bool TryConvertScreenToLocal(PointInt32 screenPoint, out Point localPoint)
	{
		localPoint = default;
		if (_nativeWindow.Handle == nint.Zero)
		{
			return false;
		}

		var scale = RasterizationScale == 0 ? 1 : RasterizationScale;
		NativeUno.uno_window_convert_screen_to_local(
			_nativeWindow.Handle,
			screenPoint.X / scale,
			screenPoint.Y / scale,
			out var x,
			out var y);
		localPoint = new Point(x, y);
		return true;
	}

	private void PublishGeometry(Size size)
	{
		var scale = (float)_nativeWindow.Host.RasterizationScale;
		StageRasterizationScale(scale);
		NativeUno.uno_window_get_position(_nativeWindow.Handle, out var x, out var y);
		StagePosition(new PointInt32((int)(x * scale), (int)(y * scale)));

		var bounds = new Rect(default, size);
		var fullSize = new SizeInt32((int)(size.Width * scale), (int)(size.Height * scale));
		StageSizes(fullSize, fullSize);
		StageVisibleBounds(bounds);
		StageBounds(bounds);

		if (Window?.AppWindow.Presenter is OverlappedPresenter { Native: MacOSNativeOverlappedPresenter presenter })
		{
			var state = presenter.State;
			if (_presenterState != state)
			{
				_presenterState = state;
				StagePresenterChange();
			}
		}

		PublishChanges();
	}

	private void OnWindowClosing(object? sender, CancelEventArgs e)
	{
		var closingArgs = RaiseClosing();
		e.Cancel = closingArgs.Cancel;
	}

	protected override IDisposable ApplyFullScreenPresenter()
	{
		NativeUno.uno_window_enter_full_screen(_nativeWindow.Handle);
		return Disposable.Create(() => NativeUno.uno_window_exit_full_screen(_nativeWindow.Handle));
	}

	protected override IDisposable ApplyOverlappedPresenter(OverlappedPresenter presenter)
	{
		presenter.SetNative(new MacOSNativeOverlappedPresenter(_nativeWindow, UpdateTitleBar, RefreshWindowGeometry));
		return Disposable.Create(() => presenter.SetNative(null));
	}

	public override bool IsSystemBackdropSupported(Microsoft.UI.Xaml.Media.SystemBackdrop backdrop)
		=> backdrop is Microsoft.UI.Xaml.Media.MicaBackdrop or Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop;

	public override void SetSystemBackdrop(Microsoft.UI.Xaml.Media.SystemBackdrop? backdrop)
	{
		int material = 0; // None
		if (backdrop is Microsoft.UI.Xaml.Media.MicaBackdrop micaBackdrop)
		{
			material = micaBackdrop.Kind == Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt ? 2 : 1;
		}
		else if (backdrop is Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop)
		{
			material = 3;
		}

		NativeUno.uno_window_set_system_backdrop(_nativeWindow.Handle, material);
	}
}
