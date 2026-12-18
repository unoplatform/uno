// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference RadioMenuFlyoutItem.h

using System;
using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Controls;

partial class RadioMenuFlyoutItem
{
	// Copies of IsChecked & GroupName to avoid using those dependency properties in the ~RadioMenuFlyoutItem() destructor which would lead to crashes.
	private bool m_isChecked;
	private string m_groupName = "";

#if !HAS_UNO
	// TODO Uno: Not needed, there is no hidden ToggleMenuFlyoutItem.IsChecked to keep in sync (see RadioMenuFlyoutItem.uno.cs).
	private bool m_isSafeUncheck;

	private PropertyChanged_revoker m_InternalIsCheckedChangedRevoker;
#endif

	[ThreadStatic]
	private static Dictionary<string, WeakReference<RadioMenuFlyoutItem>> s_selectionMap;
}
