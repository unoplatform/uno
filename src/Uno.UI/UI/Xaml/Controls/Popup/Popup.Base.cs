using System;
using DirectUI;
using Uno.UI;
using Uno.UI.DataBinding;
using Uno.UI.Helpers.Boxes;
using Uno.UI.Xaml.Controls;
using Uno.UI.Xaml.Core;
using Windows.Foundation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinUICoreServices = Uno.UI.Xaml.Core.CoreServices;

namespace Microsoft.UI.Xaml.Controls.Primitives;

public partial class Popup : FrameworkElement, IPopup, IBackButtonListener
{
	private ManagedWeakReference _lastFocusedElement;
	private FocusState _lastFocusState = FocusState.Unfocused;
	private IDisposable _openPopupRegistration;
	private FrameworkElement _trackedPlacementTarget;

	private static readonly TypedEventHandler<FrameworkElement, EffectiveViewportChangedEventArgs> _onEffectiveViewportChangedWhileOpen =
		static (sender, _) => ((Popup)sender).PopupPanel?.InvalidateArrange();

	public event EventHandler<object> Closed;
	public event EventHandler<object> Opened;

	/// <summary>
	/// Defines a custom layouter which overrides the default placement logic of the <see cref="PopupPanel"/>
	/// </summary>
	internal IDynamicPopupLayouter CustomLayouter { get; set; }

	/// <summary>
	/// Controls whether the Popup should propagate its own DataContext to its Child.
	///
	/// This is particularly useful when the child is a direct dependency of an entered UIElement
	/// while the popup is not (e.g. ToolTip created through ToolTipService)
	/// </summary>
	internal bool PropagatesDataContextToChild { get; set; } = true;

	internal override void OnPropertyChanged2(DependencyPropertyChangedEventArgs args)
	{
		if (args.Property == AllowFocusOnInteractionProperty ||
			args.Property == AllowFocusWhenDisabledProperty)
		{
			PropagateFocusProperties();
		}
		else if (args.Property == PlacementTargetProperty && IsOpen)
		{
			TrackPlacementTarget(isOpen: true);
		}

		base.OnPropertyChanged2(args);
	}

	private void TrackPlacementTarget(bool isOpen)
	{
		// Flyouts place their popup once, when it opens.
		var target = isOpen && AssociatedFlyout is null ? PlacementTarget : null;
		if (target == _trackedPlacementTarget)
		{
			return;
		}

		if (_trackedPlacementTarget is { } previous)
		{
			previous.EffectiveViewportChanged -= OnPlacementTargetEffectiveViewportChanged;
		}

		_trackedPlacementTarget = target;
		if (target is not null)
		{
			target.EffectiveViewportChanged += OnPlacementTargetEffectiveViewportChanged;
		}
	}

	private void OnPlacementTargetEffectiveViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
		=> PopupPanel?.InvalidateArrange();

	private protected override void OnUnloaded()
	{
		IsOpen = false;
		OnUnloadedPartial();
		base.OnUnloaded();
	}

	partial void OnUnloadedPartial();

	/// <inheritdoc />
	protected override Size MeasureOverride(Size availableSize)
	{
		// As the Child is NOT part of the visual tree, it does not have to be measured
		return new Size(Width, Height).FiniteOrDefault(default);
	}

	/// <inheritdoc />
	protected override Size ArrangeOverride(Size finalSize)
	{
		// As the Child is NOT part of the visual tree, it does not have to be arranged,
		// but we need to manually propagate Translation
		PopupPanel.Translation = Translation;
		return finalSize;
	}

	partial void OnIsOpenChangedPartial(bool oldIsOpen, bool newIsOpen)
	{
		if (newIsOpen)
		{
			//set up back button support if necessary
			if (DXamlCore.Current.BackButtonSupported && ShouldDismiss(DismissalTriggerFlags.BackPress))
			{
				BackButtonIntegration.RegisterListener(this);
			}

			var xamlRoot = XamlRoot ?? Child?.XamlRoot ?? WinUICoreServices.Instance.ContentRootCoordinator.Unsafe_IslandsIncompatible_CoreWindowContentRoot?.XamlRoot;

			if (xamlRoot != XamlRoot)
			{
				XamlRoot = xamlRoot;
			}

			if (xamlRoot is not null)
			{
				_openPopupRegistration = xamlRoot.VisualTree.PopupRoot.RegisterOpenPopup(this);
			}

			// The child is laid out in the PopupRoot from this popup's (or its placement target's) position, so it must be
			// re-arranged when an ancestor scrolls or moves them, which doesn't invalidate the PopupPanel.
			EffectiveViewportChanged += _onEffectiveViewportChangedWhileOpen;
			TrackPlacementTarget(isOpen: true);

			if (IsLightDismissEnabled || AssociatedFlyout is { })
			{
				if (IsLightDismissEnabled)
				{
					m_fIsLightDismiss = true;
				}

				// Store last focused element
				var focusManager = VisualTree.GetFocusManagerForElement(this);
				var focusedElement = focusManager?.FocusedElement as UIElement;
				var focusState = focusManager?.GetRealFocusStateForFocusedElement() ?? FocusState.Unfocused;
				if (focusedElement != null && focusState != FocusState.Unfocused)
				{
					_lastFocusedElement = WeakReferencePool.RentWeakReference(this, focusedElement);
					_lastFocusState = focusState;
				}

				// Usually, FrameworkElements handle focus management inside OnLoaded/OnUnloaded,
				// but since popups are (un)loaded, we have to do it here.
				if (m_shouldTakeFocus && Child is FrameworkElement fw && fw.AllowFocusOnInteraction)
				{
					// Give the child focus if allowed
					Focus(FocusState.Programmatic);
				}
			}
		}
		else
		{
			_openPopupRegistration?.Dispose();
			EffectiveViewportChanged -= _onEffectiveViewportChangedWhileOpen;
			TrackPlacementTarget(isOpen: false);

			BackButtonIntegration.UnregisterListener(this);

			if (IsLightDismissEnabled)
			{
				var focusManager = VisualTree.GetFocusManagerForElement(this);
				var focusedElement = focusManager?.FocusedElement as UIElement;

				if (_lastFocusedElement != null && _lastFocusedElement.Target is UIElement target && focusedElement != target)
				{
#if __SKIA__
					// Ported from: Popup.cpp Close (lines 1233-1244)
					// When restoring focus to an element inside an opened text control flyout,
					// use Keyboard focus instead of Pointer to preserve selection highlight.
					var focusState = _lastFocusState;
					if (focusState == FocusState.Pointer
						&& Internal.TextControlFlyoutHelper.IsElementChildOfOpenedFlyout(target))
					{
						focusState = FocusState.Keyboard;
					}
					target.Focus(focusState);
#else
					target.Focus(_lastFocusState);
#endif
					_lastFocusedElement = null;
				}
			}

			m_fIsLightDismiss = false;
		}
	}

