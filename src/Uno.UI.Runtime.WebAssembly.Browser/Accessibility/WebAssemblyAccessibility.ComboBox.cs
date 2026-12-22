#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Uno.Foundation.Logging;

namespace Uno.UI.Runtime;

internal partial class WebAssemblyAccessibility
{
	// An open ComboBox dropdown hosts its options under a Popup whose only semantic
	// ancestor is a role="dialog" node. Per WAI-ARIA, role="option" is only valid inside
	// a role="listbox", so without a listbox the browser invalidates the orphaned options
	// (they resolve to "paragraph") and screen readers cannot navigate them.
	//
	// ComboBox is a Selector (not an ItemsRepeater/ListViewBase), so it never goes through
	// TryRegisterVirtualizedContainer. We give each open dropdown its own role="listbox"
	// region (reusing the virtualized-container DOM plumbing), parent the options under it,
	// and link the combobox "head" to the listbox via aria-controls/aria-activedescendant.
	private readonly Dictionary<ComboBox, VirtualizedSemanticRegion> _comboBoxListBoxes = new();
	private readonly HashSet<ComboBox> _trackedComboBoxes = new();
	// Reverse Popup -> ComboBox lookup so IsComboBoxDropdownPopup is O(1) on a hot path
	// (semantic tree walk consults it for every Popup it encounters). Populated lazily on
	// DropDownOpened (the Popup may not exist at registration time) and cleared on close.
	private readonly Dictionary<Popup, ComboBox> _comboBoxByPopup = new();
	// aria-controls IDREF of an open dropdown's listbox, keyed by the combobox head handle. Merged into
	// the authored ControlledPeers by UpdateRelationships, the single writer of aria-controls.
	private readonly Dictionary<IntPtr, string> _implicitAriaControls = new();

	/// <summary>
	/// Subscribes to a ComboBox's dropdown lifecycle so its listbox region can be torn down
	/// when the dropdown closes. Safe to call repeatedly for the same ComboBox.
	/// </summary>
	private void TryRegisterComboBox(UIElement element)
	{
		if (element is ComboBox comboBox && _trackedComboBoxes.Add(comboBox))
		{
			comboBox.DropDownOpened += OnComboBoxDropDownOpened;
			comboBox.DropDownClosed += OnComboBoxDropDownClosed;
		}
	}

	/// <summary>
	/// Unsubscribes from a ComboBox and disposes any open listbox region. Called when the
	/// ComboBox itself leaves the visual tree.
	/// </summary>
	private void TryUnregisterComboBox(UIElement element)
	{
		if (element is ComboBox comboBox && _trackedComboBoxes.Remove(comboBox))
		{
			comboBox.DropDownOpened -= OnComboBoxDropDownOpened;
			comboBox.DropDownClosed -= OnComboBoxDropDownClosed;
			if (comboBox.GetPopup() is { } popup)
			{
				_comboBoxByPopup.Remove(popup);
			}
			DisposeComboBoxListBox(comboBox);
		}
	}

	/// <summary>
	/// True when <paramref name="popup"/> is the dropdown Popup of a tracked ComboBox. Resolved
	/// via the reverse <see cref="_comboBoxByPopup"/> lookup so this stays O(1) on the semantic
	/// tree walk; falls back to a linear scan only if the dropdown hasn't opened yet (in which
	/// case there is at most a small number of tracked ComboBoxes to check).
	/// </summary>
	private bool IsComboBoxDropdownPopup(Popup popup)
	{
		if (_comboBoxByPopup.ContainsKey(popup))
		{
			return true;
		}

		// Fallback: a Popup that exists before DropDownOpened has fired (or before this
		// instance ever opened) won't be in the reverse map yet. Keep the linear scan so
		// suppression still works at first paint; subsequent calls hit the O(1) path.
		foreach (var comboBox in _trackedComboBoxes)
		{
			if (comboBox.GetPopup() == popup)
			{
				_comboBoxByPopup[popup] = comboBox;
				return true;
			}
		}

		return false;
	}

	private void OnComboBoxDropDownOpened(object? sender, object e)
	{
		if (sender is ComboBox comboBox && comboBox.GetPopup() is { } popup)
		{
			_comboBoxByPopup[popup] = comboBox;
		}
	}

