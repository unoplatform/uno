// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ListBoxItem_Partial.cpp, tag winui3/release/2.7.2, commit 1b5b1a0c

#nullable enable

using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Xaml.Core;

namespace Microsoft.UI.Xaml.Controls;

partial class ListBoxItem
{
	public ListBoxItem()
	{
		DefaultStyleKey = typeof(ListBoxItem);

		Initialize();
	}

	// Prepares object's state
	private void Initialize()
	{
		m_bIsPressed = false;

		Loaded += OnLoaded;
	}

	// Loaded event handler.
	private void OnLoaded(object sender, RoutedEventArgs e) => ChangeVisualState(false);

	// Apply a template to the ListBoxItem.
	protected override void OnApplyTemplate()
	{
		base.OnApplyTemplate();

		// Sync the logical and visual states of the control
		ChangeVisualState(false);
	}

	// PointerPressed event handler.
	protected override void OnPointerPressed(PointerRoutedEventArgs pArgs)
	{
		var bIsLeftButtonPressed = false;

		base.OnPointerPressed(pArgs);

		var bHandled = pArgs.Handled;
		if (!bHandled)
		{
			var spPointerPoint = pArgs.GetCurrentPoint(this);
			var spPointerProperties = spPointerPoint.Properties;
			bIsLeftButtonPressed = spPointerProperties.IsLeftButtonPressed;

			if (bIsLeftButtonPressed)
			{
				m_bIsPressed = true;
				pArgs.Handled = true;
				ChangeVisualState(false);
			}
		}
	}

	// PointerReleased event handler.
	protected override void OnPointerReleased(PointerRoutedEventArgs pArgs)
	{
		base.OnPointerReleased(pArgs);

		var bIsEnabled = IsEnabled;
		var spParentSelector = Selector;

		// If this three conditions do not hold, in our pre-quirk behavior we do nothing. So we should
		// keep consistent with this.
		m_shouldPerformActions = m_bIsPressed && bIsEnabled && spParentSelector is not null;

		if (m_shouldPerformActions)
		{
			m_bIsPressed = false;
			ChangeVisualState(true);
			// TODO Uno: GestureFollowing is always None, so a touch hold selects on release rather than on the RightTapped: https://github.com/unoplatform/uno/issues/25673
			var gestureFollowing = pArgs.GestureFollowing;
			if (gestureFollowing == GestureModes.RightTapped)
			{
				return;
			}

			// Note that we are intentionally NOT handling the args
			// if we do not fall through here because basically we are no_opting in that case.
			pArgs.Handled = true;
#if HAS_UNO
			// TODO Uno: input injection doesn't update the key state CoreImports::Input_GetKeyboardModifiers reads, so the ListBox gets the event's modifiers.
			using var modifiersScope = (spParentSelector as ListBox)?.SetCurrentInputModifiers(pArgs.KeyModifiers);
#endif
			PerformPointerUpAction();
		}
	}

	private protected override void OnRightTappedUnhandled(RightTappedRoutedEventArgs pArgs)
	{
		base.OnRightTappedUnhandled(pArgs);
		var isHandled = pArgs.Handled;
		if (isHandled)
		{
			return;
		}
		PerformPointerUpAction();
	}

	private void PerformPointerUpAction()
	{
		try
		{
			// TODO: check whether we get PointerEntered on Disabled element.

			// We do not need or want to check if we are enabled again, because we already worked
			// that BOOLEAN into m_shouldPerformActions at PointerReleased.
			if (m_shouldPerformActions)
			{
				var spParentSelector = Selector;
				// We can not assume to have a non-null parent selector, as this method may have been
				// called after right tapped and anyhing may happen between pointer released and this call.
				if (spParentSelector is not null)
				{
					spParentSelector.OnSelectorItemClicked(this);

					ElementSoundPlayerService.RequestInteractionSoundForElementStatic(ElementSoundKind.Invoke, this);
				}
			}
		}
		finally
		{
			m_shouldPerformActions = false;
		}
	}

	// PointerEnter event handler.
	protected override void OnPointerEntered(PointerRoutedEventArgs pArgs)
	{
		base.OnPointerEntered(pArgs);

		// TODO: check whether we get PointerEntered on Disabled element.
		var bIsEnabled = IsEnabled;

		if (bIsEnabled)
		{
			IsPointerOver = true;
			ChangeVisualState(true);
		}
	}

	// PointerExited event handler.
	protected override void OnPointerExited(PointerRoutedEventArgs pArgs)
	{
		base.OnPointerExited(pArgs);
		//No PointerCapture so PointerExit, the item is no longer pressed.
		m_bIsPressed = false;

		IsPointerOver = false;
		ChangeVisualState(true);
	}

	// PointerCaptureLost event handler.
	protected override void OnPointerCaptureLost(PointerRoutedEventArgs pArgs)
	{
		base.OnPointerCaptureLost(pArgs);
		//No PointerCapture so PointerExit, the item is no longer pressed.
		m_bIsPressed = false;

		IsPointerOver = false;
		ChangeVisualState(true);
	}

