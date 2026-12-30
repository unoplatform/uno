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

		private void OnUnderlineStyleChanged()
		{
			TextDecorations = UnderlineStyle == UnderlineStyle.Single
				? TextDecorations.Underline
				: TextDecorations.None;
			UpdateUnderline();
		}

		#endregion

		#region Visual state
		// CHyperlink::m_state: the visual state the containing element's pointer input and the navigation keys set.
		private HyperlinkVisualState _state;
		private bool _isLinkNavigationKeyDown;
		// Whether the underline is hidden in this state (CHyperlink::UpdateUnderline); the containing element's draw reads it.
		private bool _underlineHidden;

		internal HyperlinkVisualState VisualState => _state;

		// Whether the link shows a pointer-over or pressed state.
		internal bool HasPointerState => _state != HyperlinkVisualState.Normal;

		internal bool IsUnderlineHidden => _underlineHidden;

		// CHyperlink::UpdateForegroundColor
		internal void SetVisualState(HyperlinkVisualState state)
		{
			if (_state != state)
			{
				_state = state;
				SetCurrentForeground();
				UpdateUnderline();
			}
		}

		// CHyperlink::UpdateUnderline: with HyperlinkUnderlineVisible false (the Fluent theme's value), a link shows no underline
		// while pointed at or pressed, unless a high contrast theme is on. WinUI sets TextDecorations and lays the text out
		// again; the underline here is only drawn, so the element draws it again and nothing is laid out.
		private void UpdateUnderline()
		{
			var hidden = _state != HyperlinkVisualState.Normal
				&& UnderlineStyle != UnderlineStyle.None
				&& !ThemingHelper.IsHighContrastActive
				&& !UnderlineVisibleResourceDirective();
			if (_underlineHidden != hidden)
			{
				_underlineHidden = hidden;
				(GetContainingFrameworkElement() as ILinkDecorationsHost)?.InvalidateLinkDecorations(this);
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
				SetVisualState(HyperlinkVisualState.Pressed);
			}
		}

		// CHyperlink::KeyUpEventListener - only navigate when this link saw a navigation key down.
		internal override void OnKeyUp(VirtualKey key)
		{
			if (_isLinkNavigationKeyDown && IsLinkNavigationKey(key))
			{
				SetVisualState(HyperlinkVisualState.Normal);
				Navigate();
				_isLinkNavigationKeyDown = false;
			}
		}
		#endregion

		// CHyperlink::Navigate
		internal void Navigate()
		{
			// Raise Click event.
			Click?.Invoke(this, new HyperlinkClickEventArgs { OriginalSource = this });

			OnClick();
		}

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

			if (_state == HyperlinkVisualState.Pressed)
			{
				var pressedBrush = core.LookupThemeResource(ownerTheme, HyperlinkForegroundPressedKey)
					?? core.LookupThemeResource(ownerTheme, "SystemControlHighlightBaseMediumLowBrush");
				if (pressedBrush is not null)
				{
					this.SetValue(ForegroundProperty, pressedBrush, DependencyPropertyValuePrecedences.Animations);
				}
			}
			else if (_state == HyperlinkVisualState.PointerOver)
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

	// CHyperlink's HyperlinkStates.
	internal enum HyperlinkVisualState : byte
	{
		Normal,
		PointerOver,
		Pressed,
	}

	// The element that draws a link's text: it draws the link again when the link's underline shows or hides.
	internal interface ILinkDecorationsHost
	{
		void InvalidateLinkDecorations(Hyperlink link);
	}
}
