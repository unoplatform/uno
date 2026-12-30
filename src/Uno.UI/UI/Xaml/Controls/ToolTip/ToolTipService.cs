using System;
using DirectUI;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Uno.Disposables;
using Uno.UI;
using Uno.UI.Xaml.Core;
using Windows.System;
using Windows.UI;


namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Represents a service that provides static methods to display a ToolTip.
/// </summary>
public partial class ToolTipService
{
	internal ToolTipService()
	{
	}

	private static ToolTip m_CurrentToolTip;
	private static uint m_LastEnteredFrameId;
	private static DispatcherTimer m_OpenTimer;
	private static DispatcherTimer m_CloseTimer;

	private static AutomaticToolTipInputMode s_lastEnterInputMode = AutomaticToolTipInputMode.Mouse;

	internal static bool s_bOpeningAutomaticToolTip;

	private static void RegisterToolTip(
		DependencyObject owner,
		FrameworkElement container,
		object toolTipAsObject,
		bool isKeyboardAcceleratorToolTip)
	{
		if (!FeatureConfiguration.ToolTip.UseToolTips)
		{
			// ToolTips are disabled.
			return;
		}

		if (owner is null || container is null)
		{
			// ToolTip must have an owner.
			return;
		}

		var toolTip = ConvertToToolTip(toolTipAsObject);

		toolTip.Placement = GetPlacement(toolTip);
		toolTip.SetAnchor(GetPlacementTarget(container) ?? container);
		toolTip.SetContainer(container);

		if (isKeyboardAcceleratorToolTip)
		{
			ToolTipService.SetKeyboardAcceleratorToolTipObject(owner, toolTip);
		}
		else
		{
			ToolTipService.SetToolTipReference(owner, toolTip);
		}

		toolTip.OwnerEventSubscriptions = SubscribeToEvents(container, toolTip);
	}

	private static bool TryUpdateImplicitToolTip(
		DependencyObject owner,
		FrameworkElement container,
		DependencyProperty property,
		object newValue,
		bool isKeyboardAcceleratorToolTip)
	{
		if (!FeatureConfiguration.ToolTip.UseToolTips)
		{
			return false;
		}

		ToolTip GetCurrent() => isKeyboardAcceleratorToolTip
			? GetKeyboardAcceleratorToolTipObject(owner)
			: GetToolTipReference(owner);

		var current = GetCurrent();
		if (current is not { IsImplicitToolTip: true }
			|| newValue is ToolTip
			|| (newValue is FrameworkElement newElement && newElement.GetParent() is ToolTip))
		{
			// Nothing to reuse, or ConvertToToolTip would not create a new wrapper for this value.
			return false;
		}

		try
		{
			CloseToolTipImpl(current);
		}
		finally
		{
			// A Closed handler may have set the value again or unregistered the wrapper: that nested change wins.
			if (ReferenceEquals(GetCurrent(), current) && Equals(owner.GetValue(property), newValue))
			{
				// PlacementTarget has no change callback, so it is picked up here.
				current.Placement = GetPlacement(current);
				current.SetAnchor(GetPlacementTarget(container) ?? container);
				current.Content = newValue;
			}
		}

		return true;
	}

	private static void UnregisterToolTip(DependencyObject owner, FrameworkElement container, bool isKeyboardAcceleratorToolTip)
	{
		ToolTip toolTipReference = null;
		if (isKeyboardAcceleratorToolTip)
		{
			toolTipReference = ToolTipService.GetKeyboardAcceleratorToolTipObject(owner);
		}
		else
		{
			toolTipReference = ToolTipService.GetToolTipReference(owner);
		}

		if (toolTipReference is null)
		{
			return;
		}

		toolTipReference.OwnerEventSubscriptions?.Dispose();
		toolTipReference.OwnerEventSubscriptions = null;
		CloseToolTipImpl(toolTipReference);

		owner.ClearValue(isKeyboardAcceleratorToolTip ? KeyboardAcceleratorToolTipObjectProperty : ToolTipReferenceProperty);
	}

	private static void OnPlacementChanged(DependencyObject dependencyobject, DependencyPropertyChangedEventArgs e)
	{
		if (GetToolTipReference(dependencyobject) is { } tooltip)
		{
			tooltip.Placement = (PlacementMode)e.NewValue;
		}
	}

