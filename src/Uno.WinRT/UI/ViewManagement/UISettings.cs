#pragma warning disable 108 // new keyword hiding
#pragma warning disable 114 // new keyword hiding
using System;
using System.Collections.Concurrent;
using Microsoft.UI;
using Uno;
using Uno.Helpers.Theming;
using Windows.Foundation;
using Windows.UI.Core;

namespace Windows.UI.ViewManagement
{
	/// <summary>
	/// Contains a set of common app user interface settings and operations.
	/// </summary>
	/// <remarks>Events on this class are fired as long as the instance is alive.
	/// To ensure the class does not get garbage collected, keep a strong reference to it.</remarks>
	public partial class UISettings
	{
		private static readonly ConcurrentDictionary<WeakReference<UISettings>, object> _instances = new ConcurrentDictionary<WeakReference<UISettings>, object>();
		private readonly WeakReference<UISettings> _weakReference;

		public UISettings()
		{
			_weakReference = new WeakReference<UISettings>(this);
			_instances.TryAdd(_weakReference, null);
		}

		~UISettings()
		{
			_instances.TryRemove(_weakReference, out var _);
		}

		internal static void OnColorValuesChanged()
		{
			foreach (var instance in _instances)
			{
				var weakReference = instance.Key;
				if (weakReference.TryGetTarget(out var uiSettings))
				{
					uiSettings._colorValuesChanged?.Invoke(uiSettings, null);
				}
			}
		}

		internal static void OnTextScaleFactorChanged()
		{
			foreach (var instance in _instances)
			{
				var weakReference = instance.Key;
				if (weakReference.TryGetTarget(out var uiSettings))
				{
					uiSettings.TextScaleFactorChanged?.Invoke(uiSettings, null);
				}
			}
		}

		private TypedEventHandler<UISettings, object> _colorValuesChanged;

		/// <summary>
		/// Occurs when color values have changed.
		/// </summary>
		/// <remarks>
		/// Adding a handler starts observing the system theme and accent color, so the event is raised for the
		/// light/dark, accent color and high contrast changes the platform reports, even when no
		/// <c>Application</c> has been initialized.
		/// </remarks>
		public event TypedEventHandler<UISettings, object> ColorValuesChanged
		{
			add
			{
				_colorValuesChanged += value;
				SystemThemeHelper.ObserveThemeChanges();
				AccentColorHelper.ObserveChanges();
			}
			remove => _colorValuesChanged -= value;
		}

		/// <summary>
		/// Starts observing OS text scale factor changes.
		/// On Skia desktop, subscribes to the <see cref="ITextScaleFactorExtension"/>.
		/// No-op on other platforms (they use their own change notification mechanisms).
		/// </summary>
		internal static void ObserveTextScaleFactorChanges()
		{
			ObserveTextScaleFactorChangesPlatform();
		}

		static partial void ObserveTextScaleFactorChangesPlatform();

#pragma warning disable 67 // Event is never used — used by platform-specific partials
		internal static event global::System.EventHandler TextScaleFactorChangedInternal;
#pragma warning restore 67

#if !__ANDROID__
		public bool AnimationsEnabled => true;
#endif

		public Color GetColorValue(UIColorType desiredColor)
		{
			if (SystemThemeHelper.HighContrastSystemColors is { } colors)
			{
				return desiredColor switch
				{
					UIColorType.Background => colors.WindowColor,
					UIColorType.Foreground => colors.WindowTextColor,
					_ => GetDefaultColorValue(desiredColor),
				};
			}

			return GetDefaultColorValue(desiredColor);
		}

		private static Color GetDefaultColorValue(UIColorType desiredColor)
		{
			var systemTheme = SystemThemeHelper.SystemTheme;
			return desiredColor switch
			{
				UIColorType.Background =>
					systemTheme == SystemTheme.Light ? Colors.White : Colors.Black,
				UIColorType.Foreground =>
					systemTheme == SystemTheme.Light ? Colors.Black : Colors.White,
				UIColorType.Accent => AccentColorHelper.CurrentPalette.Accent,
				UIColorType.AccentDark1 => AccentColorHelper.CurrentPalette.Dark1,
				UIColorType.AccentDark2 => AccentColorHelper.CurrentPalette.Dark2,
				UIColorType.AccentDark3 => AccentColorHelper.CurrentPalette.Dark3,
				UIColorType.AccentLight1 => AccentColorHelper.CurrentPalette.Light1,
				UIColorType.AccentLight2 => AccentColorHelper.CurrentPalette.Light2,
				UIColorType.AccentLight3 => AccentColorHelper.CurrentPalette.Light3,
				_ => Colors.Transparent
			};
		}

		[NotImplemented]
		public uint CaretBlinkRate
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "CaretBlinkRate");
				return 1;
			}
		}

		[NotImplemented]
		public bool CaretBrowsingEnabled
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "CaretBrowsingEnabled");
				return false;
			}
		}

		[NotImplemented]
		public uint CaretWidth
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "CaretWidth");
				return 1;
			}
		}

		[NotImplemented]
		public global::Windows.Foundation.Size CursorSize
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "CaretWidth");
				return new Foundation.Size(1, 10);
			}
		}

		[NotImplemented]
		public uint DoubleClickTime
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "DoubleClickTime");
				return 250;
			}
		}

		[NotImplemented]
		public global::Windows.UI.ViewManagement.HandPreference HandPreference
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "HandPreference");
				return global::Windows.UI.ViewManagement.HandPreference.RightHanded;
			}
		}

		[NotImplemented]
		public uint MessageDuration
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "MessageDuration");
				return 0;
			}
		}

		[NotImplemented]
		public uint MouseHoverTime
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "MouseHoverTime");
				return 0;
			}
		}

		[NotImplemented]
		public global::Windows.Foundation.Size ScrollBarArrowSize
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "ScrollBarArrowSize");
				return new Foundation.Size(10, 10);
			}
		}

		[NotImplemented]
		public global::Windows.Foundation.Size ScrollBarSize
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "ScrollBarSize");
				return new Foundation.Size(10, 10);
			}
		}

		[NotImplemented]
		public global::Windows.Foundation.Size ScrollBarThumbBoxSize
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "ScrollBarThumbBoxSize");
				return new Foundation.Size(10, 10);
			}
		}

		// TextScaleFactor: platform-specific implementations in UISettings.Android.cs,
		// UISettings.UIKit.cs, UISettings.skia.cs. Fallback for WASM/reference/unit tests:
#if !__ANDROID__ && !__APPLE_UIKIT__ && !__SKIA__
		public double TextScaleFactor => 1.0;
		internal static double GetTextScaleFactorValue() => 1.0;
#endif

		[NotImplemented]
		public bool AdvancedEffectsEnabled
		{
			get
			{
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "AdvancedEffectsEnabled");
				return true;
			}
		}

		[NotImplemented]
		public bool AutoHideScrollBars { get; internal set; } = true;

		[NotImplemented]
		public global::Windows.UI.Color UIElementColor(global::Windows.UI.ViewManagement.UIElementType desiredElement)
		{
			global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.UI.ViewManagement.UISettings", "UIElementColor");
			return Colors.Black;
		}

		public event TypedEventHandler<UISettings, object> TextScaleFactorChanged;

#pragma warning disable 67
		[global::Uno.NotImplemented]
		public event global::Windows.Foundation.TypedEventHandler<global::Windows.UI.ViewManagement.UISettings, object> AdvancedEffectsEnabledChanged;
#pragma warning restore 67
	}
}
