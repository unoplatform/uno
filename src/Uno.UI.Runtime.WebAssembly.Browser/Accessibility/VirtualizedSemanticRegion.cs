#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Uno.Foundation.Logging;

namespace Uno.UI.Runtime;

/// <summary>
/// Tracks the accessibility state of a virtualized container
/// (ItemsRepeater, ListView, GridView). Creates/removes semantic DOM elements
/// as items are realized/unrealized, maintaining correct aria-posinset/aria-setsize.
/// </summary>
internal sealed partial class VirtualizedSemanticRegion : IDisposable
{
	private readonly IntPtr _containerHandle;
	private readonly Dictionary<int, IntPtr> _realizedHandles = new();
	// Parallel set kept in sync with _realizedHandles.Values so ContainsRealizedHandle
	// is O(1) on the focus/lookup hot path instead of O(n) Dictionary.ContainsValue.
	private readonly HashSet<IntPtr> _realizedHandleSet = new();
	private int _totalItemCount;
	private bool _isFocusPinned;
	private int? _pinnedIndex;
	private bool _disposed;

	/// <summary>
	/// Initializes a new virtualized semantic region and registers it in the DOM.
	/// </summary>
	/// <param name="containerHandle">Handle of the container visual.</param>
	/// <param name="role">ARIA role ("listbox" or "grid").</param>
	/// <param name="label">Accessible name for the container.</param>
	/// <param name="multiselectable">Whether multiple items can be selected.</param>
	internal VirtualizedSemanticRegion(IntPtr containerHandle, string role, string? label, bool multiselectable)
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"Register container={containerHandle} role='{role}' label='{label}' multiselectable={multiselectable}");
		}
		_containerHandle = containerHandle;
		NativeMethods.RegisterVirtualizedContainer(containerHandle, role, label ?? string.Empty, multiselectable);
	}

	/// <summary>Gets the handle of the virtualized container visual.</summary>
	internal IntPtr ContainerHandle => _containerHandle;

	/// <summary>Unsubscribes the container events that feed this region; run on dispose.</summary>
	internal Action? Detach { get; set; }

	/// <summary>Gets the total number of items in the data source.</summary>
	internal int TotalItemCount => _totalItemCount;
	/// <summary>Gets whether a focused item is pinned to prevent recycling.</summary>
	internal bool IsFocusPinned => _isFocusPinned;
	/// <summary>Gets the data index of the pinned (focused) item, if any.</summary>
	internal int? PinnedIndex => _pinnedIndex;
	/// <summary>True if the given item handle currently has a realized DOM node in this region.</summary>
	internal bool ContainsRealizedHandle(IntPtr handle) => _realizedHandleSet.Contains(handle);

	/// <summary>Gets the data index of a realized item handle.</summary>
	internal bool TryGetRealizedIndex(IntPtr handle, out int index)
	{
		if (_realizedHandleSet.Contains(handle))
		{
			foreach (var (realizedIndex, realizedHandle) in _realizedHandles)
			{
				if (realizedHandle == handle)
				{
					index = realizedIndex;
					return true;
				}
			}
		}

		index = -1;
		return false;
	}

	/// <summary>
	/// Called when an item is realized (ElementPrepared).
	/// </summary>
	/// <param name="ownsSelection">
	/// Whether the container has a selection model that owns the items' aria-selected and its own
	/// aria-activedescendant. Without one (an ItemsRepeater), an existing item node keeps its state.
	/// </param>
	/// <param name="selectable">Whether the item can be selected (emits aria-selected).</param>
	/// <param name="selected">Whether the item is selected.</param>
	/// <param name="active">Whether the item is the container's aria-activedescendant.</param>
	internal void OnItemRealized(IntPtr itemHandle, int index, int totalCount, float x, float y, float width, float height, string role, string label, bool ownsSelection, bool selectable, bool selected, bool active)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"ItemRealized container={_containerHandle} item={itemHandle} index={index} total={totalCount} role='{role}' label='{label}' pos=({x},{y}) size={width}x{height}");
		}
		_totalItemCount = totalCount;
		if (_realizedHandles.TryGetValue(index, out var existing) && existing != itemHandle)
		{
			_realizedHandleSet.Remove(existing);
		}
		_realizedHandles[index] = itemHandle;
		_realizedHandleSet.Add(itemHandle);
		NativeMethods.AddVirtualizedItem(_containerHandle, itemHandle, index, totalCount, x, y, width, height, role, label, ownsSelection, selectable, selected, active);
		WebAssemblyAccessibility.Instance.QueueRelationshipRefresh();
	}

	/// <summary>
	/// Places a realized item's node at <paramref name="bounds"/>, relative to the container node, and shows it.
	/// Applied after any queued mutation that creates the node, so an update made right after the realization
	/// is not lost or overwritten by the realization snapshot.
	/// </summary>
	/// <param name="itemHandle">Handle of the realized item's visual.</param>
	/// <param name="bounds">The item's bounds relative to the container.</param>
	internal void UpdateItemPositioning(IntPtr itemHandle, Windows.Foundation.Rect bounds)
		=> NativeMethods.UpdateVirtualizedItemPositioning(itemHandle, (float)bounds.Width, (float)bounds.Height, (float)bounds.X, (float)bounds.Y);

	/// <summary>
	/// Hides a realized item's node, ordered with <see cref="UpdateItemPositioning"/>: the latest of the two wins.
	/// </summary>
	/// <param name="itemHandle">Handle of the realized item's visual.</param>
	internal void HideItem(IntPtr itemHandle)
		=> NativeMethods.HideVirtualizedItem(itemHandle);

	/// <summary>
	/// Called when an item is unrealized (ElementClearing).
	/// </summary>
	internal void OnItemUnrealized(IntPtr itemHandle, int index)
	{
		// Don't remove if focus-pinned
		if (_isFocusPinned && _pinnedIndex == index)
		{
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"ItemUnrealized skipped (focus-pinned) container={_containerHandle} item={itemHandle} index={index}");
			}
			return;
		}

		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"ItemUnrealized container={_containerHandle} item={itemHandle} index={index}");
		}

		// Only clear the index mapping when it still points at the same handle. If a new item was
		// realized into this index before the unrealize callback arrived (race that OnItemRealized
		// already partially handles), the index now belongs to a different live handle and must
		// not be evicted. The handle being unrealized is always purged from _realizedHandleSet
		// independently so DOM/state stay in sync.
		if (_realizedHandles.TryGetValue(index, out var current) && current == itemHandle)
		{
			_realizedHandles.Remove(index);
		}
		_realizedHandleSet.Remove(itemHandle);
		NativeMethods.RemoveVirtualizedItem(itemHandle);
		WebAssemblyAccessibility.Instance.QueueRelationshipRefresh();
	}

	/// <summary>
	/// Removes an item that left the semantic tree (e.g. AccessibilityView became Raw), even when focus-pinned.
	/// </summary>
	internal void RemoveRealizedItem(IntPtr itemHandle, int index)
	{
		if (_isFocusPinned && _pinnedIndex == index)
		{
			UnpinFocusedItem();
		}

		OnItemUnrealized(itemHandle, index);
	}

	/// <summary>
	/// Updates the total item count (e.g., when data source changes).
	/// </summary>
	internal void UpdateItemCount(int totalCount)
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"UpdateItemCount container={_containerHandle} oldCount={_totalItemCount} newCount={totalCount}");
		}
		_totalItemCount = totalCount;
		NativeMethods.UpdateVirtualizedItemCount(_containerHandle, totalCount);
	}

	/// <summary>
	/// Pins a focused item to prevent it from being recycled.
	/// </summary>
	internal void PinFocusedItem(int index)
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"PinFocusedItem container={_containerHandle} index={index}");
		}
		_isFocusPinned = true;
		_pinnedIndex = index;
	}

	/// <summary>
	/// Unpins the focused item.
	/// </summary>
	internal void UnpinFocusedItem()
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"UnpinFocusedItem container={_containerHandle} wasIndex={_pinnedIndex}");
		}
		_isFocusPinned = false;
		_pinnedIndex = null;
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Dispose container={_containerHandle} realizedCount={_realizedHandles.Count}");
			}
			_disposed = true;
			Detach?.Invoke();
			Detach = null;
			_realizedHandles.Clear();
			_realizedHandleSet.Clear();
			NativeMethods.UnregisterVirtualizedContainer(_containerHandle);
			WebAssemblyAccessibility.Instance.QueueRelationshipRefresh();
		}
	}

	private static partial class NativeMethods
	{
		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.registerVirtualizedContainer")]
		internal static partial void RegisterVirtualizedContainer(IntPtr containerHandle, string role, string label, bool multiselectable);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.addVirtualizedItem")]
		internal static partial void AddVirtualizedItem(IntPtr containerHandle, IntPtr itemHandle, int index, int totalCount, float x, float y, float width, float height, string role, string label, bool ownsSelection, bool selectable, bool selected, bool active);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.removeVirtualizedItem")]
		internal static partial void RemoveVirtualizedItem(IntPtr itemHandle);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateVirtualizedItemCount")]
		internal static partial void UpdateVirtualizedItemCount(IntPtr containerHandle, int totalCount);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.unregisterVirtualizedContainer")]
		internal static partial void UnregisterVirtualizedContainer(IntPtr containerHandle);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateVirtualizedItemPositioning")]
		internal static partial void UpdateVirtualizedItemPositioning(IntPtr itemHandle, float width, float height, float x, float y);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.hideVirtualizedItem")]
		internal static partial void HideVirtualizedItem(IntPtr itemHandle);
	}
}
