using System;
using System.Collections.Generic;
using System.Text;
using DirectUI;
using Uno.UI;
using Uno.UI.Helpers.Boxes;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Core;
using Uno.UI.Xaml.Input;
using Uno.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Input;
using Windows.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.Extensions;

namespace Microsoft.UI.Xaml.Documents
{
	public sealed partial class Hyperlink : Span
	{
		private readonly IFocusable _focusableHelper;

		private const string HyperlinkForegroundPressedKey = "HyperlinkForegroundPressed";
		private const string HyperlinkForegroundPointerOverKey = "HyperlinkForegroundPointerOver";
		private const string HyperlinkForeground = nameof(HyperlinkForeground);

		public
			bool Focus(FocusState value)
		{
			//If the App tries to call Focus with an Unfocused state, throw:
			if (FocusState.Unfocused == value)
			{
				throw new ArgumentOutOfRangeException(nameof(value), "Focus method does not allow FocusState.Unfocused");
			}

			var valueNative = value;

			Hyperlink coreHyperlink = this;
			if (coreHyperlink == null)
			{
				// Focus may be called on a disconnected element (when the framework
				// peer has been disassociated from its core peer).  If the core peer
				// has already been disassociated, return 'unfocusable'.
				return false;
			}

			DependencyObject spFocusTarget = null;

			var pFocusManager = VisualTree.GetFocusManagerForElement(this);
			if (pFocusManager == null)
			{
				return false;
			}

			if (coreHyperlink.IsFocusable())
			{
				spFocusTarget = coreHyperlink;
			}

			var result = pFocusManager.SetFocusedElement(
				new FocusMovement(
					spFocusTarget,
					FocusNavigationDirection.None,
					valueNative));
			return result.WasMoved;
		}

		public event TypedEventHandler<Hyperlink, HyperlinkClickEventArgs> Click;

		public
			event RoutedEventHandler GotFocus;

		internal void OnGotFocus(RoutedEventArgs args) => GotFocus?.Invoke(this, args);

		public
			event RoutedEventHandler LostFocus;

		internal void OnLostFocus(RoutedEventArgs args) => LostFocus?.Invoke(this, args);

		// Hyperlink.cpp CHyperlink::UnderlineVisibleResourceDirective: a missing resource means the underline is visible.
		internal static bool UnderlineVisibleResourceDirective()
			=> ResourceResolver.ResolveTopLevelResource(new SpecializedResourceDictionary.ResourceKey("HyperlinkUnderlineVisible"), true) is not false;

		public Hyperlink()
		{
			OnUnderlineStyleChanged();
			_focusableHelper = new FocusableHelper(this);
		}

		#region NavigateUri

		public Uri NavigateUri
		{
			get => (Uri)this.GetValue(NavigateUriProperty);
			set => this.SetValue(NavigateUriProperty, value);
		}

		public static DependencyProperty NavigateUriProperty { get; } =
			DependencyProperty.Register(
				"NavigateUri",
				typeof(Uri),
				typeof(Hyperlink),
				new FrameworkPropertyMetadata(
					defaultValue: default(Uri),
					options: FrameworkPropertyMetadataOptions.Inherits,
					propertyChangedCallback: (s, e) => ((Hyperlink)s).OnNavigateUriChangedPartial((Uri)e.NewValue)
				)
			);
		partial void OnNavigateUriChangedPartial(Uri newNavigateUri);

		#endregion

		#region UnderlineStyle

		public UnderlineStyle UnderlineStyle
		{
			get => (UnderlineStyle)this.GetValue(UnderlineStyleProperty);
			set => this.SetValue(UnderlineStyleProperty, value);
		}

		public static DependencyProperty UnderlineStyleProperty { get; } =
			DependencyProperty.Register(
				"UnderlineStyle",
				typeof(UnderlineStyle),
				typeof(Hyperlink),
				new FrameworkPropertyMetadata(
					defaultValue: UnderlineStyle.Single,
					options: FrameworkPropertyMetadataOptions.Inherits,
					propertyChangedCallback: (s, e) => ((Hyperlink)s).OnUnderlineStyleChanged()
				)
			);