	private void OnComboBoxDropDownClosed(object? sender, object e)
	{
		if (sender is ComboBox comboBox)
		{
			if (comboBox.GetPopup() is { } popup)
			{
				_comboBoxByPopup.Remove(popup);
			}
			DisposeComboBoxListBox(comboBox);
		}
	}

	/// <summary>
	/// WinUI moves keyboard focus onto the items of an open dropdown. The WAI-ARIA combobox pattern
	/// keeps DOM focus on the head instead, which points at the focused option through
	/// aria-activedescendant. Returns the head to keep focused when <paramref name="element"/> is such an item.
	/// </summary>
	internal bool TryActivateDropDownItem(UIElement element, out IntPtr comboBoxHandle)
	{
		comboBoxHandle = IntPtr.Zero;

		if (element is not ComboBoxItem item ||
			ItemsControl.ItemsControlFromItemContainer(item) is not ComboBox { IsDropDownOpen: true } comboBox ||
			!HasSemanticElement(comboBox.Visual.Handle))
		{
			return false;
		}

		// Focus can reach the item before the tree walk has emitted its option.
		if (!_comboBoxListBoxes.TryGetValue(comboBox, out var region) ||
			!region.ContainsRealizedHandle(item.Visual.Handle))
		{
			TryRealizeComboBoxItem(item);
		}

		comboBoxHandle = comboBox.Visual.Handle;
		NativeMethods.UpdateActiveDescendant(comboBoxHandle, item.Visual.Handle);
		return true;
	}

	private static bool IsDropDownOption(UIElement element)
		=> element is ComboBoxItem item &&
			ItemsControl.ItemsControlFromItemContainer(item) is ComboBox { IsDropDownOpen: true };

