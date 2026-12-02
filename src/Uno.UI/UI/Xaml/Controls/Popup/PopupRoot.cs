using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.Disposables;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.DataBinding;
using Windows.Foundation;
using Windows.System;

using _WindowActivatedEventArgs = Microsoft.UI.Xaml.WindowActivatedEventArgs;
using WinUICoreServices = Uno.UI.Xaml.Core.CoreServices;

namespace Microsoft.UI.Xaml.Controls.Primitives;

internal partial class PopupRoot : Canvas
{
	// A linked list of open popups. The most recently opened is at the head.
	private readonly LinkedList<ManagedWeakReference> _openPopups = new();

	private readonly SerialDisposable _subscriptions = new();

	// The window whose Activated event is subscribed to, and the size the XamlRoot was last seen at.
	private Window _activatedWindow;
	private Size _xamlRootSize;

	public PopupRoot()
	{
		KeyDown += OnKeyDown;
		Loaded += OnRootLoaded;
		Unloaded += OnRootUnloaded;

		// See https://github.com/unoplatform/uno/issues/16358#issuecomment-2115276460
		// This is a hack to prevent Unfocus from being called.
		PointerReleased += (_, e) => e.Handled = true;
	}

	private void OnRootLoaded(object sender, RoutedEventArgs args)
	{
		if (XamlRoot is { } xamlRoot)
		{
			// Let go of an earlier subscription first, as its disposal clears _activatedWindow.
			_subscriptions.Disposable = null;

			CompositeDisposable disposables = new();

			_xamlRootSize = xamlRoot.Size;
			xamlRoot.Changed += OnXamlRootChanged;
			disposables.Add(() => xamlRoot.Changed -= OnXamlRootChanged);

			if (xamlRoot.HostWindow is { } window)
			{
				_activatedWindow = window;
				window.Activated += OnWindowActivated;
				disposables.Add(() =>
				{
					window.Activated -= OnWindowActivated;
					_activatedWindow = null;
				});
			}

			_subscriptions.Disposable = disposables;
		}
	}

	// As in WinUI (Popup_Partial.cpp OnXamlRootChanged), only a change of size dismisses. The event is also raised
	// when the scale or the visibility of the host changes.
	private void OnXamlRootChanged(object sender, object args)
	{
		if (XamlRoot is { } xamlRoot && xamlRoot.Size != _xamlRootSize)
		{
			_xamlRootSize = xamlRoot.Size;
			CloseLightDismissablePopups();
		}
	}

	private void OnWindowActivated(object sender, _WindowActivatedEventArgs e)
	{
		// As in WinUI (Popup_Partial.cpp OnWindowActivated), only the deactivation of the window dismisses.
		// A popup that was opened, or kept open, while the window was inactive stays when it is activated.
		if (e.WindowActivationState != WindowActivationState.Deactivated
			|| FeatureConfiguration.Popup.PreventLightDismissOnWindowDeactivated)
		{
			return;
		}

		// As in WinUI (Popup_Partial.cpp OnXamlLostFocus), a popup without a child stays open, for compatibility with
		// Windows 8 applications.
		CloseLightDismissablePopups(keepPopupsWithoutChild: true);
	}

	// In WinUI a popup registers for the activation of its window when it opens (Popup_Partial.cpp
	// RegisterForWindowActivatedEvents), so the handlers the application added before that are raised first and
	// find the popup still open. Subscribing again when a popup opens gives the same order.
	private void MoveWindowActivatedHandlerLast()
	{
		if (_activatedWindow is { } window)
		{
			window.Activated -= OnWindowActivated;
			window.Activated += OnWindowActivated;
		}
	}

	private void OnRootUnloaded(object sender, RoutedEventArgs args)
	{
		_subscriptions.Disposable = null;
	}

	internal void CloseLightDismissablePopups(bool keepPopupsWithoutChild = false)
	{
		var node = _openPopups.First;
		while (node != null)
		{
			var next = node.Next;
			if (node.Value.TryGetTarget<Popup>(out var popup)
				&& popup.IsLightDismissEnabled
				&& !(keepPopupsWithoutChild && popup.Child is null))
			{
				if (popup.AssociatedFlyout is { } flyout)
				{
					flyout.Hide();
				}
				else
				{
					popup.IsOpen = false;
				}
			}
			node = next;
		}
	}

	// MUX Reference: Popup.cpp CPopupRoot::NotifyThemeChanged (lines 5451-5485)
	// PopupRoot should NEVER store a theme. Its GetTheme() must always return
	// Theme.None so that popup content entering the visual tree under PopupRoot
	// does not accidentally inherit PopupRoot's theme during deferred Loading.
	// Instead, PopupRoot only sets a flag and propagates to open popups.
	//
	// In WinUI, the ASSERT is: ASSERT(GetTheme() == Theming::Theme::None);
	// MUX Reference: Popup.h:913-914 — m_hasThemeChanged
	// "Has theme ever changed from startup theme?" — used when popups are
	// added to the open list (CompleteAdditionToOpenPopupList) to notify
	// non-parented popups that missed the theme walk while they were closed.
	private bool _hasThemeChanged;