	private static void OpenToolTipImpl(ToolTip toolTip, AutomaticToolTipInputMode mode)
	{
		if (m_CurrentToolTip is { })
		{
			// Only one instance of the tooltip can be opened at any time.
			CloseToolTipImpl(m_CurrentToolTip);
		}

		s_lastEnterInputMode = mode;

		if (toolTip is { })
		{
			m_CurrentToolTip = toolTip;

			m_OpenTimer.Start();
			m_CloseTimer?.Stop();
		}
	}

	private static void EnsureOpenTimer()
	{
		if (m_OpenTimer is null)
		{
			m_OpenTimer = new DispatcherTimer();
			m_OpenTimer.Interval = TimeSpan.FromMilliseconds(FeatureConfiguration.ToolTip.ShowDelay);
			m_OpenTimer.Tick += OnOpenTimerTick;
		}
	}

	private static void CloseToolTipImpl(ToolTip toolTip)
	{
		if (m_CurrentToolTip == toolTip)
		{
			m_OpenTimer?.Stop();
			m_CloseTimer?.Stop();

			// WinUI (ToolTip_Partial.cpp, ToolTip::OnIsOpenChanged) clears ToolTipServiceMetadata::m_tpCurrentToolTip
			// when the automatic ToolTip closes; keeping it here would root the closed tooltip and its owner.
			m_CurrentToolTip = null;
		}

		toolTip.IsOpen = false;
	}

	private static void OnOpenTimerTick(object sender, object e)
	{
		m_OpenTimer.Stop();

		if (m_CurrentToolTip is { } toolTip)
		{
			if (toolTip.IsOpen)
			{
				// The app opened it during the show delay. As in WinUI (OpenAutomaticToolTip), the service does not take over a
				// ToolTip it did not open.
				m_CurrentToolTip = null;
				return;
			}

			toolTip.m_inputMode = s_lastEnterInputMode;

			s_bOpeningAutomaticToolTip = true;
			try
			{
				toolTip.IsOpen = true;
			}
			finally
			{
				s_bOpeningAutomaticToolTip = false;
			}
		}

		// WinUI keeps an automatic tooltip open until the pointer or focus leaves.
		// Only close it on a timer when the app opted in with a finite ShowDuration.
		if (FeatureConfiguration.ToolTip.ShowDuration != int.MaxValue)
		{
			if (m_CloseTimer is null)
			{
				m_CloseTimer = new DispatcherTimer();
				m_CloseTimer.Tick += OnCloseTimerTick;
			}
			m_CloseTimer.Interval = TimeSpan.FromMilliseconds(FeatureConfiguration.ToolTip.ShowDuration);
			m_CloseTimer.Start();
		}
	}

	private static void OnCloseTimerTick(object sender, object e)
	{
		m_CloseTimer.Stop();

		if (m_CurrentToolTip is { } toolTip)
		{
			m_CurrentToolTip = null;
			toolTip.IsOpen = false;
		}
	}

	private static IDisposable SubscribeToEvents(FrameworkElement control, ToolTip toolTip)
	{
		// event subscriptions
		if (control.IsLoaded)
		{
			OnOwnerLoaded(control, null);
		}
		control.Loaded += OnOwnerLoaded;
		control.Unloaded += OnOwnerUnloaded;

		return Disposable.Create(() =>
		{
			control.Loaded -= OnOwnerLoaded;
			control.Unloaded -= OnOwnerUnloaded;
			OnOwnerUnloaded(control, null);

			CloseToolTipImpl(toolTip);
		});
	}

	private static void OnOwnerVisibilityChanged(DependencyObject sender, DependencyProperty dp)
	{
		if (sender is FrameworkElement owner && owner.Visibility != Visibility.Visible)
		{
			if (GetToolTipReference(owner) is { } toolTip)
			{
				CloseToolTipImpl(toolTip);
			}
		}
	}

