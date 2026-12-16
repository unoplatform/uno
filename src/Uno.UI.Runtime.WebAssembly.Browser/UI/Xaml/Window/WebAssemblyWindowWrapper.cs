#nullable enable

using System;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Uno.Foundation.Logging;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Windows.UI.Text;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Xaml.Controls;
using FontFamilyHelper = Microsoft.UI.Xaml.FontFamilyHelper;
using Windows.Graphics;
using Microsoft.UI.Xaml;
using Uno.Disposables;
using Uno.Extensions;
using Uno.UI.Composition;
using Uno.UI.Dispatching;
using Uno.UI.Hosting;
using Uno.UI.Runtime.WebAssembly.Browser;

namespace Uno.UI.Runtime;

internal partial class WebAssemblyWindowWrapper : NativeWindowWrapperBase
{
	private static WebAssemblyWindowWrapper? _instance;
	private DisplayInformation? _displayInformation;
	private InputPane? _inputPane;

	internal static WebAssemblyWindowWrapper Instance => _instance!;

	public static async Task Initialize()
	{
		_instance = new();
		await NativeMethods.Initialize(_instance);

		typeof(WebAssemblyWindowWrapper).LogTrace()?.Trace($"Initializing {nameof(WebAssemblyWindowWrapper)}");

		_instance._displayInformation = DisplayInformation.GetForCurrentView();
		_instance.RasterizationScale = (float)_instance._displayInformation.RawPixelsPerViewPixel;
		// Refreshes the canvas and the window size along with RasterizationScale: the browser does not always raise
		// a resize when only the ratio changes, and the canvas would keep the old one.
		_instance._displayInformation.DpiChanged += (_, _) => NativeMethods.OnDevicePixelRatioChanged();
		_instance._inputPane = InputPane.GetForCurrentView();
	}

	private WebAssemblyWindowWrapper()
	{
	}

	public override object? NativeWindow => null;

	public override string Title
	{
		get => NativeMethods.GetWindowTitle();
		set => NativeMethods.SetWindowTitle(value);
	}

	protected override IDisposable ApplyFullScreenPresenter()
	{
		SetFullScreenMode(true);
		return Disposable.Create(() => SetFullScreenMode(false));
	}

	public override void Move(PointInt32 position) => NativeMethods.MoveWindow(position.X, position.Y);

	public override void Resize(SizeInt32 size) => NativeMethods.ResizeWindow(size.Width, size.Height);

	private bool SetFullScreenMode(bool turnOn) => NativeMethods.SetFullScreenMode(turnOn);