	/// <summary>
	/// True when <paramref name="element"/> is a ComboBox whose open dropdown holds the XAML focus.
	/// </summary>
	internal static bool IsDropDownItemFocused(UIElement element)
		=> element is ComboBox { IsDropDownOpen: true, XamlRoot: { } xamlRoot } comboBox &&
			FocusManager.GetFocusedElement(xamlRoot) is ComboBoxItem focusedItem &&
			ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(focusedItem), comboBox);

	/// <summary>
	/// WinUI exposes the selection pattern of a dropdown item on its item peer, whose Select also
	/// collapses the ComboBox. The container peer cannot lead to it: the item lives in the popup,
	/// outside of the ComboBox subtree.
	/// </summary>
	private static AutomationPeer? GetDropDownItemPeer(UIElement element)
		=> element is ComboBoxItem container &&
			ItemsControl.ItemsControlFromItemContainer(container) is ComboBox comboBox &&
			comboBox.GetOrCreateAutomationPeer() is ComboBoxAutomationPeer comboBoxPeer &&
			comboBox.ItemFromContainer(container) is { } item
				? comboBoxPeer.CreateItemAutomationPeer(item)
				: null;

	/// <summary>
	/// The text of the selected item, which a non-editable combobox exposes as its value.
	/// </summary>
	internal static string? GetComboBoxValue(ComboBox comboBox)
	{
		// The text box of an editable ComboBox carries the value.
		if (comboBox.IsEditable || comboBox.SelectedItem is not { } selectedItem)
		{
			return null;
		}

		// Same text as the option, when its container exists.
		var container = selectedItem as ComboBoxItem ?? comboBox.ContainerFromItem(selectedItem) as ComboBoxItem;
		if (container?.GetOrCreateAutomationPeer()?.GetName() is { Length: > 0 } name)
		{
			return name;
		}

		// The containers are only created once the dropdown opens. Until then, name the item
		// the way WinUI names an item peer without a container.
		var text = FrameworkElement.GetStringFromObject(selectedItem);
		return string.IsNullOrEmpty(text) ? null : text;
	}

	private void UpdateComboBoxValue(ComboBox comboBox)
	{
		if (HasSemanticElement(comboBox.Visual.Handle))
		{
			NativeMethods.UpdateComboBoxValue(comboBox.Visual.Handle, GetComboBoxValue(comboBox));
		}
	}

	private void DisposeComboBoxListBox(ComboBox comboBox)
	{
		if (_comboBoxListBoxes.TryGetValue(comboBox, out var region))
		{
			_comboBoxListBoxes.Remove(comboBox);
			_virtualizedRegions.Remove(region);
			_semanticParentMap.Remove(region.ContainerHandle);
			region.Dispose();

			// Drop the head's relationships to the now-removed listbox, keeping any authored ControlledPeers.
			SetImplicitAriaControls(comboBox.Visual.Handle, null);
			NativeMethods.UpdateActiveDescendant(comboBox.Visual.Handle, IntPtr.Zero);
		}
	}

	/// <summary>
	/// Emits a realized dropdown item as a role="option" under the ComboBox's listbox region.
	/// No-op for anything that isn't a ComboBoxItem of an open dropdown.
	/// </summary>
	private void TryRealizeComboBoxItem(UIElement element)
	{
		if (element is not ComboBoxItem item)
		{
			return;
		}

		if (ItemsControl.ItemsControlFromItemContainer(item) is not ComboBox comboBox)
		{
			return;
		}

		// While the dropdown is closed the selected container is hosted in the faceplate
		// ContentPresenter; the head already announces the value, so don't build a listbox.
		if (!comboBox.IsDropDownOpen)
		{
			return;
		}

		var index = comboBox.IndexFromContainer(item);
		if (index < 0)
		{
			// The items panel attaches some containers before it maps them to their item, e.g. the first item's,
			// which it measures ahead of the others. Emit those once the layout pass is over.
			QueueComboBoxItemSync(comboBox);
			return;
		}

		var region = GetOrCreateComboBoxListBox(comboBox, item);
		if (region is null)
		{
			return;
		}

		var totalCount = comboBox.Items.Count;
		var bounds = GetSemanticElementBounds(item, region.ContainerHandle);
		var label = item.GetOrCreateAutomationPeer()?.GetName() ?? string.Empty;
		var selected = comboBox.AutomationPeerIsSelected(index, comboBox.ItemFromIndex(index));

		// The head, not the listbox, carries this combobox's aria-activedescendant: it follows the
		// focused option (TryActivateDropDownItem), not the selected one.
		region.OnItemRealized(
			item.Visual.Handle,
			index,
			totalCount,
			(float)bounds.X, (float)bounds.Y,
			(float)bounds.Width, (float)bounds.Height,
			"option",
			label,
			ownsSelection: true,
			selectable: true,
			selected,
			active: false);
	}

	private HashSet<ComboBox>? _pendingComboBoxItemSyncs;
	private bool _isComboBoxItemSyncScheduled;

	private void QueueComboBoxItemSync(ComboBox comboBox)
	{
		(_pendingComboBoxItemSyncs ??= new()).Add(comboBox);
		if (!_isComboBoxItemSyncScheduled)
		{
			_isComboBoxItemSyncScheduled = comboBox.DispatcherQueue.TryEnqueue(FlushComboBoxItemSyncs);
			if (!_isComboBoxItemSyncScheduled)
			{
				_pendingComboBoxItemSyncs.Clear();
			}
		}
	}

	private void FlushComboBoxItemSyncs()
	{
		_isComboBoxItemSyncScheduled = false;
		if (_pendingComboBoxItemSyncs is not { Count: > 0 } pending)
		{
			return;
		}

		_pendingComboBoxItemSyncs = null;
		if (!IsAccessibilityEnabled)
		{
			return;
		}

		foreach (var comboBox in pending)
		{
			if (comboBox.IsDropDownOpen && comboBox.ItemsPanelRoot is not null)
			{
				SyncComboBoxItems(comboBox);
			}
		}
	}

	/// <summary>
	/// Brings the options of an open dropdown in line with its realized containers: a container that kept its
	/// place in the panel through a collection change gets its new index, and one without an option gets it.
	/// </summary>
	private void SyncComboBoxItems(ComboBox comboBox)
	{
		var totalCount = comboBox.Items.Count;
		List<ComboBoxItem>? unrealized = null;

		// Not the panel's children: a grouped ComboBox may hold GroupItems there.
		foreach (var child in comboBox.MaterializedContainers)
		{
			// A recycled container has no index.
			if (child is not ComboBoxItem item || comboBox.IndexFromContainer(item) is not (>= 0 and var index))
			{
				continue;
			}

			if (_comboBoxListBoxes.TryGetValue(comboBox, out var region) &&
				region.TryGetRealizedIndex(item.Visual.Handle, out var realizedIndex))
			{
				if (realizedIndex != index)
				{
					region.OnItemIndexChanged(item.Visual.Handle, index, totalCount);
				}
			}
			else
			{
				(unrealized ??= new()).Add(item);
			}
		}

		// After the index updates, so that a new option doesn't evict the one that held its index.
		if (unrealized is not null)
		{
			foreach (var item in unrealized)
			{
				TryRealizeComboBoxItem(item);
			}
		}
	}

	/// <summary>
	/// Removes a dropdown item's option from its ComboBox listbox region (e.g. on recycle or
	/// when the dropdown closes). No-op for anything that isn't a tracked ComboBoxItem.
	/// </summary>
	private void TryUnrealizeComboBoxItem(UIElement element)
	{
		if (element is ComboBoxItem item &&
			ItemsControl.ItemsControlFromItemContainer(item) is ComboBox comboBox &&
			_comboBoxListBoxes.TryGetValue(comboBox, out var region))
		{
			region.OnItemUnrealized(item.Visual.Handle, comboBox.IndexFromContainer(item));
		}
	}

	private VirtualizedSemanticRegion? GetOrCreateComboBoxListBox(ComboBox comboBox, ComboBoxItem item)
	{
		if (_comboBoxListBoxes.TryGetValue(comboBox, out var existing))
		{
			return existing;
		}

		// Key the listbox node by the items host (CarouselPanel) handle so it is distinct
		// from the combobox "head" element, which carries role="combobox" under the same
		// uno-semantics-{handle} id scheme.
		var itemsHost = comboBox.ItemsPanelRoot ?? item.GetParent() as Panel;
		if (itemsHost is null)
		{
			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"[A11y] ComboBox dropdown has no items host; cannot create listbox region for handle={comboBox.Visual.Handle}");
			}
			return null;
		}

		var label = comboBox.GetOrCreateAutomationPeer()?.GetName();
		var region = new VirtualizedSemanticRegion(
			itemsHost.Visual.Handle,
			"listbox",
			label,
			multiselectable: false);
		_comboBoxListBoxes[comboBox] = region;
		_virtualizedRegions.Add(region);

		// The fallback listbox is attached directly to the DOM semantics root. Preserve an
		// existing node's registered parent, otherwise position this host in root coordinates.
		_semanticParentMap.TryAdd(itemsHost.Visual.Handle, IntPtr.Zero);
		UpdateSemanticElementPositioning(itemsHost, _semanticParentMap[itemsHost.Visual.Handle]);

		// WAI-ARIA combobox pattern: the head owns the popup listbox via aria-controls so
		// screen readers associate the two separate DOM subtrees and aria-activedescendant
		// can reference options that live outside the head's own subtree.
		SetImplicitAriaControls(comboBox.Visual.Handle, $"uno-semantics-{region.ContainerHandle}");

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"[A11y] Created ComboBox listbox region: head={comboBox.Visual.Handle} listbox={region.ContainerHandle} label='{label}'");
		}

		return region;
	}

	private void SetImplicitAriaControls(IntPtr headHandle, string? listBoxId)
	{
		if (listBoxId is null)
		{
			if (!_implicitAriaControls.Remove(headHandle))
			{
				return;
			}
		}
		else
		{
			_implicitAriaControls[headHandle] = listBoxId;
		}

		if (_relationshipPeers.TryGetValue(headHandle, out var state) && state.Peer.TryGetTarget(out var peer))
		{
			// Re-resolve the authored relations so the written IDREFs and their cache stay in sync.
			UpdateRelationships(peer, headHandle);
		}
		else
		{
			NativeMethods.UpdateAriaControls(headHandle, listBoxId ?? string.Empty);
		}
	}

	private SemanticElementFactory.RelationshipIds WithImplicitAriaControls(IntPtr handle, SemanticElementFactory.RelationshipIds ids)
	{
		if (!_implicitAriaControls.TryGetValue(handle, out var implicitId)
			|| ids.Controls.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(implicitId))
		{
			return ids;
		}

		return ids with { Controls = ids.Controls.Length == 0 ? implicitId : $"{ids.Controls} {implicitId}" };
	}
}