		private void OnUnderlineStyleChanged() => UpdateUnderline();

		// MUX Reference: CHyperlink::UpdateUnderline - Hyperlink.cpp:663-703. When the HyperlinkUnderlineVisible resource
		// is False (the Fluent default), the underline is only drawn in the normal state, except in high contrast.
		private void UpdateUnderline()
		{
			var isNormalState = _pressedPointer is null && !_isLinkNavigationKeyDown && _hoveredPointer is null;
			var underline = UnderlineStyle == UnderlineStyle.Single
				&& (UnderlineVisibleResourceDirective()
					|| Uno.UI.Xaml.Core.CoreServices.Instance.Theming.HasHighContrastTheme()
					|| isNormalState);

			TextDecorations = underline ? TextDecorations.Underline : TextDecorations.None;
		}

		#endregion

		#region Hover
		private Pointer _hoveredPointer;
		internal void SetPointerOver(Pointer pointer)
		{
			_hoveredPointer = pointer;
			SetCurrentForeground();
		}

		internal bool ReleasePointerOver(Pointer pointer)
		{
			if (_hoveredPointer?.Equals(pointer) ?? false)
			{
				_hoveredPointer = null;
				SetCurrentForeground();
				return true;
			}
			else
			{
				return false;
			}
		}
		#endregion

		#region Click
		private Pointer _pressedPointer;
		private bool _isLinkNavigationKeyDown;
		internal void SetPointerPressed(Pointer pointer)
		{
			_pressedPointer = pointer;
			SetCurrentForeground();
		}

		internal bool ReleasePointerPressed(Pointer pointer)
		{
			if (_pressedPointer?.Equals(pointer) ?? false)
			{
				Navigate();

				_pressedPointer = null;
				SetCurrentForeground();
				return true;
			}
			else
			{
				return false;
			}
		}

		// CHyperlink::IsLinkNavigationKey
		private static bool IsLinkNavigationKey(VirtualKey key) => key is VirtualKey.Enter or VirtualKey.Space;

		// CHyperlink::KeyDownEventListener - leaves the event unhandled, so it keeps bubbling to the host.
		internal override void OnKeyDown(VirtualKey key)
		{
			if (IsLinkNavigationKey(key))
			{
				_isLinkNavigationKeyDown = true;
				SetCurrentForeground();
			}
		}

		// CHyperlink::KeyUpEventListener - only navigate when this link saw a navigation key down.
		internal override void OnKeyUp(VirtualKey key)
		{
			if (_isLinkNavigationKeyDown && IsLinkNavigationKey(key))
			{
				_isLinkNavigationKeyDown = false;
				SetCurrentForeground();
				Navigate();
			}
		}

		internal bool AbortPointerPressed(Pointer pointer)
		{
			if (_pressedPointer?.Equals(pointer) ?? false)
			{
				_pressedPointer = null;
				SetCurrentForeground();
				return true;
			}
			else
			{
				return false;
			}
		}

		// Whether a pointer is pressed on or hovering this link.
		internal bool HasPointerState => _pressedPointer is not null || _hoveredPointer is not null;

		internal void AbortAllPointerState()
		{
			_pressedPointer = null;
			_hoveredPointer = null;
			SetCurrentForeground();
		}

		// CHyperlink::Navigate
		internal void Navigate()
		{
			// Raise Click event.
			Click?.Invoke(this, new HyperlinkClickEventArgs { OriginalSource = this });

			OnClick();
		}
		#endregion