	partial void OnChildChangedPartial(UIElement oldChild, UIElement newChild)
	{
		if (oldChild is FrameworkElement oldChildFe && oldChildFe.LogicalParentOverride == this)
		{
			oldChildFe.SetLogicalParent(null);
		}
		if (newChild is FrameworkElement newChildFe)
		{
			newChildFe.SetLogicalParent(this);
		}

		if (oldChild is DependencyObject provider &&
			provider.DataContextPropertyInternal is { } providerDataContextProperty &&
			provider.ReadLocalValue(providerDataContextProperty) != DependencyProperty.UnsetValue)
		{
			provider.ClearValue(AllowFocusOnInteractionProperty, DependencyPropertyValuePrecedences.Local);
			provider.ClearValue(AllowFocusWhenDisabledProperty, DependencyPropertyValuePrecedences.Local);
		}

		UpdateDataContext(null);
		PropagateFocusProperties();
	}

	protected internal override void OnDataContextChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnDataContextChanged(e);

		UpdateDataContext(e);
	}

	private void UpdateDataContext(DependencyPropertyChangedEventArgs e)
	{
		if (PropagatesDataContextToChild)
		{
			var popupPanelStore = ((DependencyObject)PopupPanel);
			if (popupPanelStore.DataContextPropertyInternal is { } dataContextProperty)
			{
				popupPanelStore.SetValue(dataContextProperty, DataContext, DependencyPropertyValuePrecedences.Local);
			}
		}
	}

	private void PropagateFocusProperties()
	{
		if (Child is DependencyObject provider)
		{
			provider.SetValue(AllowFocusOnInteractionProperty, Boxer.Box(AllowFocusOnInteraction), DependencyPropertyValuePrecedences.Local);
			provider.SetValue(AllowFocusWhenDisabledProperty, Boxer.Box(AllowFocusWhenDisabled), DependencyPropertyValuePrecedences.Local);
		}
	}

	/// <summary>
	/// A layouter responsible to layout the content of a popup at the right place
	/// </summary>
	internal interface IDynamicPopupLayouter
	{
		/// <summary>
		/// Measure the content of the popup
		/// </summary>
		/// <param name="available">The available size to place to render the popup. This is expected to be the screen size.</param>
		/// <param name="visibleSize">The size of the visible bounds of the window. This is expected to be AtMost the available.</param>
		/// <returns>The desired size to render the content</returns>
		Size Measure(Size available, Size visibleSize);

		/// <summary>
		/// Render the content of the popup at its final location
		/// </summary>
		/// <param name="finalSize">The final size available to render the view. This is expected to be the screen size.</param>
		/// <param name="visibleBounds">The frame of the visible bounds of the window. This is expected to be AtMost the finalSize.</param>
		/// <param name="desiredSize">The size at which the content expect to be rendered. This is the result of the last <see cref="Measure"/>.</param>
		/// <param name="upperLeftOffset">Coordinate system adjustment, applied to the resulting frame computed from the popup content</param>
		void Arrange(Size finalSize, Rect visibleBounds, Size desiredSize);
	}

	partial void OnIsLightDismissEnabledChangedPartial(bool oldIsLightDismissEnabled, bool newIsLightDismissEnabled)
	{
		BackButtonIntegration.UnregisterListener(this);

		if (!IsOpen || !DXamlCore.Current.BackButtonSupported)
		{
			return;
		}

		if (ShouldDismiss(DismissalTriggerFlags.BackPress))
		{
			BackButtonIntegration.RegisterListener(this);
		}
	}

	event EventHandler<object> IPopup.Closed
	{
		add => Closed += value;
		remove => Closed -= value;
	}

	event EventHandler<object> IPopup.Opened
	{
		add => Opened += value;
		remove => Opened -= value;
	}

	bool IPopup.IsOpen
	{
		get => IsOpen;
		set => IsOpen = value;
	}

	UIElement IPopup.Child
	{
		get => Child;
		set => Child = value;
	}
}