	internal void RaiseNativeSizeChanged(Size newWindowSize)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			Console.WriteLine($"RaiseNativeSizeChanged({newWindowSize.Width}, {newWindowSize.Height})");
		}

		var bounds = new Rect(default, newWindowSize);
		var size = new Windows.Graphics.SizeInt32((int)(newWindowSize.Width * RasterizationScale), (int)(newWindowSize.Height * RasterizationScale));
		SetGeometry(size, size, bounds, bounds);
	}

	internal void OnNativeVisibilityChanged(bool visible) => IsVisible = visible;

	internal void OnNativeActivated(CoreWindowActivationState state) => ActivationState = state;

	[JSExport]
	private static void OnResize([JSMarshalAs<JSType.Any>] object instance, double width, double height, float scale)
	{
		try
		{
			if (instance is WebAssemblyWindowWrapper windowWrapper)
			{
				windowWrapper.RasterizationScale = scale;
				windowWrapper.RaiseNativeSizeChanged(new(width, height));
			}
			else
			{
				Console.WriteLine($"RaiseNativeSizeChanged target for {instance} does not exist");
			}
		}
		catch (Exception e)
		{
			// A managed exception must not cross back into the JS DOM-event callback.
			// Null-safe: the initial resize runs before Application.Start.
			Application.Current.RaiseRecoverableUnhandledExceptionOrLog(e, typeof(WebAssemblyWindowWrapper));
		}
	}

	[JSExport]
	private static Task OnResizeAsync([JSMarshalAs<JSType.Any>] object instance, double width, double height, float scale)
	{
		OnResize(instance, width, height, scale);

		return Task.CompletedTask;
	}

	// Fed from a visualViewport listener on the JS side. occludedHeight is the height (in the
	// same logical/CSS pixels as the window bounds) the on-screen keyboard covers at the bottom
	// of the viewport, already gated on the invisible text input being focused, so browser-chrome
	// resizes don't reach here. Setting OccludedRect is what drives the shared Skia bring-into-view
	// path (InputPane.OnOccludedRectChanged -> EnsureFocusedElementInViewPartial).
	[JSExport]
	private static void OnViewportOcclusionChanged([JSMarshalAs<JSType.Any>] object instance, double viewportWidth, double viewportHeight, double occludedHeight)
	{
		try
		{
			if (instance is WebAssemblyWindowWrapper wrapper && wrapper._inputPane is { } inputPane)
			{
				inputPane.OccludedRect = occludedHeight > 0
					? new Rect(0, viewportHeight - occludedHeight, viewportWidth, occludedHeight)
					: new Rect(0, 0, 0, 0);

				if (wrapper.Log().IsEnabled(LogLevel.Trace))
				{
					wrapper.Log().Trace($"OnViewportOcclusionChanged: occludedHeight={occludedHeight}, OccludedRect={inputPane.OccludedRect}");
				}
			}
		}
		catch (Exception e)
		{
			// A managed exception must not cross back into the JS DOM-event callback.
			// Null-safe: visualViewport events can fire before Application.Start.
			Application.Current.RaiseRecoverableUnhandledExceptionOrLog(e, typeof(WebAssemblyWindowWrapper));
		}
	}

	[JSExport]
	private static Task OnViewportOcclusionChangedAsync([JSMarshalAs<JSType.Any>] object instance, double viewportWidth, double viewportHeight, double occludedHeight)
	{
		OnViewportOcclusionChanged(instance, viewportWidth, viewportHeight, occludedHeight);

		return Task.CompletedTask;
	}

	// The browser reports focus and page visibility instead of window activation, so map them onto the
	// shared activation path. Beyond raising Window.Activated and Window.VisibilityChanged, which never
	// fired on this target, this is what lets a key released while the browser holds focus - opening
	// dev tools mid-keystroke, switching tab - stop being reported as held afterwards.
	[JSExport]
	private static void OnWindowFocusChanged([JSMarshalAs<JSType.Any>] object instance, bool focused)
	{
		try
		{
			using var syncContextScope = NativeDispatcher.Main.SynchronizationContext.Apply();

			if (instance is WebAssemblyWindowWrapper windowWrapper)
			{
				windowWrapper.OnNativeActivated(focused
					? CoreWindowActivationState.PointerActivated
					: CoreWindowActivationState.Deactivated);
			}
		}
		catch (Exception e)
		{
			// A managed exception must not cross back into the JS DOM-event callback.
			Application.Current.RaiseRecoverableUnhandledExceptionOrLog(e, typeof(WebAssemblyWindowWrapper));
		}
	}

	[JSExport]
	private static Task OnWindowFocusChangedAsync([JSMarshalAs<JSType.Any>] object instance, bool focused)
	{
		OnWindowFocusChanged(instance, focused);

		return Task.CompletedTask;
	}

	[JSExport]
	private static void OnDocumentVisibilityChanged([JSMarshalAs<JSType.Any>] object instance, bool visible)
	{
		try
		{
			using var syncContextScope = NativeDispatcher.Main.SynchronizationContext.Apply();

			if (instance is WebAssemblyWindowWrapper windowWrapper)
			{
				windowWrapper.OnNativeVisibilityChanged(visible);
			}
		}
		catch (Exception e)
		{
			// A managed exception must not cross back into the JS DOM-event callback.
			Application.Current.RaiseRecoverableUnhandledExceptionOrLog(e, typeof(WebAssemblyWindowWrapper));
		}
	}

	[JSExport]
	private static Task OnDocumentVisibilityChangedAsync([JSMarshalAs<JSType.Any>] object instance, bool visible)
	{
		OnDocumentVisibilityChanged(instance, visible);

		return Task.CompletedTask;
	}

	protected override void ShowCore()
	{
		if (Application.Current.FontPreloadTask is { } task)
		{
			task.ContinueWith(_ =>
			{
				NativeDispatcher.Main.Enqueue(() =>
				{
					if (XamlRoot?.Content is FrameworkElement content)
					{
						content.InvalidateArrange();
						content.LayoutUpdated += OnContentLayoutUpdated;

						void OnContentLayoutUpdated(object? sender, object e)
						{
							content.LayoutUpdated -= OnContentLayoutUpdated;

							var compositionTarget = (CompositionTarget)XamlRoot?.Content?.Visual.CompositionTarget!;
							var host = (WebAssemblyBrowserHost)XamlRootMap.GetHostForRoot(XamlRoot!)!;
							compositionTarget.FrameRendered += CompositionTargetOnFrameRendered;

							// FrameRendered comes from the record pass, but InvalidateRender only asks for a present,
							// which a tick can satisfy without recording — and when the target has already painted
							// ahead of time it records nothing, leaving the splash up forever (#23586).
							// RequestNewFrame is what marks the target as needing a record.
							((ICompositionTarget)compositionTarget).RequestNewFrame();
							void CompositionTargetOnFrameRendered()
							{
								compositionTarget.FrameRendered -= CompositionTargetOnFrameRendered;
								host.RemoveSplashScreen();
							}
						}
					}
				});
			});
		}
	}

	internal string CanvasId
		=> NativeMethods.GetCanvasId(this);
}