	internal override void NotifyThemeChangedCore(Theme theme, bool forceRefresh)
	{
		// Do NOT call base — PopupRoot must not update its own theme bindings,
		// propagate to visual children (PopupPanels), or persist a theme.
		// Open popups are handled exclusively via the open-popup list below.
		_hasThemeChanged = true;

		// Notify open popups
		var node = _openPopups.First;
		while (node != null)
		{
			var next = node.Next;
			if (node.Value.TryGetTarget<Popup>(out var popup))
			{
				// Notification propagates to unloading popups too
				if (ShouldPopupRootNotifyThemeChange(popup))
				{
					popup.NotifyThemeChanged(theme, forceRefresh);
				}
			}
			node = next;
		}
	}

	protected override void OnChildrenChanged()
	{
		base.OnChildrenChanged();
	}

	protected override Size MeasureOverride(Size availableSize)
	{
		Size size = default;
		foreach (var child in Children)
		{
			if (!(child is PopupPanel))
			{
				continue;
			}
			// Note that we should always be arranged with the full size of the window, so we don't care too much about the return value here.
			size = MeasureElement(child, availableSize);
		}
		return size;
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		foreach (var child in Children)
		{
			if (!(child is PopupPanel panel))
			{
				continue;
			}

			child.EnsureLayoutStorage();
			// Note: The popup alignment is ensure by the PopupPanel itself
			ArrangeElement(child, new Rect(new Point(), finalSize));
		}

		return finalSize;
	}

	internal IDisposable OpenPopup(Popup popup)
	{
		if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
		{
			this.Log().Debug($"Opening popup");
		}

		var popupPanel = popup.PopupPanel;
		Children.Add(popupPanel);
		var disposable = RegisterOpenPopup(popup);

		// MUX Reference: CPopupRoot::CompleteAdditionToOpenPopupList (lines 4366-4400)
		// If app's theme has changed, notify popup (:4375-4379) — a non-parented popup missed the
		// theme walks while it was closed; parented popups (ShouldPopupRootNotifyThemeChange == false)
		// already received the theme from their parent's walk.
		// The per-root _hasThemeChanged flag carries WinUI's "has theme ever changed from startup
		// theme?" semantic (Popup.h:913-914), but popup roots created after an app theme switch
		// (secondary windows/islands) never saw that walk, so the core-level flag — set by the same
		// CCoreServices::NotifyThemeChange that notifies the main popup root (xcpcore.cpp:8051) —
		// backs it up.
		if ((_hasThemeChanged || WinUICoreServices.Instance.HasThemeEverChanged)
			&& ShouldPopupRootNotifyThemeChange(popup))
		{
			// MUX: popup.cpp:4378 — pPopup->NotifyThemeChanged(GetContext()->GetFrameworkTheming()->GetTheme())
			popup.NotifyThemeChanged(WinUICoreServices.Instance.Theming.GetTheme());
		}

		return Disposable.Create(() =>
		{
			if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
			{
				this.Log().Debug($"Closing popup");
			}

			Children.Remove(popupPanel);

			disposable.Dispose();
		});
	}

	// Should PopupRoot notify this popup of app's theme change?
	// MUX Reference: CPopup::ShouldPopupRootNotifyThemeChange (lines 3628-3640)
	// An AppBar gets theme change notification from its owner page.
	// A parented popup gets theme change notification from its parent.
	// (A popup parented to PopupRoot itself counts as non-parented, matching WinUI where only
	// Popup.Child — never the Popup — parents to PopupRoot.)
	// TODO Uno: WinUI also skips the ApplicationBarService popup (IsApplicationBarService), but Uno's
	// Page does not forward theme changes to its app bars, so that popup is still notified here.
	private static bool ShouldPopupRootNotifyThemeChange(Popup popup)
		=> VisualTreeHelper.GetParent(popup) is null or PopupRoot;

	internal IDisposable RegisterOpenPopup(IPopup popup)
	{
		CleanupPopupReferences();

		var popupRegistration = _openPopups.FirstOrDefault(
			p => p.TryGetTarget<IPopup>(out var target) && target == popup);

		if (popupRegistration is null)
		{
			popupRegistration = WeakReferencePool.RentWeakReference(popup, popup);

			// Insert at head so the most recently opened popup is first
			_openPopups.AddFirst(popupRegistration);

			MoveWindowActivatedHandlerLast();
		}

		return Disposable.Create(() => _openPopups.Remove(popupRegistration));
	}

	private void CleanupPopupReferences()
	{
		var node = _openPopups.First;
		while (node != null)
		{
			var next = node.Next;
			if (!node.Value.TryGetTarget<object>(out _))
			{
				_openPopups.Remove(node);
			}
			node = next;
		}
	}

	// The ESC key closes the topmost light-dismiss-enabled popup.
	// Handling must be done by CPopupRoot because the popups reparent their children to be under CPopupRoot,
	// so routed events from beneanth the popups route to CPopupRoot and skip the popups themselves.
	protected void OnKeyDown(object sender, KeyRoutedEventArgs args)
	{
		if (args.Key == VirtualKey.Escape)
		{
			var didCloseAPopup = CloseTopmostPopup(FocusState.Keyboard, PopupFilter.LightDismissOrFlyout);
			args.Handled = didCloseAPopup;
		}
	}
}