	private static void OnOwnerLoaded(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement owner && GetActualToolTipObject(owner) is { } toolTip)
		{
			owner.PointerEntered += OnPointerEntered;
			owner.GotFocus += OnGotFocus;
			owner.PointerExited += OnPointerOutOrLostFocus;
			owner.PointerCaptureLost += OnPointerOutOrLostFocus;
			owner.PointerCanceled += OnPointerOutOrLostFocus;
			owner.LostFocus += OnPointerOutOrLostFocus;
			owner.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnKeyDown), true);
			if (owner is ButtonBase)
			{
				owner.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressed), true);
			}
			var token = owner.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, OnOwnerVisibilityChanged);
			toolTip.OwnerVisibilitySubscription = Disposable.Create(() =>
			{
				owner.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
			});
		}
	}

	private static void OnOwnerUnloaded(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement owner && GetActualToolTipObject(owner) is { } toolTip)
		{
			CloseToolTipImpl(toolTip);

			owner.PointerEntered -= OnPointerEntered;
			owner.GotFocus -= OnGotFocus;
			owner.PointerExited -= OnPointerOutOrLostFocus;
			owner.PointerCaptureLost -= OnPointerOutOrLostFocus;
			owner.PointerCanceled -= OnPointerOutOrLostFocus;
			owner.LostFocus -= OnPointerOutOrLostFocus;
			owner.RemoveHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnKeyDown));
			if (owner is ButtonBase)
			{
				owner.RemoveHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressed));
			}
			toolTip.OwnerVisibilitySubscription?.Dispose();
			toolTip.OwnerVisibilitySubscription = null;
		}
	}

	private static void OnGotFocus(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement owner && GetActualToolTipObject(owner) is { } toolTip)
		{
			if (toolTip.IsOpen)
			{
				return;
			}

			ContentRoot contentRoot = VisualTree.GetContentRootForElement(owner);

			var focusState = contentRoot?.FocusManager.GetRealFocusStateForFocusedElement();

			// If the source of a programmatic focus was UIA, we should show the tooltip:
			bool shouldShowToolTip = (focusState == FocusState.Keyboard) ||
									 (focusState == FocusState.Programmatic
										&& sender is not null
										&& contentRoot?.InputManager?.GetWasUIAFocusSetSinceLastInput() == true);

			if (shouldShowToolTip)
			{
				EnsureOpenTimer();
				OpenToolTipImpl(toolTip, AutomaticToolTipInputMode.Keyboard);
			}
		}
	}

	private static void OnPointerEntered(object sender, PointerRoutedEventArgs e)
	{
		// Multiple elements can all receive the same PointerEntered at once (from inner-most to outer-most).
		// In this case, the inner-most one is the only one that should be shown,
		// so we are dropping any subsequent events from this frame-id.
		if (e.FrameId == m_LastEnteredFrameId) return;

		if (sender is FrameworkElement owner && GetActualToolTipObject(owner) is { } toolTip)
		{
			if (toolTip.IsOpen) return;

			EnsureOpenTimer();
			m_LastEnteredFrameId = e.FrameId;
			OpenToolTipImpl(toolTip, e.Pointer.PointerDeviceType == UI.Input.PointerDeviceType.Touch ? AutomaticToolTipInputMode.Touch : AutomaticToolTipInputMode.Mouse);
		}
	}

	private static void OnPointerOutOrLostFocus(object sender, object e)
	{
		if (sender is FrameworkElement owner && GetActualToolTipObject(owner) is { } toolTip)
		{
			CloseToolTipImpl(toolTip);
		}
	}

	private static void OnKeyDown(object sender, KeyRoutedEventArgs args)
	{
		if (sender is FrameworkElement owner && GetActualToolTipObject(owner) is { } toolTip)
		{
			switch (args.Key)
			{
				case VirtualKey.Up:
				case VirtualKey.Down:
				case VirtualKey.Left:
				case VirtualKey.Right:
					return;
			}

			CloseToolTipImpl(toolTip);
		}
	}

	private static void OnPointerPressed(object sender, PointerRoutedEventArgs e)
	{
		if (sender is FrameworkElement owner && GetActualToolTipObject(owner) is { } toolTip)
		{
			if (e.GetCurrentPoint(owner).Properties.IsLeftButtonPressed)
			{
				CloseToolTipImpl(toolTip);
			}
		}
	}

	/// <summary>
	/// Called by a <see cref="ToolTip"/> the service opened when it closes, whichever path closed it: the service, the app, or its popup closing.
	/// </summary>
	internal static void OnToolTipClosed(ToolTip toolTip)
	{
		// WinUI clears ToolTipServiceMetadata::m_tpCurrentToolTip in the ToolTip's own IsOpen change rather than in the
		// service's close paths (ToolTip_Partial.cpp, ToolTip::OnIsOpenChanged), so a tooltip closed by a path the service
		// does not drive is not kept as the current one, and with it its owner.
		if (ReferenceEquals(m_CurrentToolTip, toolTip))
		{
			m_CurrentToolTip = null;
		}
	}

	/// <summary>
	/// The tooltip the service is opening or showing, if any; for tests.
	/// </summary>
	internal static ToolTip CurrentToolTipForTesting => m_CurrentToolTip;
}
