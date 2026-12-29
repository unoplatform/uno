using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Extensions;
using Windows.System;

namespace Microsoft.UI.Xaml.Controls
{
	public partial class ListViewBaseHeaderItem : ContentControl
	{
		public ListViewBaseHeaderItem()
		{
			DefaultStyleKey = typeof(ListViewBaseHeaderItem);
		}

		protected override bool CanCreateTemplateWithoutParent { get; } = true;

#nullable enable
		// MUX Reference ListViewBaseHeaderItem_Partial.cpp, ListViewBaseHeaderItem_Partial.h, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// SetParent/GetParent are named SetParentListViewBase/GetParentListViewBase so they do not shadow Uno's
		// DependencyObject SetParent/GetParent extensions.
		// (m_wrParentListViewBase, SetParent, GetParent, OnKeyDown, OnKeyUp and OnTapped; the rest of the header item is not ported).

		private WeakReference<ListViewBase>? m_wrParentListViewBase;

		internal void SetParentListViewBase(
			ListViewBase? pParent) =>
			m_wrParentListViewBase = pParent is not null ? new WeakReference<ListViewBase>(pParent) : null;

		internal ListViewBase? GetParentListViewBase()
		{
			ListViewBase? ppParent = null;

			m_wrParentListViewBase?.TryGetTarget(out ppParent);

#if HAS_UNO
			// TODO Uno specific: Uno's ListViewBase never prepares group header containers (ListViewBase_Partial.cpp's header
			// preparation is not ported), so SetParentListViewBase is never called; fall back to the ListViewBase hosting this header.
			ppParent ??= this.FindFirstParent<ListViewBase>(includeCurrent: false);
#endif

			return ppParent;
		}

		protected override void OnKeyDown(KeyRoutedEventArgs pArgs)
		{
			ListViewBase? spParent;

			base.OnKeyDown(pArgs);

			spParent = GetParentListViewBase();

			if (spParent is not null)
			{
				VirtualKey originalKey = VirtualKey.None;
				VirtualKey key = VirtualKey.None;
				bool isHandled = false;

				originalKey = pArgs.OriginalKey;
				key = pArgs.Key;

				// for gamepad, this action happens on key up. Toggling sezo on KeyDown will cause a key up
				// in the other view and toggle it back.
				if (originalKey != VirtualKey.GamepadA)
				{
					spParent.OnGroupHeaderKeyDown(this, originalKey, key, out isHandled);
				}

				// Inform ListView that the keydown came from an Item. If it came from a header, or blank area
				// instead of an item ListView will just forward the event back to the ScrollView.
				if (!isHandled)
				{
#if !HAS_UNO
					// TODO Uno: ListViewBase.SetHandleKeyDownArgsFromItem not ported.
					spParent.SetHandleKeyDownArgsFromItem(true /* fFromItem */);
#endif
				}

				if (isHandled)
				{
					pArgs.Handled = true;
				}
			}
		}

		// Handle Key Up for gamepad and toggle
		protected override void OnKeyUp(KeyRoutedEventArgs pArgs)
		{
			ListViewBase? spParent;

			base.OnKeyUp(pArgs);

			spParent = GetParentListViewBase();

			if (spParent is not null)
			{
				VirtualKey originalKey = VirtualKey.None;
				VirtualKey key = VirtualKey.None;
				bool isHandled = false;

				originalKey = pArgs.OriginalKey;
				key = pArgs.Key;

				if (originalKey == VirtualKey.GamepadA)
				{
					spParent.OnGroupHeaderKeyUp(this, originalKey, key, out isHandled);
				}

				if (isHandled)
				{
					pArgs.Handled = true;
				}
			}
		}

		protected override void OnTapped(TappedRoutedEventArgs pArgs)
		{
			bool isHandled = false;
			ListViewBase? spParent;

			base.OnTapped(pArgs);

			isHandled = pArgs.Handled;
			if (!isHandled)
			{
				spParent = GetParentListViewBase();
				if (spParent is not null)
				{
					spParent.OnHeaderItemTap(this, out isHandled);
					pArgs.Handled = isHandled;
				}
			}
		}
#nullable restore
	}
}
