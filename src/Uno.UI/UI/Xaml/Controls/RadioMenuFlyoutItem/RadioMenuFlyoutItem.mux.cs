// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference RadioMenuFlyoutItem.cpp

using System;
using System.Collections.Generic;
using Uno.UI.Helpers.WinUI;

namespace Microsoft.UI.Xaml.Controls;

partial class RadioMenuFlyoutItem
{
	public RadioMenuFlyoutItem()
	{
		//__RP_Marker_ClassById(RuntimeProfiler.ProfId_RadioMenuFlyoutItem);

#if !HAS_UNO
		// TODO Uno: Not needed, there is no hidden ToggleMenuFlyoutItem.IsChecked to keep in sync (see RadioMenuFlyoutItem.uno.cs).
		m_InternalIsCheckedChangedRevoker = RegisterPropertyChanged(this, ToggleMenuFlyoutItem.IsCheckedProperty, OnInternalIsCheckedChanged);
#endif

		if (s_selectionMap is null)
		{
			// Ensure that this object exists
			s_selectionMap = new Dictionary<string, WeakReference<RadioMenuFlyoutItem>>();
		}

		Loaded += OnLoaded;
		Unloaded += OnUnloaded;

		this.SetDefaultStyleKey();
	}

	private void OnLoaded(object sender, RoutedEventArgs args)
	{
		UpdateCheckedItemInGroup();
	}

	private void OnUnloaded(object sender, RoutedEventArgs args)
	{
		// If this is the checked item, remove it from the lookup.
		if (m_isChecked && s_selectionMap is not null)
		{
#if HAS_UNO
			// Uno specific: Erase the key this item registered under, and only if it still owns the entry.
			// See https://github.com/microsoft/microsoft-ui-xaml/issues/11098
			RemoveOwnRegistration(m_lastRegisteredGroupName ?? m_groupName);
#else
			s_selectionMap.Remove(m_groupName);
#endif
		}
	}

	private void OnPropertyChanged(DependencyPropertyChangedEventArgs args)
	{
		DependencyProperty property = args.Property;

		if (property == IsCheckedProperty)
		{
#if HAS_UNO
			// Uno specific: Stands in for the hidden ToggleMenuFlyoutItem.IsChecked.
			OnInternalIsCheckedChanged((bool)args.OldValue, (bool)args.NewValue);
			UpdateCheckedItemInGroup();
#else
			if (InternalIsChecked() != IsChecked)
			{
				m_isSafeUncheck = true;
				InternalIsChecked(IsChecked);
				m_isSafeUncheck = false;
				UpdateCheckedItemInGroup();
			}
#endif
			m_isChecked = IsChecked;
		}
		else if (property == GroupNameProperty)
		{
			m_groupName = GroupName ?? ""; // Uno specific: hstring can't be null in C++.
		}
	}

#if !HAS_UNO
	// TODO Uno: Not needed, there is no hidden ToggleMenuFlyoutItem.IsChecked to keep in sync (see RadioMenuFlyoutItem.uno.cs).
	private void OnInternalIsCheckedChanged(DependencyObject sender, DependencyProperty args)
	{
		if (!InternalIsChecked())
		{
			if (m_isSafeUncheck)
			{
				// The uncheck is due to another radio button being checked -- that's all right.
				IsChecked = false;
			}
			else
			{
				// The uncheck is due to user interaction -- not allowed.
				InternalIsChecked(true);
			}
		}
		else if (!IsChecked)
		{
			IsChecked = true;
			UpdateCheckedItemInGroup();
		}
	}
#endif

	private void UpdateCheckedItemInGroup()
	{
		if (IsChecked)
		{
			var groupName = GroupName ?? ""; // Uno specific: hstring can't be null in C++.

			if (s_selectionMap.TryGetValue(groupName, out var previousCheckedItemWeak))
			{
				if (previousCheckedItemWeak.TryGetTarget(out var previousCheckedItem))
				{
					if (previousCheckedItem != this)
					{
						// Uncheck the previously checked item.
						previousCheckedItem.IsChecked = false;
					}
				}
			}

#if HAS_UNO
			// Uno specific: Drop the registration under a previous GroupName, so items of that group can't uncheck this one.
			// See https://github.com/microsoft/microsoft-ui-xaml/issues/11098
			if (m_lastRegisteredGroupName is not null && m_lastRegisteredGroupName != groupName)
			{
				RemoveOwnRegistration(m_lastRegisteredGroupName);
			}

			m_lastRegisteredGroupName = groupName;
#endif

			// Previously we used get_weak() here, but we found the potential to hit a
			// refcounting problem where in some scenarios the outer object gets
			// an extra Release() in this process.
			var weakThis = new WeakReference<RadioMenuFlyoutItem>(this);
			s_selectionMap[groupName] = weakThis;
		}
	}

	private static void OnAreCheckStatesEnabledPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
	{
		if ((bool)args.NewValue)
		{
			if (sender is MenuFlyoutSubItem subMenu)
			{
				// Every time the submenu is loaded, see if it contains a checked RadioMenuFlyoutItem or not.
				subMenu.Loaded += (_, _) =>
				{
					bool isAnyItemChecked = false;
					foreach (var item in subMenu.Items)
					{
						if (item is RadioMenuFlyoutItem radioItem)
						{
							isAnyItemChecked = isAnyItemChecked || radioItem.IsChecked;
						}
					}

#if HAS_UNO
					// TODO Uno specific: Loaded can be raised before the template is applied, and GoToState would then do nothing.
					// See https://github.com/unoplatform/uno/issues/27165
					subMenu.ApplyTemplate();
#endif

					VisualStateManager.GoToState(subMenu, isAnyItemChecked ? "Checked" : "Unchecked", false);
				};
			}
		}
	}
}