		internal void SetCurrentForeground()
		{
			// MUX Reference: CHyperlink::UpdateForegroundColor — Hyperlink.cpp:590-655. State brushes
			// resolve through CCoreServices::LookupThemeResource(theme, key) under the containing
			// element's effective theme, preferring the Hyperlink* keys with the SystemControl*
			// fallbacks, and apply at Animations precedence (SetAnimatedValue).
			var core = Uno.UI.Xaml.Core.CoreServices.Instance;

			// During a theme walk, resolve in the theme being applied, as CHyperlink::NotifyThemeChangedCore does
			// (Hyperlink.cpp:712-715): the containing element only persists its theme once its walk completes.
			var ownerTheme = IsProcessingThemeWalk
				? WalkTheme
				: ThemeResolution.ResolveOwnerTheme(GetContainingFrameworkElement());

			// HYPERLINK_PRESSED covers both a held pointer and a held navigation key.
			if (_pressedPointer is { } || _isLinkNavigationKeyDown)
			{
				var pressedBrush = core.LookupThemeResource(ownerTheme, HyperlinkForegroundPressedKey)
					?? core.LookupThemeResource(ownerTheme, "SystemControlHighlightBaseMediumLowBrush");
				if (pressedBrush is not null)
				{
					this.SetValue(ForegroundProperty, pressedBrush, DependencyPropertyValuePrecedences.Animations);
				}
			}
			else if (_hoveredPointer is { })
			{
				var hoveredBrush = core.LookupThemeResource(ownerTheme, HyperlinkForegroundPointerOverKey)
					?? core.LookupThemeResource(ownerTheme, "SystemControlHyperlinkBaseMediumBrush");
				if (hoveredBrush is not null)
				{
					this.SetValue(ForegroundProperty, hoveredBrush, DependencyPropertyValuePrecedences.Animations);
				}
			}
			else // normal
			{
				// this is close, although not identical, to what the WinUI source does
				this.ClearValue(ForegroundProperty, DependencyPropertyValuePrecedences.Animations);
				if (this.GetCurrentHighestValuePrecedence(ForegroundProperty) == DependencyPropertyValuePrecedences.Local)
				{
					this.SetValue(ForegroundProperty, this.GetValue(ForegroundProperty), DependencyPropertyValuePrecedences.Animations);
				}
				else
				{
					var defaultBrush = core.LookupThemeResource(ownerTheme, HyperlinkForeground)
						?? core.LookupThemeResource(ownerTheme, "SystemControlHyperlinkTextBrush");
					if (defaultBrush is not null)
					{
						this.SetValue(ForegroundProperty, defaultBrush, DependencyPropertyValuePrecedences.Animations);
					}
				}
			}

			UpdateUnderline();
		}

		[GeneratedDependencyProperty(DefaultValue = default(FocusState))]
		public partial FocusState FocusState { get; internal set; }

		public bool IsTabStop
		{
			get { return (bool)GetValue(IsTabStopProperty); }
			set { SetValue(IsTabStopProperty, value); }
		}

		public static DependencyProperty IsTabStopProperty { get; } =
			DependencyProperty.Register(
				nameof(IsTabStop),
				typeof(bool),
				typeof(Hyperlink),
				new FrameworkPropertyMetadata(defaultValue: BoolBoxes.True)
			);

		[GeneratedDependencyProperty(DefaultValue = int.MaxValue)]
		public partial int TabIndex { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(DependencyObject))]
		public partial DependencyObject XYFocusUp { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(DependencyObject))]
		public partial DependencyObject XYFocusDown { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(DependencyObject))]
		public partial DependencyObject XYFocusLeft { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(DependencyObject))]
		public partial DependencyObject XYFocusRight { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(XYFocusNavigationStrategy))]
		public partial XYFocusNavigationStrategy XYFocusDownNavigationStrategy { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(XYFocusNavigationStrategy))]
		public partial XYFocusNavigationStrategy XYFocusLeftNavigationStrategy { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(XYFocusNavigationStrategy))]
		public partial XYFocusNavigationStrategy XYFocusRightNavigationStrategy { get; set; }

		[GeneratedDependencyProperty(DefaultValue = default(XYFocusNavigationStrategy))]
		public partial XYFocusNavigationStrategy XYFocusUpNavigationStrategy { get; set; }
	}
}
