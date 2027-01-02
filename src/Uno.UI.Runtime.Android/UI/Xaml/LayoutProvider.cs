using System;
using System.Collections.Generic;
using System.Text;
using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Util;
using Android.Views;
using Android.Widget;
using AndroidX.Core.View;
using Uno.Disposables;
using Uno.UI.Extensions;
using Windows.Graphics.Display;
using Microsoft.UI.Xaml;
using Rect = Android.Graphics.Rect;

namespace Uno.UI
{
	internal class LayoutProvider
	{
		public delegate void KeyboardChangedListener(Rect keyboard);
		public delegate void InsetsChangedListener(Thickness insets);

		public event KeyboardChangedListener? KeyboardChanged;
		public event InsetsChangedListener? InsetsChanged;

		public Thickness Insets { get; internal set; } = new Thickness(0, 0, 0, 0);

		/// <summary>
		/// // Used by legacy visual bounds calculation on devices below API 30. Will always be default value on devices running API 30 and above.
		/// </summary>
		public Rect NavigationBarRect { get; private set; } = new Rect(0, 0, 0, 0);

		private readonly Activity _activity;
		private readonly GlobalLayoutProvider _adjustNothingLayoutProvider, _adjustResizeLayoutProvider;
		private double _cachedDensity;

		public LayoutProvider(Activity activity)
		{
			this._activity = activity;

			_cachedDensity = GetScale();

			_adjustNothingLayoutProvider = new GlobalLayoutProvider(activity, null!, null!)
			{
				SoftInputMode = SoftInput.AdjustNothing | SoftInput.StateUnchanged,
				InputMethodMode = InputMethod.NotNeeded,
			};
			_adjustResizeLayoutProvider = new GlobalLayoutProvider(activity, MeasureLayout, MeasureInsets)
			{
				SoftInputMode = SoftInput.AdjustResize | SoftInput.StateUnchanged,
				InputMethodMode = InputMethod.Needed,
			};
		}

		/// <summary>The content views of the popup windows this provider measures with.</summary>
		internal IEnumerable<View> WindowContentViews => [_adjustNothingLayoutProvider.ContentView!, _adjustResizeLayoutProvider.ContentView!];

		// lifecycle management
		internal void Start(View view)
		{
			if (view?.WindowToken != null)
			{
				// making sure to stop before starting new ones.
				Stop();

				_adjustResizeLayoutProvider.Start(view);
				_adjustNothingLayoutProvider.Start(view);
			}
		}

		internal void Stop()
		{
			_adjustNothingLayoutProvider.Stop();
			_adjustResizeLayoutProvider.Stop();
		}

		private void MeasureLayout(PopupWindow sender)
		{
			var osVersion = Android.OS.Build.VERSION.SdkInt;
			if (osVersion >= Android.OS.BuildVersionCodes.R)
			{
				// Use newer API on 30 and above
				var windowMetrics = _activity.WindowManager!.CurrentWindowMetrics;
				var windowInsets = windowMetrics.WindowInsets;
				var windowBounds = windowMetrics.Bounds;

				var imeInsets = windowInsets.GetInsets(WindowInsets.Type.Ime());
				var windowBottom = windowBounds.Bottom;
				var keyboardHeight = windowBottom - imeInsets.Bottom;

				var keyboardRect = keyboardHeight > 0
					? new Rect(
						0,
						keyboardHeight,
						windowBounds.Right,
						windowBottom)
					: new Rect();

				KeyboardChanged?.Invoke(keyboardRect);
			}
			else
			{
#pragma warning disable 618
#pragma warning disable CA1422 // Validate platform compatibility
				// We can obtain the size of keyboard by comparing the layout of two popup windows
				// where one (AdjustResize) resizes to keyboard and one(AdjustNothing) that doesn't:
				// [size] realMetrics			: screen
				// [size] metrics				: screen - dead zones
				// [rect] displayRect			: screen - (bottom: nav_bar)
				// [rect] adjustNothingFrame	: screen - (top: status_bar) - (bottom: nav_bar)
				// [rect] adjustResizeFrame		: screen - (top: status_bar) - (bottom: keyboard + nav_bar)
				var realMetrics = Get<DisplayMetrics>(_activity.WindowManager!.DefaultDisplay!.GetRealMetrics);
				var metrics = Get<DisplayMetrics>(_activity.WindowManager.DefaultDisplay.GetMetrics);
				var displayRect = Get<Rect>(_activity.WindowManager.DefaultDisplay.GetRectSize);
				var adjustNothingFrame = Get<Rect>(_adjustNothingLayoutProvider.ContentView!.GetWindowVisibleDisplayFrame);
				var adjustResizeFrame = Get<Rect>(_adjustResizeLayoutProvider.ContentView!.GetWindowVisibleDisplayFrame);
#pragma warning restore CA1422 // Validate platform compatibility
#pragma warning restore 618

				var orientation = DisplayInformation.GetForCurrentView().CurrentOrientation;

				// The occluded area runs to the window's bottom: edge-to-edge puts the navigation bar, under the keyboard,
				// inside the window. Like API 30+, end it where the window ends: NativeWindowWrapper sizes it from the real metrics.
				var keyboardRect = adjustResizeFrame.Bottom < adjustNothingFrame.Bottom
					? new Rect(0, adjustResizeFrame.Bottom, realMetrics.WidthPixels, realMetrics.HeightPixels)
					: new Rect(0, adjustResizeFrame.Bottom, realMetrics.WidthPixels, adjustNothingFrame.Bottom);

				switch (orientation)
				{
					case DisplayOrientations.Landscape:
						NavigationBarRect = new Rect(0, 0, metrics.WidthPixels - displayRect.Width(), metrics.HeightPixels);
						break;
					case DisplayOrientations.LandscapeFlipped:
						NavigationBarRect = new Rect(adjustNothingFrame.Width(), 0, metrics.WidthPixels - displayRect.Width(), metrics.HeightPixels);
						break;
					// Miss portrait flipped
					case DisplayOrientations.Portrait:
					default:
						NavigationBarRect = new Rect(0, adjustNothingFrame.Bottom, realMetrics.WidthPixels, realMetrics.HeightPixels);
						break;
				}

				KeyboardChanged?.Invoke(keyboardRect);

				T Get<T>(Action<T> getter) where T : new()
				{
					var result = new T();
					getter(result);

					return result;
				}
			}
		}