	// Called when the IsEnabled property changes.
	private protected override void OnIsEnabledChanged(IsEnabledChangedEventArgs pArgs)
	{
		base.OnIsEnabledChanged(pArgs);

		var bIsEnabled = IsEnabled;
		if (!bIsEnabled)
		{
			IsPointerOver = false;
			m_bIsPressed = false;
		}
		ChangeVisualState(true);
	}

	// Called when the control got focus.
	protected override void OnGotFocus(RoutedEventArgs pArgs)
	{
		base.OnGotFocus(pArgs);

		var hasFocus = HasFocus();
		var isOriginalSource = ReferenceEquals(pArgs.OriginalSource, this);

		FocusChanged(hasFocus, isOriginalSource);
	}

	// LostFocus event handler.
	protected override void OnLostFocus(RoutedEventArgs pArgs)
	{
		base.OnLostFocus(pArgs);

		var hasFocus = HasFocus();
		var isOriginalSource = ReferenceEquals(pArgs.OriginalSource, this);

		FocusChanged(hasFocus, isOriginalSource);
	}

	// Create ListBoxItemAutomationPeer to represent the ListBoxItem.
	protected override AutomationPeer OnCreateAutomationPeer() => new ListBoxItemAutomationPeer(this);

	// Called when we got or lost focus
	private void FocusChanged(bool hasFocus, bool self)
	{
		try
		{
			// Let parent selector know that this item was selected
			var spParentSelector = Selector;

			// FocusManager gets the correct focusable item from the control(see
			// Selector::GetFirst/LastFocusableElement), so additional work to
			// set focus to the last focused item is not necessary
			if (spParentSelector is not null)
			{
				if (hasFocus)
				{
					spParentSelector.ItemFocused(this);
				}
				else
				{
					spParentSelector.ItemUnfocused(this);
				}
			}

			ChangeVisualState(true);
		}
		finally
		{
			m_expectingGotFocusEventFromParentInteraction = false;
		}
	}

	// Change to the correct visual state for the ListBoxItem.
	private protected override void ChangeVisualState(
		// true to use transitions when updating the visual state, false
		// to snap directly to the new visual state.
		bool bUseTransitions)
	{
		var spParentSelector = Selector;
		if (spParentSelector is null)
		{
			return;
		}

		var bIsEnabled = IsEnabled;
		var bIsSelected = IsSelected;
		var bIsPointerOver = IsPointerOver;
		var focusState = FocusState;

		if (!bIsEnabled)
		{
			var spContent = Content;
			// If our child is a control then we depend on it displaying a proper "disabled" state.  If it is not a control
			// (ie TextBlock, Border, etc) then we will use our visuals to show a disabled state.
			GoToState(bUseTransitions, spContent is Control ? "Normal" : "Disabled");
		}
		else if (m_bIsPressed)
		{
			GoToState(bUseTransitions, "Pressed");
		}
		else if (bIsPointerOver)
		{
			GoToState(bUseTransitions, "PointerOver");
		}
		else
		{
			GoToState(bUseTransitions, "Normal");
		}

		// Change to the correct state in the Selection group
		if (bIsSelected)
		{
			if (!bIsEnabled)
			{
				GoToState(bUseTransitions, "SelectedDisabled");
			}
			else if (m_bIsPressed)
			{
				GoToState(bUseTransitions, "SelectedPressed");
			}
			else if (bIsPointerOver)
			{
				GoToState(bUseTransitions, "SelectedPointerOver");
			}
			else
			{
				var bIsParentSelectionActive = spParentSelector.IsSelectionActive;
				if (bIsParentSelectionActive)
				{
					GoToState(bUseTransitions, "Selected");
				}
				else
				{
					GoToState(bUseTransitions, "SelectedUnfocused");
				}
			}
		}
		else
		{
			GoToState(bUseTransitions, "Unselected");
		}

		if (FocusState.Unfocused != focusState && bIsEnabled)
		{
			if (FocusState.Pointer == focusState)
			{
				GoToState(bUseTransitions, "PointerFocused");
			}
			else
			{
				GoToState(bUseTransitions, "Focused");
			}
		}
		else
		{
			GoToState(bUseTransitions, "Unfocused");
		}
	}

	internal override void OnPropertyChanged2(DependencyPropertyChangedEventArgs args)
	{
		base.OnPropertyChanged2(args);

		if (args.Property == VisibilityProperty)
		{
			// WinUI quirk: Control.OnPropertyChanged2 already called OnVisibilityChanged, so it runs twice.
			OnVisibilityChanged();
		}
	}

	// Update the visual states when the Visibility property is changed.
	private protected override void OnVisibilityChanged()
	{
		var visibility = Visibility;
		if (Visibility.Visible != visibility)
		{
			m_bIsPressed = false;
			IsPointerOver = false;
		}

		UpdateVisualState();
	}
}