		private void MeasureInsets(PopupWindow sender, WindowInsetsCompat? insets)
		{
			var size = insets?.GetInsets(WindowInsetsCompat.Type.SystemBars())
				?.ToThickness()
				?? throw new NotSupportedException("No insets!");

			var systemInsets = PhysicalToLogicalPixels(size);

			InsetsChanged?.Invoke(systemInsets);
		}

		private Thickness PhysicalToLogicalPixels(Thickness size)
		{
			return new Thickness(
				top: PhysicalToLogicalPixels(size.Top),
				left: PhysicalToLogicalPixels(size.Left),
				right: PhysicalToLogicalPixels(size.Right),
				bottom: PhysicalToLogicalPixels(size.Bottom)
			);
		}

		private double PhysicalToLogicalPixels(double value) => value / _cachedDensity;

		private float GetScale()
		{
			float cachedDensity = 0;

			if (Android.App.Application.Context.Resources is { } resources && resources.DisplayMetrics is not null)
			{
				using Android.Util.DisplayMetrics displayMetrics = resources.DisplayMetrics;
				cachedDensity = displayMetrics.Density;
			}

			return cachedDensity;
		}

		private class GlobalLayoutProvider : PopupWindow, ViewTreeObserver.IOnGlobalLayoutListener, AndroidX.Core.View.IOnApplyWindowInsetsListener
		{
			public delegate void GlobalLayoutListener(PopupWindow sender);
			public delegate void WindowInsetsListener(PopupWindow sender, WindowInsetsCompat insets);

			private readonly GlobalLayoutListener _globalListener;
			private readonly WindowInsetsListener _insetsListener;
			private readonly Activity _activity;
			private readonly SerialDisposable _listenerSubscription = new SerialDisposable();

			public GlobalLayoutProvider(Activity activity, GlobalLayoutListener globalListener, WindowInsetsListener insetsListener) : base(activity)
			{
				_activity = activity;
				_globalListener = globalListener;
				_insetsListener = insetsListener;

				ContentView = new LinearLayout(_activity.BaseContext)
				{
					LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
				};
				Width = 0;
				Height = ViewGroup.LayoutParams.MatchParent;
				SetBackgroundDrawable(new ColorDrawable(Color.Transparent));

				// This popup exists only to observe layout and insets, and must stay out of the input
				// path. Zero width does not achieve that on its own: the dispatcher still picks the
				// popup as the target for a touch over it, finds it has no input channel, and drops the
				// event outright rather than falling through -- costing one tap per popup, and there is
				// one popup per activity, so one per open window.
				Focusable = false;
				Touchable = false;
				OutsideTouchable = false;
			}

			// lifecycle management
			public void Start(View view)
			{
				if (!IsShowing)
				{
					var disposables = new CompositeDisposable();
					_listenerSubscription.Disposable = disposables;

					ShowAtLocation(view, GravityFlags.NoGravity, 0, 0);
					disposables.Add(Disposable.Create(() => Dismiss()));


					ContentView!.ViewTreeObserver!.AddOnGlobalLayoutListener(this);
					disposables.Add(Disposable.Create(() => ContentView.ViewTreeObserver.RemoveOnGlobalLayoutListener(this)));

					if (_insetsListener is { })
					{
						ViewCompat.SetOnApplyWindowInsetsListener(view, this);
						disposables.Add(Disposable.Create(() => ViewCompat.SetOnApplyWindowInsetsListener(view, null)));
					}
				}
			}

			public void Stop()
			{
				if (IsShowing)
				{
					_listenerSubscription.Disposable = null;
				}
			}

			// event hook
			public void OnGlobalLayout() => _globalListener?.Invoke(this);

			public WindowInsetsCompat OnApplyWindowInsets(View? v, WindowInsetsCompat? insets)
			{
				_insetsListener?.Invoke(this, insets!);

				return insets!;
			}
		}
	}
}
