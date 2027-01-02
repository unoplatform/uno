#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.Helpers;
using Uno.UI.Dispatching;
using Uno.UI.Extensions;

namespace Uno.UI.Runtime;

internal partial class WebAssemblyAccessibility : SkiaAccessibilityBase
{
	private static readonly Lazy<WebAssemblyAccessibility> _instance = new Lazy<WebAssemblyAccessibility>(() => new());

	internal static WebAssemblyAccessibility Instance => _instance.Value;

	public WebAssemblyAccessibility()
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"Initializing {nameof(WebAssemblyAccessibility)}");
		}

		// WebAssembly is a single-window runtime (one browser tab); the Skia-Desktop
		// AccessibilityRouter is not used here. Wire the framework's single-slot
		// accessibility registrations directly to this singleton.
		AccessibilityAnnouncer.AccessibilityImpl = this;
		UIElementAccessibilityHelper.ExternalOnChildAdded = (parent, child, index) => RouteChildAdded(parent, child, index);
		UIElementAccessibilityHelper.ExternalOnChildRemoved = (parent, child) => RouteChildRemoved(parent, child);
		UIElementAccessibilityHelper.ExternalOnTextControlStateChanged = element => RouteTextControlStateChanged(element);
		VisualAccessibilityHelper.ExternalOnVisualOffsetOrSizeChanged = visual => RouteVisualOffsetOrSizeChanged(visual);
		VisualAccessibilityHelper.ExternalOnVisualTransformChanged = visual => RouteVisualTransformChanged(visual);
		AutomationPeer.AutomationPeerListener = this;
	}

	protected override void DisposeCore()
	{
		// WebAssembly runs in a single browser tab; disposal is not part of the
		// per-window lifecycle exercised by the Skia-Desktop router.
		_relationshipPeers.Clear();
		_reAddsAfterComposition.Clear();
		_implicitAriaControls.Clear();
	}

	private bool _isAccessibilityEnabled;
	private bool _isCreatingAOM;
	private IntPtr _rootElementHandle;
	private Dictionary<UIElement, bool>? _pendingSemanticPositioning;
	private bool _isSemanticPositioningScheduled;
	public override bool IsAccessibilityEnabled => _isAccessibilityEnabled;

	// Subsystem managers (initialized during accessibility activation)
	private LiveRegionManager? _liveRegionManager;
	private FocusSynchronizer? _focusSynchronizer;
	private UIElement? _focusSearchRoot;
	private DirectUI.FocusController? _focusController;
	private bool _suppressDeparture;
	// Set by MirrorFocusToBrowser. It only suppresses focus echoes the browser raises synchronously inside
	// FocusSemanticElement; a deferred focus event (e.g. while the document is inactive) still reaches OnFocus.
	private bool _mirroringFocusToBrowser;
	internal ModalFocusScope? ActiveModalScope { get; set; }
	private readonly List<VirtualizedSemanticRegion> _virtualizedRegions = new();
	private readonly List<WeakReference<UIElement>> _reAddsAfterComposition = new();
	// Unsubscribe actions for the ContentDialogs whose Opened/Closed events drive modal focus scopes.
	// Weak so a dialog that left the tree is not kept alive; it stays subscribed so Closed still runs.
	private readonly ConditionalWeakTable<ContentDialog, Action> _trackedDialogs = new();
	private const int PreserveTextSelectionSentinel = -1;

	/// <summary>
	/// True if the handle is a currently-realized item inside a virtualized container — it has a
	/// uno-semantics-{handle} DOM node created via VirtualizedSemanticRegion (not via the normal
	/// _semanticParentMap path), so focus/membership resolution must recognize it.
	/// </summary>
	private bool IsRealizedVirtualizedItem(IntPtr handle)
		=> FindRegionOfRealizedItem(handle) is not null;

	/// <summary>
	/// Resolves a UIElement to the nearest handle that exists in the semantic DOM tree.
	/// If the element itself is in the semantic tree, returns its handle.
	/// Otherwise, walks up the visual tree to find the nearest semantic ancestor.
	/// Returns IntPtr.Zero if no semantic element can be found.
	/// </summary>
	internal IntPtr ResolveToSemanticHandle(UIElement element)
	{
		var handle = element.Visual.Handle;

		// Check if this element is directly in the semantic tree
		if (_semanticParentMap.ContainsKey(handle))
		{
			return handle;
		}

		// A realized virtualized item (NavigationViewItem / ListViewItem) has its own
		// uno-semantics-{handle} DOM node created via VirtualizedSemanticRegion, tracked there rather
		// than in _semanticParentMap. Resolve focus to the item itself so XAML focus moves DOM focus
		// onto it instead of walking up to the container ancestor.
		if (IsRealizedVirtualizedItem(handle))
		{
			return handle;
		}

		// Check if this is the root element (it won't be in _semanticParentMap
		// because it's added via AddRootElementToSemanticsRoot, not AddSemanticElement)
		var rootElement = WebAssemblyWindowWrapper.Instance?.Window?.RootElement;
		if (rootElement is not null && rootElement.Visual.Handle == handle)
		{
			return handle;
		}

		// Walk up the visual tree to find the nearest semantic ancestor
		var parent = element.GetParent() as UIElement;
		while (parent is not null)
		{
			var parentHandle = parent.Visual.Handle;
			if (HasSemanticElement(parentHandle))
			{
				return parentHandle;
			}

			if (rootElement is not null && parentHandle == rootElement.Visual.Handle)
			{
				return parentHandle;
			}

			parent = parent.GetParent() as UIElement;
		}

		return IntPtr.Zero;
	}

	/// <summary>
	/// Checks whether a given handle is present in the semantic DOM tree.
	/// </summary>
	internal bool HasSemanticElement(IntPtr handle)
	{
		if (_semanticParentMap.ContainsKey(handle))
		{
			return true;
		}

		if (IsRealizedVirtualizedItem(handle))
		{
			return true;
		}

		var rootElement = WebAssemblyWindowWrapper.Instance?.Window?.RootElement;
		return rootElement is not null && rootElement.Visual.Handle == handle;
	}

	/// <summary>
	/// Maps each child handle to its semantic parent handle.
	/// This is needed because non-semantic elements (Grid, Border, ContentPresenter, etc.)
	/// are pruned from the accessibility tree, so the visual parent is not always
	/// the semantic parent. Without this, RemoveSemanticElement fails with
	/// "parent handle not found in DOM" errors.
	/// </summary>
	private readonly Dictionary<IntPtr, IntPtr> _semanticParentMap = new();

	// Zoom factor each semantic scroll port's descendants were last positioned at (see OnScrollSourceViewChanged).
	private readonly ConditionalWeakTable<UIElement, StrongBox<float>> _scrollPortZoomFactors = new();

	/// <summary>
	/// Handles of elements pruned from the AOM because they were Visibility=Collapsed at build/add
	/// time (T058). When such an element later becomes visible, OnSizeOrOffsetChanged re-emits it —
	/// no other post-build path creates a node and there is no show-counterpart to hide.
	/// </summary>
	private readonly HashSet<IntPtr> _prunedHandles = new();
	/// <summary>
	/// Handles of nodes built by the generic path of <see cref="AddSemanticElement"/>, whose role
	/// <see cref="ResolveGenericRole"/> owns. Factory nodes own their role (e.g. gridcell, or none for a standalone &lt;p&gt;).
	/// </summary>
	private readonly HashSet<IntPtr> _genericPathHandles = new();
	/// <summary>
	/// Semantic nodes that are the source of a relationship (aria-labelledby, aria-describedby,
	/// aria-controls, aria-flowto). Their IDREFs are re-resolved whenever semantic nodes are added or
	/// removed, so a target that appears later (following sibling, Header child, shown after being
	/// Collapsed) is referenced, and one that leaves the tree is never left dangling (FR-019/FR-022).
	/// </summary>
	private readonly Dictionary<IntPtr, RelationshipState> _relationshipPeers = new();
	private bool _relationshipRefreshQueued;

	/// <summary>
	/// Grid and column-header nodes whose aria-rowcount/aria-colcount and aria-sort are read from
	/// their peers. A grid's peer (e.g. the Community Toolkit DataGrid's) raises no event when its
	/// item count, columns or sort change, so these are re-read after the tree under it changes.
	/// </summary>
	private readonly Dictionary<IntPtr, GridState> _grids = new();
	private readonly Dictionary<IntPtr, ColumnHeaderState> _columnHeaders = new();
	private bool _gridRefreshQueued;

	private sealed class GridState(AutomationPeer peer, int rowCount, int columnCount)
	{
		public WeakReference<AutomationPeer> Peer { get; } = new(peer);
		public int RowCount { get; set; } = rowCount;
		public int ColumnCount { get; set; } = columnCount;
	}

	/// <summary>
	/// The last aria-label, indices and selection written for a grid row or cell. A virtualized grid
	/// recycles its rows in place (and its peers raise no event for the new content), so these are
	/// re-read from the peers whenever the grid scrolls, selects or rebinds.
	/// </summary>
	private readonly Dictionary<IntPtr, GridItemState> _gridItems = new();

	private sealed class GridItemState(AutomationPeer peer, UIElement? owner, bool isRow, int rowIndex, int colIndex, string? label, bool selectable, bool selected, AutomationPeer? firstCell)
	{
		private WeakReference<AutomationPeer>? _firstCell = firstCell is null ? null : new(firstCell);

		public WeakReference<AutomationPeer> Peer { get; } = new(peer);
		public WeakReference<UIElement>? Owner { get; } = owner is null ? null : new(owner);
		public bool IsRow { get; } = isRow;
		public int RowIndex { get; set; } = rowIndex;
		public int ColIndex { get; set; } = colIndex;
		public string? Label { get; set; } = label;
		public bool Selectable { get; set; } = selectable;
		public bool Selected { get; set; } = selected;

		// The row's first cell, which a row peer without position or selection takes them from.
		public AutomationPeer? FirstCell
		{
			get => _firstCell is not null && _firstCell.TryGetTarget(out var cell) ? cell : null;
			set
			{
				if (value is null)
				{
					_firstCell = null;
				}
				else if (_firstCell is null)
				{
					_firstCell = new(value);
				}
				else
				{
					_firstCell.SetTarget(value);
				}
			}
		}
	}

	private sealed class ColumnHeaderState(AutomationPeer peer, string? sort)
	{
		public WeakReference<AutomationPeer> Peer { get; } = new(peer);
		public string? Sort { get; set; } = sort;
	}

	private sealed class RelationshipState
	{
		public RelationshipState(AutomationPeer peer) => Peer = new WeakReference<AutomationPeer>(peer);

		public WeakReference<AutomationPeer> Peer { get; }
		public bool HasRelationships { get; set; }
		public SemanticElementFactory.RelationshipIds WrittenIds { get; set; } = SemanticElementFactory.RelationshipIds.None;
		public bool IsUpdating { get; set; }
		public AutomationPeer? PendingPeer { get; set; }
	}

	/// <summary>
	/// Reentrancy depth of <see cref="OnChildAdded"/>. OnChildAdded recurses through a whole subtree
	/// synchronously, so the outermost call (depth returning to 0) is the point at which every node of
	/// that subtree is registered — the moment to refresh relationships once for the whole batch.
	/// </summary>
	private int _onChildAddedDepth;

	// Debounce timer infrastructure for DOM updates (FR-012: 100ms debounce)
	private const int DebounceDelayMs = 100;
	private Timer? _debounceTimer;
	private readonly Queue<AccessibilityUpdateAction> _pendingUpdates = new();
	private readonly object _updateLock = new();

	/// <summary>
	/// Represents an action to perform during a debounced DOM update.
	/// </summary>
	private abstract class AccessibilityUpdateAction
	{
		public abstract void Execute();
	}

	/// <summary>
	/// Update action for property changes on semantic elements.
	/// </summary>
	private sealed class PropertyChangeAction : AccessibilityUpdateAction
	{
		public IntPtr Handle { get; init; }
		public string PropertyName { get; init; } = string.Empty;
		public object? OldValue { get; init; }
		public object? NewValue { get; init; }
		public Action<IntPtr, object?> UpdateAction { get; init; } = null!;

		public override void Execute()
		{
			UpdateAction(Handle, NewValue);
		}
	}

	/// <summary>
	/// Queues an update action for debounced execution.
	/// </summary>
	/// <param name="action">The action to queue.</param>
	private void QueueUpdate(AccessibilityUpdateAction action)
	{
		lock (_updateLock)
		{
			_pendingUpdates.Enqueue(action);
			ResetDebounceTimer();
		}
	}

	/// <summary>
	/// Resets the debounce timer to fire after the debounce delay.
	/// </summary>
	private void ResetDebounceTimer()
	{
		_debounceTimer?.Dispose();
		_debounceTimer = new Timer(
			_ => FlushPendingUpdates(),
			null,
			DebounceDelayMs,
			Timeout.Infinite);
	}

	/// <summary>
	/// Flushes all pending updates to the DOM.
	/// </summary>
	private void FlushPendingUpdates()
	{
		List<AccessibilityUpdateAction> actionsToExecute;

		lock (_updateLock)
		{
			if (_pendingUpdates.Count == 0)
			{
				return;
			}

			actionsToExecute = new List<AccessibilityUpdateAction>(_pendingUpdates);
			_pendingUpdates.Clear();
			_debounceTimer?.Dispose();
			_debounceTimer = null;
		}

		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"Flushing {actionsToExecute.Count} pending accessibility updates");
		}

		foreach (var action in actionsToExecute)
		{
			try
			{
				action.Execute();
			}
			catch (Exception ex)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().Error($"Error executing accessibility update: {ex.Message}", ex);
				}
			}
		}
	}

	/// <summary>
	/// Immediately flushes all pending updates without waiting for debounce.
	/// Call this when accessibility is being disabled or element is being removed.
	/// </summary>
	internal void FlushUpdatesImmediately()
	{
		lock (_updateLock)
		{
			_debounceTimer?.Dispose();
			_debounceTimer = null;
		}

		FlushPendingUpdates();
	}

	/// <summary>
	/// Walks up from <paramref name="from"/> to find the ancestor UIElement whose
	/// Visual.Handle equals <paramref name="handle"/>.
	/// </summary>
	private static UIElement? FindUIElementByHandle(UIElement from, IntPtr handle)
	{
		var current = from.GetParent() as UIElement;
		while (current is not null)
		{
			if (current.Visual.Handle == handle)
			{
				return current;
			}
			current = current.GetParent() as UIElement;
		}
		return null;
	}

	protected override void OnChildAdded(UIElement parent, UIElement child, int? index)
	{
		if (!_isAccessibilityEnabled || _isCreatingAOM)
		{
			return;
		}

		if (_onChildAddedDepth == 0 && TryHandShownListItemToRegion(parent, child))
		{
			return;
		}

		// AddChild also fires while a subtree is still detached (XAML builds bottom-up) and for live parents under
		// a Collapsed ancestor. A node emitted then hangs off the semantic root with zero geometry; attaching the
		// subtree root, or showing the ancestor, replays every descendant through the recursion below instead.
		// A virtualized container's region owns its items (the recursion below never enters it), but AddChild
		// still fires when a container is attached to its items panel: skip it, or the item gets a second node.
		if (!parent.IsActiveInVisualTree
			|| (_onChildAddedDepth == 0 && (IsUnderCollapsedElement(parent) || IsVirtualizedContainerSubtree(parent)))
			|| IsNativeTextControlSubtree(parent))
		{
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] OnChildAdded: skipped child={child.GetType().Name} handle={child.Visual.Handle}: parent {parent.GetType().Name} is detached, under a Collapsed ancestor or inside a region-owned subtree");
			}
			return;
		}

		_onChildAddedDepth++;
		try
		{
			TrySubscribeScrollSource(child);

			// FR-032/T058: a Collapsed element (and its whole subtree) is not rendered — skip both
			// emission and recursion so its descendants do not leak into the AT tree (WinUI: Collapsed
			// is absent from the UIA tree). Equivalent to !child.Visual.IsVisible.
			if (IsPrunedAsHidden(child))
			{
				_prunedHandles.Add(child.Visual.Handle);
				return;
			}

			var isChildSemantic = IsSemanticElement(child);

			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] OnChildAdded: parent={parent.GetType().Name} handle={parent.Visual.Handle} child={child.GetType().Name} handle={child.Visual.Handle} index={index?.ToString(CultureInfo.InvariantCulture) ?? "append"}");
			}

			// Detect virtualized containers for accessibility tracking
			TryRegisterVirtualizedContainer(child);
			// Detect ContentDialog for focus trapping
			TryRegisterModalDialog(child);
			// Detect ComboBox dropdowns so their options form a proper role="listbox"
			TryRegisterComboBox(child);
			TryRealizeComboBoxItem(child);

			// A header row exists only once its first column header does, so it is emitted before that header.
			if (isChildSemantic
				&& !_semanticParentMap.ContainsKey(parent.Visual.Handle)
				&& child.GetOrCreateAutomationPeer()?.GetAutomationControlType() is AutomationControlType.HeaderItem
				&& IsInTrackedGrid(parent))
			{
				var headerRowParent = FindSemanticParent(parent);
				if (AddSemanticElement(headerRowParent, parent, null))
				{
					_semanticParentMap[parent.Visual.Handle] = headerRowParent;
				}
			}

			// Find the nearest semantic ancestor for this child
			var semanticParent = FindSemanticParent(parent);

			if (isChildSemantic)
			{
				// Guard against duplicate additions: ExternalOnChildAdded fires for
				// each child as it's added to the visual tree, but the recursion below
				// also visits children. Without this check, elements at depth D get
				// processed D times, creating duplicate DOM nodes and corrupting
				// the _semanticParentMap (which causes removeChild to throw when
				// the recorded parent doesn't match the actual DOM parent).
				var childHandle = child.Visual.Handle;
				if (!HasSemanticElement(childHandle))
				{
					if (AddSemanticElement(semanticParent, child, index))
					{
						_semanticParentMap[childHandle] = semanticParent;
					}
					else
					{
						if (this.Log().IsEnabled(LogLevel.Warning))
						{
							this.Log().Warn($"[A11y] OnChildAdded: AddSemanticElement failed for {child.GetType().Name} handle={child.Visual.Handle}");
						}
					}
				}
			}

			// Don't recurse into virtualized containers — their items are managed
			// by VirtualizedSemanticRegion via ContainerContentChanging/ElementPrepared.
			// ComboBox dropdown items are realized as role="option" by the listbox region; recursing
			// would also emit each item's content TextBlock as a standalone <p> (duplicate).
			if (child is not (TextBox or PasswordBox or RichEditBox or ComboBoxItem) &&
				(child is not (ListViewBase or ItemsRepeater) || !isChildSemantic))
			{
				// Recurse into children — if this element was skipped,
				// its children will be parented to the nearest semantic ancestor.
				// The semantic membership guard above prevents duplicate additions
				// when the same element is visited via both ExternalOnChildAdded
				// (fired per-child by UIElement) and this recursion.
				foreach (var childChild in child._children)
				{
					OnChildAdded(child, childChild, null);
				}
			}
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"[A11y] OnChildAdded failed for {child.GetType().Name}: {ex.Message}", ex);
			}
		}
		finally
		{
			// Outermost call complete: the whole added subtree is registered, so relationship targets
			// within it (e.g. a following-sibling labeller) can now be resolved (FR-019/FR-022).
			if (--_onChildAddedDepth == 0)
			{
				QueueRelationshipRefresh();
				if (IsInTrackedGrid(parent))
				{
					QueueGridRefresh();
				}

				// The nodes are created while the subtree is attached, before it is arranged and before the
				// transforms above it reach it, so the whole subtree is positioned again after layout.
				QueueSemanticPositioning(child, wholeSubtree: true);
			}
		}
	}

	protected override void OnChildRemoved(UIElement parent, UIElement child)
	{
		if (!_isAccessibilityEnabled || _isCreatingAOM)
		{
			return;
		}

		try
		{
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] OnChildRemoved: parent={parent.GetType().Name} handle={parent.Visual.Handle} child={child.GetType().Name} handle={child.Visual.Handle}");
			}

			TryUnsubscribeScrollSource(child);
			TryUnregisterVirtualizedContainer(child);
			TryUnregisterComboBox(child);
			TryUnrealizeComboBoxItem(child);

			// Remove any children of this element first (they may be semantic even if parent isn't)
			foreach (var childChild in child.GetChildren())
			{
				OnChildRemoved(child, childChild);
			}

			// Only remove from DOM if this element was actually in the semantic tree
			var childHandle = child.Visual.Handle;
			// Checked before the removal below so a removed grid still refreshes.
			var refreshGrids = _grids.ContainsKey(childHandle) || IsInTrackedGrid(parent);
			_relationshipPeers.Remove(childHandle);
			_grids.Remove(childHandle);
			_columnHeaders.Remove(childHandle);
			_gridItems.Remove(childHandle);
			if (_semanticParentMap.TryGetValue(childHandle, out var semanticParent))
			{
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[A11y] OnChildRemoved: REMOVING from semantic tree child={child.GetType().Name} handle={childHandle} semanticParent={semanticParent}");
				}
				RemoveSemanticElement(semanticParent, childHandle);
				_semanticParentMap.Remove(childHandle);
				_prunedHandles.Remove(childHandle);
				_genericPathHandles.Remove(childHandle);
			}
			QueueRelationshipRefresh();
			if (refreshGrids)
			{
				QueueGridRefresh();
			}
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"[A11y] OnChildRemoved failed for {child.GetType().Name}: {ex.Message}", ex);
			}
		}
	}

	private void TryRegisterVirtualizedContainer(UIElement element)
	{
		if (element is not (ItemsRepeater or ListViewBase))
		{
			return;
		}

		// FR-031: a decorative (AccessibilityView=Raw) container — e.g. RadioButtons' InnerRepeater —
		// must NOT be emitted as a listbox/grid region. The walkers recurse into it so its non-decorative
		// items still emit via the normal path.
		if (!IsSemanticElement(element))
		{
			return;
		}

		// Idempotent: a container may be registered both at AOM-build time (BuildSemanticsTreeRecursive)
		// and via the dynamic OnChildAdded path. Registering twice would create duplicate regions/
		// subscriptions and double-emit items.
		var containerHandle = element.Visual.Handle;
		foreach (var existingRegion in _virtualizedRegions)
		{
			if (existingRegion.ContainerHandle == containerHandle)
			{
				return;
			}
		}

		if (element is ItemsRepeater repeater)
		{
			var region = new VirtualizedSemanticRegion(
				repeater.Visual.Handle,
				"listbox",
				repeater.GetOrCreateAutomationPeer()?.GetName(),
				false);
			_virtualizedRegions.Add(region);

			void OnElementPrepared(ItemsRepeater s, ItemsRepeaterElementPreparedEventArgs e)
				=> EmitRealizedItem(region, repeater.Visual.Handle, e.Element, e.Index, repeater.ItemsSourceView?.Count ?? 0, GetVirtualizedItemRole(repeater));

			void OnElementIndexChanged(ItemsRepeater s, ItemsRepeaterElementIndexChangedEventArgs e)
				=> region.OnItemIndexChanged(e.Element.Visual.Handle, e.NewIndex, repeater.ItemsSourceView?.Count ?? 0);

			void OnElementClearing(ItemsRepeater s, ItemsRepeaterElementClearingEventArgs e)
			{
				var info = ItemsRepeater.GetVirtualizationInfo(e.Element);
				if (info is not null)
				{
					region.OnItemUnrealized(e.Element.Visual.Handle, info.Index);
				}
			}

			repeater.ElementPrepared += OnElementPrepared;
			repeater.ElementIndexChanged += OnElementIndexChanged;
			repeater.ElementClearing += OnElementClearing;
			region.Detach = () =>
			{
				repeater.ElementPrepared -= OnElementPrepared;
				repeater.ElementIndexChanged -= OnElementIndexChanged;
				repeater.ElementClearing -= OnElementClearing;
			};

			// Backfill items realized before this container was registered (the AOM-build / Enable-
			// Accessibility-after-load flow); ElementPrepared only fires for FUTURE realizations.
			var totalCount = repeater.ItemsSourceView?.Count ?? 0;
			foreach (var itemElement in repeater.Children)
			{
				var info = ItemsRepeater.GetVirtualizationInfo(itemElement);
				if (info is not null && info.IsRealized)
				{
					EmitRealizedItem(region, repeater.Visual.Handle, itemElement, info.Index, totalCount, GetVirtualizedItemRole(repeater));
				}
			}
		}
		else if (element is ListViewBase listView)
		{
			var isGrid = element is GridView;
			var region = new VirtualizedSemanticRegion(
				listView.Visual.Handle,
				isGrid ? "grid" : "listbox",
				listView.GetOrCreateAutomationPeer()?.GetName(),
				listView.SelectionMode == ListViewSelectionMode.Multiple ||
				listView.SelectionMode == ListViewSelectionMode.Extended);
			_virtualizedRegions.Add(region);

			var itemRole = GetVirtualizedItemRole(listView);

			void OnContainerContentChanging(ListViewBase s, ContainerContentChangingEventArgs e)
			{
				if (!e.InRecycleQueue)
				{
					if (e.ItemContainer is { } itemElement)
					{
						EmitRealizedItem(region, listView.Visual.Handle, itemElement, e.ItemIndex, listView.Items?.Count ?? 0, itemRole, listView);
					}
				}
				else if (e.ItemContainer is { } itemElement)
				{
					region.OnItemUnrealized(itemElement.Visual.Handle, e.ItemIndex);
				}
			}

			listView.ContainerContentChanging += OnContainerContentChanging;
			region.Detach = () => listView.ContainerContentChanging -= OnContainerContentChanging;

			// Backfill already-materialized containers (the Enable-Accessibility-after-load flow).
			var totalCount = listView.Items?.Count ?? 0;
			foreach (var container in listView.MaterializedContainers.OfType<UIElement>())
			{
				var index = listView.IndexFromContainer(container);
				if (index >= 0)
				{
					EmitRealizedItem(region, listView.Visual.Handle, container, index, totalCount, itemRole, listView);
				}
			}
		}
	}

	/// <summary>
	/// The role of a realized item of a virtualized container, shared by its first emission and any re-emission.
	/// </summary>
	private static string GetVirtualizedItemRole(UIElement container) => container is GridView ? "row" : "option";

	private VirtualizedSemanticRegion? FindRegionOfRealizedItem(IntPtr handle)
	{
		foreach (var region in _virtualizedRegions)
		{
			if (region.ContainsRealizedHandle(handle))
			{
				return region;
			}
		}

		return null;
	}

	/// <summary>
	/// Showing a Collapsed container of a virtualized list is reported as an add, with no ElementPrepared or
	/// ContainerContentChanging to follow: its region takes the item, and it is positioned and shown.
	/// </summary>
	/// <param name="parent">The panel the child was reported added to.</param>
	/// <param name="child">The element that was shown or added.</param>
	/// <returns>Whether <paramref name="child"/> is a container of a registered virtualized list.</returns>
	private bool TryHandShownListItemToRegion(UIElement parent, UIElement child)
	{
		// On Skia a container added to its panel is loaded on the next tick, so a loaded add is a Visibility change.
		if (!child.IsLoaded
			|| !(parent is ItemsRepeater || child is SelectorItem)
			|| !parent.IsActiveInVisualTree
			|| IsUnderCollapsedElement(parent))
		{
			return false;
		}

		try
		{
			if (!TryUpdateVirtualizedItemMembership(child))
			{
				return false;
			}

			var positioned = TryPositionVirtualizedItem(child);
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] OnChildAdded: shown {child.GetType().Name} handle={child.Visual.Handle} updated in its region, {(positioned ? "realized" : "not realized")}");
			}
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"[A11y] OnChildAdded failed for shown {child.GetType().Name}: {ex.Message}", ex);
			}
		}

		return true;
	}

	/// <summary>
	/// Positions the node of an item owned by a virtualized region relative to the container node it is nested in,
	/// never with its transform to the root.
	/// </summary>
	/// <param name="item">The element whose offset, size or visibility changed.</param>
	/// <returns>Whether <paramref name="item"/> is owned by a region.</returns>
	private bool TryPositionVirtualizedItem(UIElement item)
	{
		var handle = item.Visual.Handle;
		if (FindRegionOfRealizedItem(handle) is not { } region)
		{
			return false;
		}

		if (FindUIElementByHandle(item, region.ContainerHandle) is { } container)
		{
			region.UpdateItemPositioning(handle, GetRectInSemanticParent(item, container));
		}
		else if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"[A11y] Realized item {item.GetType().Name} handle={handle} is not under its container {region.ContainerHandle}; not positioned");
		}

		return true;
	}

	/// <summary>
	/// Emits a single realized virtualized item into its region — shared by the live
	/// ElementPrepared/ContainerContentChanging handlers and the build-time backfill.
	/// </summary>
	private void EmitRealizedItem(VirtualizedSemanticRegion region, IntPtr containerHandle, UIElement itemElement, int index, int totalCount, string role, ListViewBase? listView = null)
	{
		// FR-031: a realized container may be a decorative/non-semantic element rather than a real
		// destination — e.g. NavigationView hosts NavigationViewItemSeparator and
		// NavigationViewItemHeader (both AccessibilityView=Raw) in the same menu ItemsRepeater as its
		// NavigationViewItems. Emitting those as role="option" exposes decorative clutter to AT
		// (A11y Inspector WARN). Skip anything IsSemanticElement prunes (Raw short-circuit, structural,
		// absorbed TextBlock), matching the membership rule the rest of the AOM walk already enforces.
		if (!IsSemanticElement(itemElement))
		{
			return;
		}

		var peer = itemElement.GetOrCreateAutomationPeer();
		var label = peer?.GetName() ?? string.Empty;
		var bounds = GetSemanticElementBounds(itemElement, containerHandle);
		var state = GetRealizedItemState(itemElement, peer, index, listView);

		region.OnItemRealized(
			itemElement.Visual.Handle,
			index,
			totalCount,
			(float)bounds.X, (float)bounds.Y,
			(float)bounds.Width, (float)bounds.Height,
			role, label,
			ownsSelection: listView is not null,
			state.Selectable, state.Selected, state.Active);
		// Preparation transfers the node from the generic add path to the region, whose clearing
		// event must release ownership even when the element stays in the repeater's recycle pool.
		_semanticParentMap.Remove(itemElement.Visual.Handle);

		if (state.Expanded is { } expanded)
		{
			NativeMethods.UpdateExpandCollapseState(itemElement.Visual.Handle, expanded);
		}
	}

	/// <summary>
	/// A realized item is created with a role, a label and its position only: reads the state the
	/// factory path would have applied, which later reaches the element only through property changes.
	/// </summary>
	private (bool Selectable, bool Selected, bool Active, bool? Expanded) GetRealizedItemState(UIElement itemElement, AutomationPeer? peer, int index, ListViewBase? listView)
	{
		bool selectable = false, selected = false, active = false;
		bool? expanded = null;
		try
		{
			if (listView is not null)
			{
				// Read selection from the list's model by index, as SelectorItemAutomationPeer.IsSelected does:
				// a recycled container can still carry its previous item's IsSelected at this point.
				selectable = listView.SelectionMode != ListViewSelectionMode.None;
				selected = selectable && listView.AutomationPeerIsSelected(index, listView.ItemFromIndex(index));
				active = selected && listView.SelectedIndex == index;
			}
			else if (peer?.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selectionItemProvider)
			{
				// An ItemsRepeater has no selection model: a selectable element (e.g. a NavigationViewItem or an
				// ItemContainer) carries its own state, which a node created here must not lose.
				selected = selectionItemProvider.IsSelected;
				selectable = true;
			}
			else if (itemElement is SelectorItem selectorItem)
			{
				selected = selectorItem.IsSelected;
				selectable = true;
			}

			if (peer?.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expandCollapseProvider)
			{
				expanded = expandCollapseProvider.ExpandCollapseState is ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded;
			}
		}
		catch (Exception ex)
		{
			// Pattern providers can be app-defined peers, which may throw anything. This runs from the
			// list's container callbacks, so a failure must not break realization; the state then
			// reaches the element through its later property changes.
			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"[A11y] Initial state of {itemElement.GetType().Name} not applied: {ex.Message}", ex);
			}
		}

		return (selectable, selected, active, expanded);
	}

	private void TryUnregisterVirtualizedContainer(UIElement element)
	{
		if (element is ItemsRepeater or ListViewBase)
		{
			var handle = element.Visual.Handle;
			for (int i = _virtualizedRegions.Count - 1; i >= 0; i--)
			{
				if (_virtualizedRegions[i].ContainerHandle == handle)
				{
					_virtualizedRegions[i].Dispose();
					_virtualizedRegions.RemoveAt(i);
					break;
				}
			}
		}
	}

	private void TryRegisterModalDialog(UIElement element)
	{
		if (element is ContentDialog dialog && !_trackedDialogs.TryGetValue(dialog, out _))
		{
			void OnOpened(ContentDialog s, ContentDialogOpenedEventArgs e) => OpenModalScope(dialog, wasOpenBefore: false, announce: false);

			void OnClosed(ContentDialog s, ContentDialogClosedEventArgs e)
			{
				if (!IsAccessibilityEnabled || ActiveModalScope is null)
				{
					return;
				}

				if (ActiveModalScope.ModalHandle == dialog.Visual.Handle)
				{
					var parentScope = ActiveModalScope.ParentScope;
					ActiveModalScope.Deactivate();
					ActiveModalScope = parentScope;

					// Update LiveRegionManager: restore parent modal or clear
					if (_liveRegionManager is { } lrm)
					{
						lrm.ActiveModalHandle = parentScope?.ModalHandle ?? IntPtr.Zero;
					}
				}
				else
				{
					// A dialog below the topmost one closed first: take its scope out of the chain, or its trap outlives it.
					for (var scope = ActiveModalScope; scope.ParentScope is { } parent; scope = parent)
					{
						if (parent.ModalHandle == dialog.Visual.Handle)
						{
							scope.ReplaceParentScope(parent.ParentScope);
							parent.Deactivate();
							break;
						}
					}
				}
			}

			// WinUI renames the dialog's popup when these change (ContentDialog::OnPropertyChanged2).
			void OnNameSourceChanged(DependencyObject s, DependencyProperty dp)
			{
				if (IsAccessibilityEnabled && IsActiveModal(dialog.Visual.Handle))
				{
					UpdateModalLabel(dialog);
				}
			}

			dialog.Opened += OnOpened;
			dialog.Closed += OnClosed;
			var titleToken = dialog.RegisterPropertyChangedCallback(ContentDialog.TitleProperty, OnNameSourceChanged);
			var nameToken = dialog.RegisterPropertyChangedCallback(AutomationProperties.NameProperty, OnNameSourceChanged);
			_trackedDialogs.AddOrUpdate(dialog, () =>
			{
				dialog.Opened -= OnOpened;
				dialog.Closed -= OnClosed;
				dialog.UnregisterPropertyChangedCallback(ContentDialog.TitleProperty, titleToken);
				dialog.UnregisterPropertyChangedCallback(AutomationProperties.NameProperty, nameToken);
			});
		}
	}

	/// <summary>
	/// Makes an open dialog modal. Its semantic element is its popup's node (the role="dialog" node that holds the
	/// dialog's content): the ContentDialog itself has no automation peer, so it gets no node of its own.
	/// </summary>
	/// <param name="wasOpenBefore">The dialog was already open when accessibility was enabled: focus is left where it is.</param>
	/// <param name="announce">Announce the dialog's name: it was made modal without a focus move, and it is the top one.</param>
	private void OpenModalScope(ContentDialog dialog, bool wasOpenBefore, bool announce)
	{
		// Opened is queued, so it can arrive after Closed (hidden in the same tick as ShowAsync): no scope then.
		// It can also arrive once accessibility was enabled with the dialog open, which already made the scope.
		if (!IsAccessibilityEnabled || !dialog._popup.IsOpen || IsActiveModal(dialog.Visual.Handle))
		{
			return;
		}

		// Save trigger element (currently focused element before dialog opens)
		var triggerHandle = wasOpenBefore ? IntPtr.Zero : _focusSynchronizer?.CurrentFocusedHandle ?? IntPtr.Zero;

		// Enumerate focusable children within the dialog
		var focusableChildren = new List<IntPtr>();
		EnumerateFocusableChildren(dialog, focusableChildren);

		var elementHandle = dialog._popup.PopupPanel.Visual.Handle;
		var name = GetModalName(dialog);
		if (!string.IsNullOrEmpty(name))
		{
			NativeMethods.UpdateAriaLabel(elementHandle, name);
		}

		// Create and activate the modal focus scope. The trap focuses its first target, so a dialog that was already
		// open gets its targets only once the trap is active.
		var scope = new ModalFocusScope(dialog.Visual.Handle, elementHandle, triggerHandle, wasOpenBefore ? new List<IntPtr>() : focusableChildren);
		scope.Activate(ActiveModalScope);
		ActiveModalScope = scope;
		if (wasOpenBefore)
		{
			scope.UpdateChildren(focusableChildren);
		}

		// Notify LiveRegionManager so it suppresses background live region updates
		if (_liveRegionManager is { } lrm)
		{
			lrm.ActiveModalHandle = dialog.Visual.Handle;
		}

		// Focus moving into the labelled dialog reads its name; a dialog made modal later gets no focus move.
		if (announce && (name ?? GetPopupLabel(dialog)) is { Length: > 0 } announced)
		{
			NativeMethods.AnnounceAssertive(announced);
		}
	}

	/// <summary>
	/// The name WinUI gives a dialog's popup (ContentDialog::SetPopupAutomationProperties): the dialog's Name, else
	/// its title, else its content's text, shortened (ContentDialog::GetPlainText). A blank title or Name counts as
	/// none, and leading blank lines of the content are skipped: WinUI then names the popup "Popup" and "..." instead.
	/// </summary>
	private static string? GetModalName(ContentDialog dialog)
	{
		if (AutomationProperties.GetName(dialog) is { } name && !string.IsNullOrWhiteSpace(name))
		{
			return name;
		}

		if (dialog.Title is { } title && FrameworkElement.GetStringFromObject(title) is { } titleText && !string.IsNullOrWhiteSpace(titleText))
		{
			return titleText;
		}

		var contentText = Popup.TruncateAutomationName(dialog.GetPlainText()?.TrimStart());
		return string.IsNullOrWhiteSpace(contentText) ? null : contentText;
	}

	private void UpdateModalLabel(ContentDialog dialog)
		=> NativeMethods.UpdateAriaLabel(dialog._popup.PopupPanel.Visual.Handle, GetModalName(dialog) ?? GetPopupLabel(dialog) ?? string.Empty);

	// The popup's own name, as its node has it when the dialog gives it none.
	private static string? GetPopupLabel(ContentDialog dialog)
		=> dialog._popup.PopupPanel.GetOrCreateAutomationPeer() is { } peer ? AriaMapper.ResolveLabel(peer) : null;

	/// <summary>
	/// The semantic element of a scroll port is a native scroller that applies the scroll offset itself, and
	/// every semantic element inside it is positioned relative to its semantic parent in content coordinates
	/// (see <see cref="GetRectInSemanticParent"/>), so a scroll moves none of them: only the native offsets
	/// follow, and positions are recomputed only when the zoom changes.
	/// </summary>
	protected override void OnScrollSourceViewChanged(UIElement scrollSource)
	{
		var scrollPort = scrollSource is ScrollViewer { Presenter: UIElement presenter } ? presenter : scrollSource;
		if (scrollPort is not IScrollPortGeometry port || !_semanticParentMap.ContainsKey(scrollPort.Visual.Handle))
		{
			// Without a semantic scroller, the descendants are positioned relative to a semantic element
			// above the scroll port, so they all moved.
			base.OnScrollSourceViewChanged(scrollSource);
			return;
		}

		UpdateNativeScrollOffsets(scrollPort);

		var zoomFactor = port.ZoomFactor;
		if (_scrollPortZoomFactors.TryGetValue(scrollPort, out var positionedZoomFactor) && positionedZoomFactor.Value == zoomFactor)
		{
			return;
		}

		// Only runs when the zoom changes, so a local stack keeps the walk safe from re-entrant scroll notifications.
		var pending = new Stack<UIElement>();
		pending.Push(scrollPort);
		while (pending.Count > 0)
		{
			foreach (var child in pending.Pop().GetChildren())
			{
				// Elements without a semantic element have nothing to position.
				if (_semanticParentMap.ContainsKey(child.Visual.Handle))
				{
					OnSizeOrOffsetChanged(child.Visual);
				}

				pending.Push(child);
			}
		}

		// Recorded once the walk is done, so an interrupted walk is retried on the next scroll.
		_scrollPortZoomFactors.AddOrUpdate(scrollPort, new StrongBox<float>(zoomFactor));
	}

	protected override void OnSizeOrOffsetChanged(Visual visual)
	{
		if (IsAccessibilityEnabled && visual is ContainerVisual containerVisual)
		{
			// Only use Visual.IsVisible (maps to Visibility.Collapsed) for hidden detection.
			// We intentionally do NOT call peer.IsOffscreen() here because
			// UIElement.GetGlobalBoundsWithOptions is currently an unimplemented stub
			// that always returns empty Rect, causing IsOffscreen() to return true
			// for every element with a non-null automation peer. This prevents
			// UpdateSemanticElementPositioning from ever being called after navigation,
			// leaving all elements at (0,0,0,0) hidden.
			var isHidden = !visual.IsVisible;

			if (isHidden)
			{
				if (FindRegionOfRealizedItem(containerVisual.Handle) is { } itemRegion)
				{
					itemRegion.HideItem(containerVisual.Handle);
				}
				else
				{
					NativeMethods.HideSemanticElement(containerVisual.Handle);
				}
			}
			else if (containerVisual.Owner?.Target is UIElement changedElement)
			{
				var handle = containerVisual.Handle;

				// FR-013/FR-014: a ScrollViewer's region eligibility depends on its scrollability,
				// which is only known once its content extent has been computed during layout. When the
				// AOM node was built via OnChildAdded (before layout), the ScrollViewer was not yet
				// scrollable, so the region role was dropped (and a named ScrollViewer fell back to
				// "group"). Re-evaluate the region gate now that a size/offset change has settled the
				// layout, upgrading the node to role=region once it is genuinely scrollable and named.
				TryUpdateScrollRegionRole(changedElement);

				// A split button node built before layout (OnChildAdded) has no measured menu part yet.
				if (FindOwningSplitButton(changedElement) is { } splitButton && HasSemanticElement(splitButton.Visual.Handle))
				{
					SemanticElementFactory.UpdateSplitButtonGeometry(splitButton);
				}

				// A zoom change alters the scroll port's range without raising any scroll pattern
				// property change, but its view change re-emits the port here.
				if (changedElement is IScrollPortGeometry)
				{
					UpdateNativeScrollOffsets(changedElement);
				}

				if (containerVisual.Owner?.Target is UIElement item && TryPositionVirtualizedItem(item))
				{
					return;
				}

				// T058: a previously-Collapsed element pruned at build/add time has no semantic node; now
				// that it is visible again, re-emit it (and its now-visible subtree). No other post-build
				// path creates a node (there is no show-counterpart to HideSemanticElement).
				if (_prunedHandles.Remove(handle))
				{
					var shownParent = changedElement.GetParent() as UIElement;
					if (!changedElement.IsActiveOrAttachedUnderActiveAncestor() || IsNativeTextControlSubtree(shownParent))
					{
						return;
					}
					var shownParentHandle = shownParent is not null ? FindSemanticParent(shownParent) : _rootElementHandle;
					BuildSemanticsTreeRecursive(shownParentHandle, changedElement);
					return;
				}

				if (IsReemittingDescendantPositions)
				{
					// The scroll re-emit walk visits every descendant once, so it positions each node itself.
					TryUpdateSemanticElementPositioning(changedElement, positioned: null);
				}
				else
				{
					QueueSemanticPositioning(changedElement, wholeSubtree: false);
				}
			}
		}
	}

	protected override void OnVisualTransformChanged(Visual visual)
	{
		// Semantic nodes are axis-aligned boxes without a CSS transform: the DOM nesting carries a translation to the
		// nodes below, but not a scale or rotation, which changes the box of every one of them.
		if (IsAccessibilityEnabled && visual is ContainerVisual { Owner.Target: UIElement element })
		{
			QueueSemanticPositioning(element, wholeSubtree: true);
		}
	}

	/// <summary>
	/// Queues an element whose geometry changed, to be positioned once after layout: a layout pass reports an
	/// element's offset and size separately, and can report it before the ancestors that move it are arranged.
	/// </summary>
	/// <param name="wholeSubtree">
	/// Whether the rect of every semantic node below the element changed (a scale or rotation, or nodes created
	/// before layout). Otherwise only the element's own node is positioned, or for an element without one the
	/// nearest semantic nodes below it: the DOM nesting carries a move to the nodes below those.
	/// </param>
	private void QueueSemanticPositioning(UIElement element, bool wholeSubtree)
	{
		// CreateAOM positions every node it creates.
		if (_isCreatingAOM)
		{
			return;
		}

		var pending = _pendingSemanticPositioning ??= new Dictionary<UIElement, bool>(ReferenceEqualityComparer.Instance);
		pending[element] = wholeSubtree || (pending.TryGetValue(element, out var queuedWholeSubtree) && queuedWholeSubtree);
		if (!_isSemanticPositioningScheduled)
		{
			_isSemanticPositioningScheduled = element.DispatcherQueue.TryEnqueue(FlushSemanticPositioning);
			if (!_isSemanticPositioningScheduled)
			{
				pending.Clear();
			}
		}
	}

	private void FlushSemanticPositioning()
	{
		_isSemanticPositioningScheduled = false;
		if (_pendingSemanticPositioning is not { Count: > 0 } pending)
		{
			return;
		}

		_pendingSemanticPositioning = null;
		if (!IsAccessibilityEnabled)
		{
			return;
		}

		var hasWholeSubtree = pending.ContainsValue(true);
		var positioned = new HashSet<IntPtr>();
		foreach (var (element, wholeSubtree) in pending)
		{
			if (!IsCoveredByQueuedAncestor(element, wholeSubtree, pending, hasWholeSubtree))
			{
				UpdateSemanticPositioning(element, wholeSubtree, pending, positioned);
			}
		}
	}

	// Whether the walk of a queued ancestor already positions everything the walk of this element would.
	private bool IsCoveredByQueuedAncestor(UIElement element, bool wholeSubtree, Dictionary<UIElement, bool> pending, bool hasWholeSubtree)
	{
		var crossesSemanticNode = false;
		for (var parent = element.GetParent() as UIElement; parent is not null; parent = parent.GetParent() as UIElement)
		{
			var isSemanticParent = HasSemanticElement(parent.Visual.Handle);

			// A walk that is not for the whole subtree stops at the first semantic nodes below an element without one.
			if (pending.TryGetValue(parent, out var parentWholeSubtree)
				&& (parentWholeSubtree || (!wholeSubtree && !isSemanticParent && !crossesSemanticNode)))
			{
				return true;
			}

			crossesSemanticNode |= isSemanticParent;
			if (crossesSemanticNode && !hasWholeSubtree)
			{
				return false;
			}
		}

		return false;
	}

	/// <summary>
	/// Positions an element's own semantic node, or for an element without one the nearest semantic nodes below
	/// it, and with <paramref name="wholeSubtree"/> every semantic node below it. Each node is positioned once.
	/// </summary>
	private void UpdateSemanticPositioning(UIElement element, bool wholeSubtree, Dictionary<UIElement, bool> pending, HashSet<IntPtr> positioned)
	{
		// A hidden node keeps its geometry until it is shown again: positioning it would reveal it.
		// The root of the tree is never active in the visual tree, and its walk covers every queued element below it.
		var isRoot = element.Visual.Handle == _rootElementHandle;
		if ((!isRoot && !element.IsActiveInVisualTree) || IsPrunedAsHidden(element) || !element.Visual.IsVisible)
		{
			return;
		}

		if (TryUpdateSemanticElementPositioning(element, positioned))
		{
			if (wholeSubtree)
			{
				// The native scroller of a scroll port maps its offsets with the port's transform to the root.
				UpdateNativeScrollOffsets(element);
			}
			else if (!pending.ContainsKey(element) || HasAxisAlignedOrigin(element))
			{
				// The nodes below are positioned relative to this one, so they follow its move, and a resize
				// moves its box relative to them only where the box doesn't start at its origin.
				return;
			}
		}

		foreach (var child in element.GetChildren())
		{
			UpdateSemanticPositioning(child, wholeSubtree, pending, positioned);
		}
	}

	// Whether an element's box starts where its own origin is drawn, so resizing it doesn't move its box relative
	// to the nodes below it, as it does under a rotation or a flip (e.g. right-to-left).
	private static bool HasAxisAlignedOrigin(UIElement element)
	{
		var toRoot = UIElement.GetTransform(from: element, to: null);
		return toRoot.M12 == 0 && toRoot.M21 == 0 && toRoot.M11 >= 0 && toRoot.M22 >= 0;
	}

	/// <summary>
	/// Positions the semantic node of an element, at most once per <paramref name="positioned"/> set.
	/// Returns false for an element pruned from the semantic tree.
	/// </summary>
	private bool TryUpdateSemanticElementPositioning(UIElement element, HashSet<IntPtr>? positioned)
	{
		var handle = element.Visual.Handle;
		var semanticParentHandle = IntPtr.Zero;
		if (handle != _rootElementHandle && !TryGetSemanticParentHandle(handle, out semanticParentHandle))
		{
			return false;
		}

		if (positioned?.Add(handle) ?? true)
		{
			UpdateSemanticElementPositioning(element, semanticParentHandle);
		}

		return true;
	}

	/// <summary>
	/// Resolves the handle of the semantic node a given node is DOM-nested under. A node is either
	/// tracked in <see cref="_semanticParentMap"/> or realized inside a virtualized region, in which
	/// case its DOM parent is that region's container. Returns false for the root node, which has no
	/// semantic parent, and for elements pruned from the accessibility tree.
	/// </summary>
	private bool TryGetSemanticParentHandle(IntPtr handle, out IntPtr semanticParentHandle)
	{
		if (_semanticParentMap.TryGetValue(handle, out semanticParentHandle))
		{
			return true;
		}

		foreach (var region in _virtualizedRegions)
		{
			if (region.ContainsRealizedHandle(handle))
			{
				semanticParentHandle = region.ContainerHandle;
				return true;
			}
		}

		semanticParentHandle = IntPtr.Zero;
		return false;
	}

	private void UpdateSemanticElementPositioning(UIElement element, IntPtr semanticParentHandle)
	{
		var bounds = GetSemanticElementBounds(element, semanticParentHandle);
		NativeMethods.UpdateSemanticElementPositioning(element.Visual.Handle, (float)bounds.Width, (float)bounds.Height, (float)bounds.X, (float)bounds.Y);
	}

	/// <summary>
	/// The rectangle of an element's semantic node, relative to the node of its semantic parent
	/// (see <see cref="GetRectInSemanticParent"/>), or to the root for the root node.
	/// </summary>
	private Windows.Foundation.Rect GetSemanticElementBounds(UIElement element, IntPtr semanticParentHandle)
	{
		if (semanticParentHandle != IntPtr.Zero)
		{
			if (FindUIElementByHandle(element, semanticParentHandle) is { } semanticParent)
			{
				return GetRectInSemanticParent(element, semanticParent);
			}

			if (element.IsActiveInVisualTree && this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"[A11y] Geometry: semantic parent handle {semanticParentHandle} not found in ancestor chain of {element.GetType().Name}; falling back to root-relative bounds.");
			}
		}

		var localRect = new Windows.Foundation.Rect(0, 0, element.Visual.Size.X, element.Visual.Size.Y);
		return UIElement.GetTransform(from: element, to: null).Transform(localRect);
	}

	/// <summary>
	/// <see cref="CreateAOM"/> can run before the first arrange at startup, so the whole tree is positioned
	/// again after the current layout pass and after the next one.
	/// </summary>
	private void QueueStartupGeometryRefresh(UIElement rootElement)
	{
		QueueSemanticPositioning(rootElement, wholeSubtree: true);

		if (rootElement is FrameworkElement root)
		{
			root.LayoutUpdated += OnInitialLayoutUpdated;
			void OnInitialLayoutUpdated(object? sender, object args)
			{
				root.LayoutUpdated -= OnInitialLayoutUpdated;
				if (IsAccessibilityEnabled && _rootElementHandle == root.Visual.Handle)
				{
					QueueSemanticPositioning(root, wholeSubtree: true);
				}
			}
		}
	}

	/// <summary>
	/// Re-evaluates the <c>role=region</c> gate (FR-013/FR-014) for the <see cref="ScrollViewer"/> that
	/// owns or is the nearest semantic ancestor of <paramref name="changedElement"/>, after a layout
	/// change. The gate is layout-dependent (scrollability is only known once the content extent is
	/// computed), but the AOM node may have been built via OnChildAdded before layout — at which point a
	/// scrollable, named ScrollViewer is mis-emitted as <c>role=group</c>. This re-resolves the live DOM role
	/// through <see cref="ResolveGenericRole"/> once layout has settled.
	/// </summary>
	private void TryUpdateScrollRegionRole(UIElement changedElement)
	{
		// Find the ScrollViewer that owns this layout change (itself or the nearest ancestor that has a
		// semantic node). Content growth fires for descendants, so a bounded ancestor walk is needed.
		var current = changedElement;
		while (current is not null)
		{
			if (current is ScrollViewer scrollViewer)
			{
				var handle = scrollViewer.Visual.Handle;
				if (!_genericPathHandles.Contains(handle) || scrollViewer.GetOrCreateAutomationPeer() is not { } peer)
				{
					return;
				}

				// Scrollability only picks between region and group for a named node, so an unnamed one keeps its role.
				var hasAccessibleName = !string.IsNullOrWhiteSpace(AriaMapper.ResolveLabel(peer));
				if (hasAccessibleName)
				{
					NativeMethods.UpdateLandmarkRole(handle, ResolveGenericRole(peer, scrollViewer, hasAccessibleName));
				}

				return;
			}

			current = current.GetParent() as UIElement;
		}
	}

	/// <summary>
	/// Called from TypeScript during Accessibility.setup() to check whether the developer
	/// has opted in to auto-enabling accessibility (bypassing the "Enable Accessibility" button).
	/// </summary>
	[JSExport]
	public static bool IsAutoEnableAccessibility()
		=> FeatureConfiguration.AutomationPeer.AutoEnableAccessibility;

	[JSExport]
	public static Task<bool> IsAutoEnableAccessibilityAsync()
		=> Task.FromResult(IsAutoEnableAccessibility());

	// Retry state for EnableAccessibility if Window isn't ready
	private static int _enableAccessibilityRetryCount;
	private static readonly int MaxEnableAccessibilityRetries = 20; // ~2 seconds with 100ms delay
	private static readonly int EnableAccessibilityRetryDelayMs = 100;

	/// <summary>
	/// Called from TypeScript when the "Enable Accessibility" button is activated by a click, Enter or Space.
	/// A key press that activates it stays with the button and does not reach the app.
	/// </summary>
	[JSExport]
	public static async Task EnableAccessibilityAsync()
	{
		var @this = Instance;

		if (@this.Log().IsEnabled(LogLevel.Debug))
		{
			@this.Log().Debug("[A11y] EnableAccessibility() called");
		}

		if (@this.IsAccessibilityEnabled)
		{
			if (@this.Log().IsEnabled(LogLevel.Warning))
			{
				@this.Log().Warn("[A11y] EnableAccessibility() called for the second time. Returning early.");
			}

			return;
		}

		UIElement? rootElement;

		do
		{
			var window = WebAssemblyWindowWrapper.Instance.Window;

			rootElement = window?.RootElement;

			if (rootElement != null)
			{
				break;
			}
			else
			{
				// Window not yet attached, normal during early boot, retry.
				if (_enableAccessibilityRetryCount < MaxEnableAccessibilityRetries)
				{
					_enableAccessibilityRetryCount++;

					if (@this.Log().IsEnabled(LogLevel.Trace))
					{
						@this.Log().Trace($"[A11y] EnableAccessibility() will retry in {EnableAccessibilityRetryDelayMs}ms (attempt {_enableAccessibilityRetryCount}/{MaxEnableAccessibilityRetries})");
					}

					await Task.Delay(EnableAccessibilityRetryDelayMs);
				}
				else
				{
					// The enable button was removed when it was pressed: bring it back so the user can try again.
					_enableAccessibilityRetryCount = 0;
					NativeMethods.ResetSemanticsRoot();

					throw new TimeoutException("EnableAccessibility() timeout exceeded.");
				}
			}

		} while (true);

		// Success! Window and RootElement are now available
		_enableAccessibilityRetryCount = 0;

		if (@this.Log().IsEnabled(LogLevel.Debug))
		{
			@this.Log().Debug($"[A11y] EnableAccessibility() SUCCESS: rootElement={rootElement.GetType().Name}, children={rootElement.GetChildren().Count}");
		}

		@this._isAccessibilityEnabled = true;
		try
		{
			@this._isCreatingAOM = true;
			try
			{
				@this.CreateAOM(rootElement);
			}
			finally
			{
				@this._isCreatingAOM = false;
			}

			@this.QueueStartupGeometryRefresh(rootElement);
			Control.OnIsFocusableChangedCallback = @this.UpdateIsFocusable;

			// Initialize subsystems
			@this._liveRegionManager = new LiveRegionManager();
			@this._focusSynchronizer = new FocusSynchronizer(@this);
			@this._focusSynchronizer.Initialize();

			// Suppress the duplicate FocusManager.FocusNative path.
			// The FocusSynchronizer handles all focus sync via FocusManager.GotFocus
			// and performs semantic tree resolution before calling into JS.
			FocusManager.SuppressNativeFocus = true;

			@this._focusSearchRoot = rootElement;
			NativeMethods.InstallFocusSentinels();

			var focusManager = global::Uno.UI.Xaml.Core.VisualTree.GetFocusManagerForElement(rootElement);
			if (focusManager is not null)
			{
				@this._focusController = focusManager.FocusObserver.FocusController;
				@this._focusController.FocusDeparting -= @this.OnFocusDeparting;
				@this._focusController.FocusDeparting += @this.OnFocusDeparting;
			}

			// Dialogs opened before accessibility was enabled are modal too. The open popups are replayed bottom first (the
			// list has the top first), as if they opened now: each dialog becomes modal, and a popup over a dialog (a
			// flyout opened from it) is exposed again until a dialog opened after it hides it. Only the top dialog is
			// announced: the others are hidden behind it.
			if (rootElement.XamlRoot is { } xamlRoot)
			{
				var popups = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot).Reverse().ToList();
				var dialogCount = popups.Count(p => p.IsContentDialog && p.Child is ContentDialog);
				var opened = 0;
				foreach (var popup in popups)
				{
					if (popup.IsContentDialog && popup.Child is ContentDialog dialog)
					{
						@this.TryRegisterModalDialog(dialog);
						@this.OpenModalScope(dialog, wasOpenBefore: true, announce: ++opened == dialogCount);
					}
					else if (opened > 0)
					{
						ModalFocusScope.ExposeAboveModals(popup.PopupPanel.Visual.Handle);
					}
				}
			}
		}
		catch (Exception ex)
		{
			// A half-enabled state is dead (the subsystems set up after the failure are missing) and would make
			// every later call return early, so undo it: accessibility can then be enabled again.
			if (@this.Log().IsEnabled(LogLevel.Error))
			{
				@this.Log().Error("[A11y] EnableAccessibility() failed; accessibility was disabled again so it can be retried.", ex);
			}

			DisableAccessibility();
		}
	}

	/// <summary>
	/// Undoes <see cref="EnableAccessibilityAsync"/>: removes the semantic DOM and unhooks every subsystem,
	/// so the app is back to its non-accessible cost and focus behavior. It can be enabled again.
	/// </summary>
	[JSExport]
	public static void DisableAccessibility()
	{
		var @this = Instance;
		if (!@this._isAccessibilityEnabled)
		{
			return;
		}

		if (@this.Log().IsEnabled(LogLevel.Debug))
		{
			@this.Log().Debug("[A11y] DisableAccessibility() called");
		}

		// Cleared first so any handler still subscribed below bails out while we tear down.
		@this._isAccessibilityEnabled = false;

		if (@this._focusController is { } focusController)
		{
			focusController.FocusDeparting -= @this.OnFocusDeparting;
			@this._focusController = null;
		}

		FocusManager.SuppressNativeFocus = false;
		if (Control.OnIsFocusableChangedCallback == @this.UpdateIsFocusable)
		{
			Control.OnIsFocusableChangedCallback = null;
		}

		@this._focusSynchronizer?.Uninitialize();
		@this._focusSynchronizer = null;
		@this._liveRegionManager?.ClearPending();
		@this._liveRegionManager = null;

		for (var scope = @this.ActiveModalScope; scope is not null; scope = scope.ParentScope)
		{
			scope.Deactivate();
		}
		@this.ActiveModalScope = null;

		foreach (var comboBox in @this._trackedComboBoxes.ToArray())
		{
			@this.TryUnregisterComboBox(comboBox);
		}

		foreach (var region in @this._virtualizedRegions)
		{
			region.Dispose();
		}
		@this._virtualizedRegions.Clear();

		foreach (var (_, detach) in @this._trackedDialogs)
		{
			detach();
		}
		@this._trackedDialogs.Clear();

		lock (@this._updateLock)
		{
			@this._debounceTimer?.Dispose();
			@this._debounceTimer = null;
			@this._pendingUpdates.Clear();
		}

		@this._semanticParentMap.Clear();
		@this._prunedHandles.Clear();
		@this._scrollPortZoomFactors.Clear();
		@this._genericPathHandles.Clear();
		@this._relationshipPeers.Clear();
		@this._reAddsAfterComposition.Clear();
		@this._relationshipRefreshQueued = false;
		@this._grids.Clear();
		@this._columnHeaders.Clear();
		@this._gridItems.Clear();
		@this._gridRefreshQueued = false;
		@this._onChildAddedDepth = 0;
		@this._rootElementHandle = IntPtr.Zero;
		@this._focusSearchRoot = null;
		@this._suppressDeparture = false;

		NativeMethods.ResetSemanticsRoot();
	}

	[JSExport]
	public static Task DisableAccessibilityAsync()
	{
		DisableAccessibility();

		return Task.CompletedTask;
	}

	[JSExport]
	public static void OnScroll(IntPtr handle, double horizontalOffset, double verticalOffset)
	{
		var @this = Instance;
		if (GCHandle.FromIntPtr(handle).Target is not ContainerVisual { Owner.Target: UIElement owner })
		{
			return;
		}

		if (owner is not IScrollPortGeometry port)
		{
			if (@this.Log().IsEnabled(LogLevel.Debug))
			{
				@this.Log().Debug($"[A11y] OnScroll ignored for {owner.GetType().Name}: not a mirrored scroll port.");
			}
			return;
		}

		// The native scroller is drawn with the port's transform to the root (see UpdateNativeScrollOffsets).
		var scale = GetScrollPortScale(owner);
		horizontalOffset /= scale.X;
		verticalOffset /= scale.Y;

		// The native range can exceed the managed one (e.g. a semantic child drawn past the content), and the
		// scroller may apply offsets asynchronously, so clamp here and push the clamped target back.
		var clampedHorizontalOffset = Math.Clamp(horizontalOffset, 0, port.ScrollableWidth);
		var clampedVerticalOffset = Math.Clamp(verticalOffset, 0, port.ScrollableHeight);

		if (@this.Log().IsEnabled(LogLevel.Trace))
		{
			@this.Log().Trace($"[A11y] OnScroll {owner.GetType().Name}: requested=({horizontalOffset}, {verticalOffset}) clamped=({clampedHorizontalOffset}, {clampedVerticalOffset})");
		}

		port.ScrollToOffsets(clampedHorizontalOffset, clampedVerticalOffset);

		if (clampedHorizontalOffset != horizontalOffset || clampedVerticalOffset != verticalOffset)
		{
			UpdateNativeScrollOffsets(owner, port, clampedHorizontalOffset, clampedVerticalOffset);
		}
	}

	[JSExport]
	public static Task OnScrollAsync(IntPtr handle, double horizontalOffset, double verticalOffset)
	{
		OnScroll(handle, horizontalOffset, verticalOffset);

		return Task.CompletedTask;
	}

	private static void UpdateNativeScrollOffsets(UIElement scrollPort)
	{
		if (scrollPort is IScrollPortGeometry port)
		{
			UpdateNativeScrollOffsets(scrollPort, port, port.HorizontalOffset, port.VerticalOffset);
		}
	}

	private static void UpdateNativeScrollOffsets(UIElement scrollPort, IScrollPortGeometry port, double horizontalOffset, double verticalOffset)
	{
		// Like its semantic children (see GetRectInSemanticParent), the native scroller is sized with the
		// port's transform to the root, so an ancestor scale applies to its offsets and range too.
		var scale = GetScrollPortScale(scrollPort);
		NativeMethods.UpdateNativeScrollOffsets(
			scrollPort.Visual.Handle,
			horizontalOffset * scale.X,
			verticalOffset * scale.Y,
			port.ZoomedExtentWidth * scale.X,
			port.ZoomedExtentHeight * scale.Y,
			port.ScrollableWidth > 0,
			port.ScrollableHeight > 0);
	}

	private static Vector2 GetScrollPortScale(UIElement scrollPort)
	{
		var toRoot = UIElement.GetTransform(from: scrollPort, to: null);
		var scaleX = new Vector2(toRoot.M11, toRoot.M12).Length();
		var scaleY = new Vector2(toRoot.M21, toRoot.M22).Length();

		// A port scaled to nothing has no native range to map.
		return new Vector2(scaleX > 0 ? scaleX : 1, scaleY > 0 ? scaleY : 1);
	}

	/// <summary>
	/// Called when a button element is invoked (clicked, Enter pressed, or Space pressed).
	/// Routes to the IInvokeProvider.Invoke() method on the automation peer.
	/// </summary>
	[JSExport]
	public static void OnInvoke(IntPtr handle)
	{
		var @this = Instance;
		if (@this.Log().IsEnabled(LogLevel.Trace))
		{
			@this.Log().Trace($"OnInvoke called for handle: {handle}");
		}

		if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
		{
			var peer = owner.GetOrCreateAutomationPeer();
			if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invokeProvider)
			{
				invokeProvider.Invoke();
			}
		}
	}

	[JSExport]
	public static Task OnInvokeAsync(IntPtr handle)
	{
		OnInvoke(handle);

		return Task.CompletedTask;
	}

	/// <summary>
	/// Called when a toggle element (checkbox, radio button) is toggled.
	/// Routes to the IToggleProvider.Toggle() method on the automation peer.
	/// </summary>
	[JSExport]
	public static void OnToggle(IntPtr handle)
	{
		var @this = Instance;
		if (@this.Log().IsEnabled(LogLevel.Trace))
		{
			@this.Log().Trace($"OnToggle called for handle: {handle}");
		}

		if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
		{
			var peer = owner.GetOrCreateAutomationPeer();
			if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider toggleProvider)
			{
				toggleProvider.Toggle();
			}
		}
	}

	[JSExport]
	public static Task OnToggleAsync(IntPtr handle)
	{
		OnToggle(handle);

		return Task.CompletedTask;
	}

	/// <summary>
	/// Called when a slider's value changes.
	/// Routes to the IRangeValueProvider.SetValue() method on the automation peer.
	/// </summary>
	[JSExport]
	public static void OnRangeValueChange(IntPtr handle, double value)
	{
		var @this = Instance;
		if (@this.Log().IsEnabled(LogLevel.Trace))
		{
			@this.Log().Trace($"OnRangeValueChange called for handle: {handle}, value: {value}");
		}

		if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
		{
			var peer = owner.GetOrCreateAutomationPeer();
			if (peer?.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider rangeValueProvider)
			{
				rangeValueProvider.SetValue(value);
			}
		}
	}

	[JSExport]
	public static Task OnRangeValueChangeAsync(IntPtr handle, double value)
	{
		OnRangeValueChange(handle, value);

		return Task.CompletedTask;
	}

	/// <summary>
	/// Called when text is input in a text box.
	/// Routes RichEditBox, TextBox and PasswordBox input to their own accessibility input, and other controls to the
	/// IValueProvider.SetValue() method on the automation peer.
	/// </summary>
	[JSExport]
	public static void OnTextInput(
		IntPtr handle,
		string value,
		int selectionStart,
		int selectionEnd,
		bool selectionIsBackward)
	{
		var @this = Instance;
		if (@this.Log().IsEnabled(LogLevel.Trace))
		{
			@this.Log().Trace($"OnTextInput called for handle: {handle}, value length: {value?.Length ?? 0}, selection: {selectionStart}-{selectionEnd}");
		}

		if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
		{
			if (owner is RichEditBox richEditBox)
			{
				richEditBox.ApplyAccessibilityTextInput(
					value,
					selectionStart,
					selectionEnd,
					selectionIsBackward);
				@this.FlushReAddsAfterComposition();
				return;
			}

			if (owner is ITextBoxHost { Core: { } core })
			{
				// The browser's input events are typing, IME, dictation or autocorrect: user input, not a value set from code.
				if (!core.ApplyAccessibilityTextInput(value, selectionStart, selectionEnd))
				{
					// Nothing changed in the TextBox, so nothing else shows the semantic element its text again.
					@this.SyncTextBoxValueAndSelection(core);
				}

				@this.FlushReAddsAfterComposition();
				return;
			}

			var peer = owner.GetOrCreateAutomationPeer();
			if (peer?.GetPattern(PatternInterface.Value) is IValueProvider valueProvider)
			{
				valueProvider.SetValue(value);
			}
		}

		// compositionend reports through here once the value is committed.
		@this.FlushReAddsAfterComposition();
	}

	[JSExport]
	public static Task OnTextInputAsync(IntPtr handle, string value, int selectionStart, int selectionEnd, bool selectionIsBackward)
	{
		OnTextInput(handle, value, selectionStart, selectionEnd, selectionIsBackward);

		return Task.CompletedTask;
	}

	[JSExport]
	public static void OnTextSelectionChanged(
		IntPtr handle,
		int selectionStart,
		int selectionEnd,
		bool selectionIsBackward)
	{
		if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: RichEditBox richEditBox })
		{
			richEditBox.ApplyAccessibilitySelection(
				selectionStart,
				selectionEnd,
				selectionIsBackward);
		}
	}

	[JSExport]
	public static Task OnTextSelectionChangedAsync(IntPtr handle, int selectionStart, int selectionEnd, bool selectionIsBackward)
	{
		OnTextSelectionChanged(handle, selectionStart, selectionEnd, selectionIsBackward);

		return Task.CompletedTask;
	}

	/// <summary>
	/// Called when a combobox or expander is expanded/collapsed.
	/// Routes to the IExpandCollapseProvider.Expand() or Collapse() method on the automation peer.
	/// </summary>
	[JSExport]
	public static void OnExpandCollapse(IntPtr handle)
	{
		var @this = Instance;
		if (@this.Log().IsEnabled(LogLevel.Trace))
		{
			@this.Log().Trace($"OnExpandCollapse called for handle: {handle}");
		}

		if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
		{
			var peer = owner.GetOrCreateAutomationPeer();
			if (peer?.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expandCollapseProvider)
			{
				// Toggle the expand/collapse state
				if (expandCollapseProvider.ExpandCollapseState == ExpandCollapseState.Collapsed)
				{
					expandCollapseProvider.Expand();
				}
				else
				{
					expandCollapseProvider.Collapse();
				}
			}
		}
	}

	[JSExport]
	public static Task OnExpandCollapseAsync(IntPtr handle)
	{
		OnExpandCollapse(handle);

		return Task.CompletedTask;
	}

	/// <summary>
	/// Called when a list item is selected.
	/// Routes to the ISelectionItemProvider.Select() method on the automation peer.
	/// </summary>
	[JSExport]
	public static void OnSelection(IntPtr handle)
	{
		var @this = Instance;
		if (@this.Log().IsEnabled(LogLevel.Trace))
		{
			@this.Log().Trace($"OnSelection called for handle: {handle}");
		}

		if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
		{
			var peer = GetDropDownItemPeer(owner) ?? owner.GetOrCreateAutomationPeer();
			if (peer?.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selectionItemProvider)
			{
				selectionItemProvider.Select();
			}
		}
	}

	[JSExport]
	public static Task OnSelectionAsync(IntPtr handle)
	{
		OnSelection(handle);

		return Task.CompletedTask;
	}

	/// <summary>
	/// Called when a semantic element receives focus from the browser.
	/// Used to synchronize focus between the semantic DOM and the Uno visual tree.
	/// </summary>
	[JSExport]
	public static void OnFocus(IntPtr handle)
	{
		var instance = Instance;
		if (instance.Log().IsEnabled(LogLevel.Trace))
		{
			instance.Log().Trace($"OnFocus called for handle: {handle}");
		}

		// Route through FocusSynchronizer if available (handles IsSyncing guard)
		if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
		{
			if (owner is ITextBoxHost)
			{
				BrowserInvisibleTextBoxViewExtension.DetachNativeInputPreservingFocus();
			}

			// The browser raises focus synchronously while XAML focus is being mirrored to the DOM: that echo is not
			// a new focus change, and re-applying it as FocusState.Keyboard drew keyboard focus visuals after pointer input.
			if (instance._mirroringFocusToBrowser)
			{
				return;
			}

			if (instance._focusSynchronizer is { } synchronizer)
			{
				synchronizer.OnBrowserFocus(handle, owner);
			}
			else if (owner is Control control && control.IsFocusable)
			{
				control.Focus(FocusState.Keyboard);
			}
		}
	}

	[JSExport]
	public static Task OnFocusAsync(IntPtr handle)
	{
		OnFocus(handle);

		return Task.CompletedTask;
	}

	/// <summary>
	/// Called when a semantic element loses focus in the browser.
	/// Used to synchronize focus between the semantic DOM and the Uno visual tree.
	/// </summary>
	[JSExport]
	public static void OnBlur(IntPtr handle)
	{
		var @this = Instance;
		if (@this.Log().IsEnabled(LogLevel.Trace))
		{
			@this.Log().Trace($"OnBlur called for handle: {handle}");
		}

		// Focus leaving the semantic element is handled by the browser focus system.
		// No explicit action needed here - the Uno FocusManager handles focus transitions.
	}

	[JSExport]
	public static Task OnBlurAsync(IntPtr handle)
	{
		OnBlur(handle);

		return Task.CompletedTask;
	}

	[JSExport]
	public static void OnFocusSentinel(bool isStart)
	{
		var @this = Instance;
		var root = @this._focusSearchRoot;
		if (root is null)
		{
			return;
		}

		var candidate = isStart
			? FocusManager.FindFirstFocusableElement(root)
			: FocusManager.FindLastFocusableElement(root);

		var leaf = candidate is UIElement candidateElement
			? @this.ResolveEntrySemanticLeaf(candidateElement, isStart)
			: null;

		if (leaf is not Control { IsFocusable: true } control)
		{
			return;
		}

		@this._suppressDeparture = true;
		try
		{
			control.Focus(FocusState.Keyboard);

			// Force the DOM sync: when control was already the XAML-focused element,
			// GotFocus does not fire and DOM focus would stay stranded on the sentinel.
			var semanticHandle = @this.ResolveToSemanticHandle(control);
			if (semanticHandle != IntPtr.Zero)
			{
				NativeMethods.FocusSemanticElement(semanticHandle);
			}
		}
		finally
		{
			@this._suppressDeparture = false;
		}
	}

	[JSExport]
	public static Task OnFocusSentinelAsync(bool isStart)
	{
		OnFocusSentinel(isStart);

		return Task.CompletedTask;
	}

	// First/last descendant-or-self owning a focusable semantic element, skipping
	// focusable containers (e.g. a navigation SplitView) that have none of their own.
	private UIElement? ResolveEntrySemanticLeaf(UIElement root, bool first)
	{
		if (HasOwnFocusableSemanticElement(root))
		{
			return root;
		}

		var children = root.GetChildren();
		var ordered = first ? children : children.Reverse();
		foreach (var child in ordered)
		{
			if (child is UIElement childElement
				&& ResolveEntrySemanticLeaf(childElement, first) is { } found)
			{
				return found;
			}
		}

		return null;
	}

	private bool HasOwnFocusableSemanticElement(UIElement element)
		=> HasSemanticElement(element.Visual.Handle)
			&& IsAccessibilityFocusable(element, (element as Control)?.IsFocusable ?? element.IsFocusable);

	private void OnFocusDeparting(object sender, object args)
	{
		if (_suppressDeparture)
		{
			return;
		}

		NativeMethods.FocusDepartureSentinel(BrowserKeyboardInputSource.LastTabWasForward);
	}

	private void UpdateIsFocusable(Control control, bool isFocusable)
	{
		// Only update focusability for elements that are in the semantic DOM tree.
		// Many controls fire IsFocusable changes but were pruned from the semantic
		// tree, so calling into JS would be a no-op (element not found).
		var handle = control.Visual.Handle;
		if (HasSemanticElement(handle))
		{
			NativeMethods.UpdateIsFocusable(handle, IsAccessibilityFocusable(control, isFocusable));
		}
	}

	internal void CreateAOM(UIElement rootElement)
	{
		Debug.Assert(IsAccessibilityEnabled);

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"[A11y] CreateAOM: rootElement={rootElement.GetType().Name}, handle={rootElement.Visual.Handle}, size={rootElement.Visual.Size.X}x{rootElement.Visual.Size.Y}");
		}

		TrySubscribeScrollSource(rootElement);

		// We build an AOM (Accessibility Object Model):
		// https://wicg.github.io/aom/explainer.html
		var rootHandle = rootElement.Visual.Handle;
		_rootElementHandle = rootHandle;

		var rootBounds = GetSemanticElementBounds(rootElement, IntPtr.Zero);
		NativeMethods.AddRootElementToSemanticsRoot(rootHandle, (float)rootBounds.Width, (float)rootBounds.Height, (float)rootBounds.X, (float)rootBounds.Y, IsAccessibilityFocusable(rootElement, rootElement.IsFocusable));

		// Set role="application" on the root so VoiceOver uses app interaction mode
		// instead of document-style page navigation
		NativeMethods.UpdateLandmarkRole(rootHandle, "application");

		var topLevelChildren = rootElement.GetChildren().ToList();
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"[A11y] CreateAOM: building tree for {topLevelChildren.Count} top-level children of {rootElement.GetType().Name}");
		}
		foreach (var child in topLevelChildren)
		{
			BuildSemanticsTreeRecursive(rootHandle, child, depth: 1);
		}

		// FR-019/FR-022: now that the full AOM exists, every relationship target with a semantic node is
		// registered, so sources built before their targets (e.g. a following-sibling labeller) resolve.
		QueueRelationshipRefresh();

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"[A11y] CreateAOM complete");
		}
	}

	internal void UpdateRelationships(AutomationPeer peer, IntPtr handle, bool nodeCreated = false)
	{
		if (!_relationshipPeers.TryGetValue(handle, out var state))
		{
			state = new RelationshipState(peer);
			_relationshipPeers.Add(handle, state);
		}
		else
		{
			state.Peer.SetTarget(peer);

			// A notification raised before the node existed cached IDs that were never written; a new node starts empty.
			if (nodeCreated && !state.IsUpdating)
			{
				state.WrittenIds = SemanticElementFactory.RelationshipIds.None;
			}
		}

		state.PendingPeer = peer;
		if (state.IsUpdating)
		{
			return;
		}

		// Peer queries can mutate their relation collections (including WinUI's placeholder helper).
		// Register before calling out, and publish IDREFs only from the final, non-reentrant snapshot.
		state.IsUpdating = true;
		try
		{
			while (state.PendingPeer is { } currentPeer)
			{
				state.PendingPeer = null;
				var hasRelationships = SemanticElementFactory.ResolveRelationshipAttributes(currentPeer, out var ids);
				ids = WithImplicitAriaControls(handle, ids);
				if (!_relationshipPeers.TryGetValue(handle, out var current) || !ReferenceEquals(current, state))
				{
					return;
				}

				if (state.PendingPeer is null)
				{
					var previous = state.WrittenIds;
					SemanticElementFactory.ApplyRelationshipAttributes(handle, previous, ids);
					state.WrittenIds = ids;

					// A custom peer can stop returning a relationship while its target is collapsed and
					// return it again later, so a source stays tracked until its own node is removed.
					state.HasRelationships |= hasRelationships;

					// aria-labelledby replaced the flattened aria-label; once the labeller is gone, write the name
					// resolved without it (a collapsed labeller contributes none, as in WinUI).
					if (previous.LabelledBy.Length > 0 && ids.LabelledBy.Length == 0 && TryGetPeerOwner(currentPeer, out var owner))
					{
						OnAutomationNameChanged(owner, currentPeer, AriaMapper.ResolveLabel(currentPeer) ?? string.Empty);
					}
				}
			}

			if (!state.HasRelationships)
			{
				_relationshipPeers.Remove(handle);
			}
		}
		finally
		{
			state.PendingPeer = null;
			state.IsUpdating = false;
		}
	}

	internal void QueueRelationshipRefresh()
	{
		if (!_isAccessibilityEnabled || IsDisposed || _relationshipRefreshQueued || _relationshipPeers.Count == 0)
		{
			return;
		}

		// A target can enter or leave the semantic tree without its source collection changing.
		// Refresh only relation-bearing peers, once per batch, after all sibling nodes are registered.
		_relationshipRefreshQueued = true;
		NativeDispatcher.Main.Enqueue(RefreshRelationships, NativeDispatcherPriority.Normal);
	}

	private void RefreshRelationships()
	{
		_relationshipRefreshQueued = false;
		if (!_isAccessibilityEnabled || IsDisposed)
		{
			return;
		}

		foreach (var (handle, state) in _relationshipPeers.ToArray())
		{
			if (!_relationshipPeers.TryGetValue(handle, out var current) || !ReferenceEquals(current, state))
			{
				continue;
			}

			if (HasSemanticElement(handle) && state.Peer.TryGetTarget(out var peer))
			{
				UpdateRelationships(peer, handle);
			}
			else
			{
				_relationshipPeers.Remove(handle);
			}
		}
	}

	internal void TrackGrid(AutomationPeer peer, IntPtr handle, int rowCount, int columnCount)
		=> _grids[handle] = new GridState(peer, rowCount, columnCount);

	internal void TrackGridItem(IntPtr handle, AutomationPeer peer, UIElement? owner, bool isRow, int rowIndex, int colIndex, string? label, bool selectable, bool selected, AutomationPeer? firstCell = null)
		=> _gridItems[handle] = new GridItemState(peer, owner, isRow, rowIndex, colIndex, label, selectable, selected, firstCell);

	internal void TrackColumnHeader(AutomationPeer peer, IntPtr handle, string? sort)
		=> _columnHeaders[handle] = new ColumnHeaderState(peer, sort);

	private void QueueGridRefresh()
	{
		if (!_isAccessibilityEnabled || IsDisposed || _gridRefreshQueued || (_grids.Count == 0 && _columnHeaders.Count == 0 && _gridItems.Count == 0))
		{
			return;
		}

		_gridRefreshQueued = true;
		NativeDispatcher.Main.Enqueue(RefreshGrids, NativeDispatcherPriority.Normal);
	}

	private void RefreshGrids()
	{
		_gridRefreshQueued = false;
		if (!_isAccessibilityEnabled || IsDisposed)
		{
			return;
		}

		foreach (var (handle, state) in _grids.ToArray())
		{
			if (!HasSemanticElement(handle) || !state.Peer.TryGetTarget(out var peer))
			{
				_grids.Remove(handle);
				continue;
			}

			if (peer.GetPattern(PatternInterface.Grid) is IGridProvider grid)
			{
				var rowCount = grid.RowCount;
				var columnCount = grid.ColumnCount;
				if (rowCount != state.RowCount || columnCount != state.ColumnCount)
				{
					state.RowCount = rowCount;
					state.ColumnCount = columnCount;
					NativeMethods.UpdateGridCounts(handle, rowCount, columnCount);
				}
			}
		}

		foreach (var handle in _columnHeaders.Keys.ToArray())
		{
			UpdateColumnHeaderSort(handle);
		}

		foreach (var handle in _gridItems.Keys.ToArray())
		{
			UpdateGridItem(handle);
		}
	}

	private void UpdateGridItem(IntPtr handle)
	{
		if (!_gridItems.TryGetValue(handle, out var state))
		{
			return;
		}

		if (!HasSemanticElement(handle) || !state.Peer.TryGetTarget(out var peer))
		{
			_gridItems.Remove(handle);
			return;
		}

		if (state.IsRow)
		{
			var owner = state.Owner is not null && state.Owner.TryGetTarget(out var ownerElement) ? ownerElement : null;
			var firstCell = state.FirstCell;
			var (rowIndex, selectable, selected) = SemanticElementFactory.GetGridRowState(peer, owner, ref firstCell);
			state.FirstCell = firstCell;
			if (rowIndex != state.RowIndex || selectable != state.Selectable || selected != state.Selected)
			{
				(state.RowIndex, state.Selectable, state.Selected) = (rowIndex, selectable, selected);
				NativeMethods.UpdateGridRowState(handle, rowIndex, selectable, selected);
			}
		}
		else
		{
			var (label, rowIndex, colIndex, selectable, selected) = SemanticElementFactory.GetGridCellState(peer);
			if (label != state.Label || rowIndex != state.RowIndex || colIndex != state.ColIndex || selectable != state.Selectable || selected != state.Selected)
			{
				(state.Label, state.RowIndex, state.ColIndex, state.Selectable, state.Selected) = (label, rowIndex, colIndex, selectable, selected);
				NativeMethods.UpdateGridCellState(handle, label, rowIndex, colIndex, selectable, selected);
			}
		}
	}

	private bool IsInTrackedGrid(UIElement element)
	{
		if (_grids.Count == 0)
		{
			return false;
		}

		for (var current = element; current is not null; current = current.GetParent() as UIElement)
		{
			if (_grids.ContainsKey(current.Visual.Handle))
			{
				return true;
			}
		}

		return false;
	}

	// The children scan creates their peers, so it only runs inside a tracked grid, the only place a header row is valid.
	private bool IsColumnHeaderRow(UIElement element)
		=> IsInTrackedGrid(element) && AriaMapper.IsColumnHeaderRow(element);

	private void UpdateColumnHeaderSort(IntPtr handle)
	{
		if (!_columnHeaders.TryGetValue(handle, out var state))
		{
			return;
		}

		if (!HasSemanticElement(handle) || !state.Peer.TryGetTarget(out var peer))
		{
			_columnHeaders.Remove(handle);
			return;
		}

		var sort = SemanticElementFactory.GetSortDirection(peer);
		if (sort != state.Sort)
		{
			state.Sort = sort;
			NativeMethods.UpdateAriaSort(handle, sort ?? string.Empty);
		}
	}

	/// <summary>
	/// FR-032/T058: a Collapsed element (and its entire subtree) is not rendered and must not be
	/// exposed to assistive technology — matching WinUI (Collapsed is absent from the UIA tree) and
	/// the framework's own render walk (which skips {IsVisible:false} subtrees). Equivalent to
	/// !element.Visual.IsVisible (set only from Arrange's Visibility==Collapsed branch), but read
	/// from the Visibility DP so it also prunes a Collapsed element that has not yet been arranged.
	/// </summary>
	private static bool IsPrunedAsHidden(UIElement element)
		=> element.Visibility == Visibility.Collapsed;

	private static bool IsUnderCollapsedElement(UIElement element)
	{
		for (var current = element; current is not null; current = current.GetParent() as UIElement)
		{
			if (current.Visibility == Visibility.Collapsed)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Determines whether a UIElement should be included in the semantic accessibility tree.
	/// Elements without an automation peer, ARIA role, or automation ID are purely structural
	/// (e.g., Grid, Border, ContentPresenter) and are pruned to reduce DOM bloat.
	/// </summary>
	private bool IsSemanticElement(UIElement element)
	{
		// Elements with AccessibilityView="Raw" are excluded from the accessibility tree entirely.
		// This matches WinUI3 behavior where Raw elements are not exposed to UIA.
		// The exception is the toolkit's column headers presenter: its peer is not a content element, so it
		// reads as Raw, but it is the header row that its (content) column headers must be children of.
		var accessibilityView = AutomationProperties.GetAccessibilityView(element);
		if (accessibilityView == AccessibilityView.Raw && !IsColumnHeaderRow(element))
		{
			return false;
		}

		// ComboBox dropdown items are surfaced as role="option" under a dedicated role="listbox"
		// region (see TryRealizeComboBoxItem). Emitting them through the generic path would orphan
		// them under the Popup's role="dialog", which the browser invalidates (the option resolves
		// to "paragraph"). Skip them here so the listbox region is their sole owner.
		if (element is ComboBoxItem)
		{
			return false;
		}

		// The ComboBox dropdown Popup is a structureless role="dialog" wrapper; its only meaningful
		// content (the options) lives in the listbox region. Suppress the empty dialog node so screen
		// readers don't announce a contentless dialog.
		// Matched via the ComboBox's GetPopup() — a Popup template part does not reliably carry
		// TemplatedParent, so suppress by identity against tracked ComboBoxes (IsComboBoxDropdownPopup).
		// While open, the popup is hosted by its PopupPanel, which is the node carrying that role.
		var dropDownPopup = element as Popup ?? (element as PopupPanel)?.Popup;
		if (dropDownPopup is not null && IsComboBoxDropdownPopup(dropDownPopup))
		{
			return false;
		}

		// TextBlock and RichTextBlock are static text elements that contribute their
		// text content to parent elements via AriaMapper.ResolveLabel(). Including
		// them as separate semantic elements creates:
		// - Nested focusable elements inside buttons/list items (WCAG 4.1.2 violation)
		// - Invalid role="label" announcements (VoiceOver reads as "group")
		// - DOM bloat (122+ extra elements in typical pages)
		// Skip them unless they have explicit accessibility properties set
		// (Name, LandmarkType, LiveSetting, HeadingLevel).
		if (element is TextBlock or RichTextBlock or RichTextBlockOverflow)
		{
			// Keep TextBlocks with explicit accessibility properties
			if (!string.IsNullOrEmpty(AutomationProperties.GetName(element)))
			{
				return true;
			}
			if (AutomationProperties.GetLandmarkType(element) != AutomationLandmarkType.None)
			{
				return true;
			}
			if (AutomationProperties.GetLiveSetting(element) != AutomationLiveSetting.Off)
			{
				return true;
			}
			if (AutomationProperties.GetHeadingLevel(element) != AutomationHeadingLevel.None)
			{
				return true;
			}
			return IsStandaloneBodyText(element);
		}

		// Elements with an automation peer are semantic.
		var peer = element.GetOrCreateAutomationPeer();
		if (peer is not null)
		{
			return true;
		}

		// Elements with an explicit ARIA role override are semantic
		var role = AutomationProperties.FindHtmlRole(element);
		if (!string.IsNullOrEmpty(role))
		{
			return true;
		}

		// Elements with an automationId are semantic (used for testing/identification)
		var automationId = AutomationProperties.GetAutomationId(element);
		if (!string.IsNullOrEmpty(automationId))
		{
			return true;
		}

		// Containers with an explicit AutomationProperties.Name act as accessible groups.
		// This matches WinUI3 behavior where named containers create UIA groups.
		var automationName = AutomationProperties.GetName(element);
		if (!string.IsNullOrEmpty(automationName))
		{
			return true;
		}

		// Elements with a LandmarkType (Navigation, Main, Search, etc.) are semantic.
		// In WinUI3, landmarks create UIA landmark regions for screen reader rotor navigation.
		var landmarkType = AutomationProperties.GetLandmarkType(element);
		if (landmarkType != AutomationLandmarkType.None)
		{
			return true;
		}

		// Elements with a LiveSetting (Polite/Assertive) are semantic.
		// They need to be in the DOM tree so live region announcements work.
		var liveSetting = AutomationProperties.GetLiveSetting(element);
		if (liveSetting != AutomationLiveSetting.Off)
		{
			return true;
		}

		// Scroll ports need semantic nodes for scroll interaction
		if (element.IsScrollPort)
		{
			return true;
		}

		// A column headers presenter without a peer of its own is still the header row of its grid.
		if (IsColumnHeaderRow(element))
		{
			return true;
		}

		// Everything else (Grid, Border, ContentPresenter, StackPanel, etc.) is structural
		return false;
	}

	/// <summary>
	/// FR-015: a plain TextBlock is exposed as standalone body text only when its text is not
	/// already carried by an ancestor control's accessible name (else it would be announced twice).
	/// </summary>
	private static bool IsStandaloneBodyText(UIElement element)
	{
		// RichTextBlockOverflow is the paired-display target of a primary RichTextBlock — never standalone.
		if (element is RichTextBlockOverflow)
		{
			return false;
		}

		// Only TextBlock exposes reliable plain text here; RichTextBlock has no GetPlainText source
		// so it stays pruned (documented FR-015 limitation).
		var text = (element as TextBlock)?.Text;
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}

		// A TextBlock inside a ComboBox carries text that is already conveyed by a richer role, so
		// emitting it as a standalone <p> would duplicate the announcement. ExternalOnChildAdded fires
		// per-element (not only via recursion), so the ComboBoxItem recursion-stop alone cannot prune
		// these — gate on the visual ancestor chain instead:
		//  - under a ComboBoxItem: the dropdown option's label is carried by its role="option" in the
		//    listbox region (TryRealizeComboBoxItem).
		//  - under a ComboBox (but no intervening ComboBoxItem): the head faceplate's selected value is
		//    conveyed by the combobox role/value (aria-activedescendant / the head's name).
		// An ImplicitTextBlock is the auto-generated text of a presenting control's string content
		// (a ComboBoxItem option, the combobox faceplate, a Button caption, …), so its text is always
		// conveyed by that control — never standalone body text. The visual-parent walk below misses
		// popup-hosted content (managed GetParent does not traverse the popup host), so gate on type.
		if (element is ImplicitTextBlock)
		{
			return false;
		}

		if (HasComboBoxOrComboBoxItemAncestor(element))
		{
			return false;
		}

		return !IsAbsorbedByAncestorName(element, text);
	}

	/// <summary>
	/// True when the visual ancestor chain of <paramref name="element"/> includes a ComboBoxItem
	/// (dropdown option) or a ComboBox (head faceplate). Such text is already conveyed by the
	/// listbox option / combobox role, so a plain descendant TextBlock must not be re-emitted as a
	/// standalone &lt;p&gt;.
	/// </summary>
	private static bool HasComboBoxOrComboBoxItemAncestor(UIElement element)
	{
		var node = element.GetParent() as UIElement;
		while (node is not null)
		{
			if (node is ComboBoxItem or ComboBox)
			{
				return true;
			}

			node = node.GetParent() as UIElement;
		}

		return false;
	}

	private static bool IsAbsorbedByAncestorName(UIElement element, string ownText)
	{
		// Walk ancestors looking for the nearest one that names itself from this element.
		// Termination is normally governed by the first peer-bearing ancestor with a resolved
		// accessible name (see the peer.ResolveLabel branch below), which always answers
		// "absorbed" or "not absorbed" and stops the walk. The depth cap is a defensive
		// runaway guard for malformed trees with no named ancestor at all -- 16 is well
		// past any realistic XAML nesting depth for a control's own labelling chain.
		var node = element.GetParent() as UIElement;
		for (var depth = 0; node is not null && depth < 16; depth++, node = node.GetParent() as UIElement)
		{
			// Identity: a ContentControl whose Content IS this element (or whose string content matches)
			// names itself from it (AriaMapper.ResolveLabel / FR-033), so the text is already announced.
			if (node is ContentControl contentControl)
			{
				if (ReferenceEquals(contentControl.Content, element))
				{
					return true;
				}
				if (contentControl.Content is string s && string.Equals(s, ownText, StringComparison.Ordinal))
				{
					return true;
				}
			}

			// First peer-bearing ancestor with a resolved name decides: equal to this text => absorbed;
			// named from something else => this text is not its label and remains standalone.
			if (node.GetOrCreateAutomationPeer() is { } peer)
			{
				var name = AriaMapper.ResolveLabel(peer);
				if (!string.IsNullOrEmpty(name))
				{
					return string.Equals(name, ownText, StringComparison.Ordinal);
				}
			}
		}

		return false;
	}

	/// <summary>
	/// Finds the nearest semantic ancestor handle for a given visual parent.
	/// Walks up the visual tree until it finds a registered semantic node,
	/// including items owned by a virtualized region.
	/// </summary>
	private IntPtr FindSemanticParent(UIElement visualParent)
	{
		var handle = visualParent.Visual.Handle;

		// If the visual parent is itself in the semantic tree, use it
		if (HasSemanticElement(handle))
		{
			return handle;
		}

		// Fallback: walk the visual tree up to find the nearest semantic ancestor
		// that has registered semantic ownership.
		var parent = visualParent.GetParent() as UIElement;
		while (parent is not null)
		{
			var parentHandle = parent.Visual.Handle;
			if (HasSemanticElement(parentHandle))
			{
				return parentHandle;
			}
			parent = parent.GetParent() as UIElement;
		}

		// Ultimate fallback: use the root element handle
		return _rootElementHandle;
	}

	// Mirrors the OnChildAdded recursion, which does not enter a semantic ListViewBase or ItemsRepeater.
	private bool IsVirtualizedContainerSubtree(UIElement? element)
	{
		for (var current = element; current is not null; current = current.GetParent() as UIElement)
		{
			if (current is ListViewBase or ItemsRepeater && IsSemanticElement(current))
			{
				return true;
			}
		}

		return false;
	}

	private bool IsNativeTextControlSubtree(UIElement? element)
	{
		for (var current = element; current is not null; current = current.GetParent() as UIElement)
		{
			if (current is TextBox or PasswordBox or RichEditBox && IsSemanticElement(current))
			{
				return true;
			}
		}

		return false;
	}

	internal void BuildSemanticsTreeRecursive(IntPtr parentHandle, UIElement child, int depth = 0)
	{
		// Same contract as OnChildAdded: an element that fails (e.g. a peer throwing from a property the ARIA
		// mapping reads) is logged and skipped with its subtree, and the rest of the tree is still built.
		try
		{
			BuildSemanticsTreeRecursiveCore(parentHandle, child, depth);
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"[A11y] BuildSemanticsTreeRecursive failed for {child.GetType().Name}: {ex.Message}", ex);
			}
		}
	}

	private void BuildSemanticsTreeRecursiveCore(IntPtr parentHandle, UIElement child, int depth)
	{
		Debug.Assert(IsAccessibilityEnabled);

		TrySubscribeScrollSource(child);
		// Subscribe ComboBoxes encountered during the initial walk, and realize any options
		// for a dropdown that is already open when accessibility is enabled.
		TryRegisterComboBox(child);
		TryRealizeComboBoxItem(child);

		// FR-032/T058: a Collapsed element (and its whole subtree) is not rendered — skip both
		// emission and recursion so its descendants do not leak into the AT tree (WinUI: Collapsed
		// is absent from the UIA tree). Equivalent to !child.Visual.IsVisible.
		if (IsPrunedAsHidden(child))
		{
			_prunedHandles.Add(child.Visual.Handle);
			return;
		}

		var handle = child.Visual.Handle;
		var isSemantic = IsSemanticElement(child);

		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			var peer = child.GetOrCreateAutomationPeer();
			var peerType = peer?.GetAutomationControlType().ToString() ?? "(no peer)";
			this.Log().Trace($"[A11y] BuildTree: depth={depth} type={child.GetType().Name} handle={handle} controlType={peerType} semantic={isSemantic}");
		}

		// Determine the effective parent for children of this element
		var effectiveParent = parentHandle;

		if (isSemantic && !_semanticParentMap.ContainsKey(handle))
		{
			var added = AddSemanticElement(parentHandle, child, null);
			if (added)
			{
				_semanticParentMap[handle] = parentHandle;
				effectiveParent = handle; // children go under this element
			}
			else if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"[A11y] AddSemanticElement returned false for {child.GetType().Name} handle={handle}");
			}
		}

		// Register virtualized containers (and backfill their already-realized items) at AOM-build
		// time. OnChildAdded is suppressed during the initial build (_isCreatingAOM guard), so without
		// this a NavigationView/list already realized at Enable-Accessibility time would never emit its
		// items — ElementPrepared only fires for future realizations (T057/FR-031).
		TryRegisterVirtualizedContainer(child);

		// Don't recurse into virtualized containers — their items are managed
		// by VirtualizedSemanticRegion via ContainerContentChanging/ElementPrepared.
		if (child is (ListViewBase or ItemsRepeater) && isSemantic)
		{
			return;
		}

		// ComboBox dropdown items are realized as role="option" by the listbox region
		// (TryRealizeComboBoxItem above); don't recurse, or each item's content TextBlock would
		// also emit as a standalone <p> alongside its option.
		if (child is ComboBoxItem)
		{
			return;
		}

		// Native text inputs carry their value and selection directly. Their XAML template and
		// RichEditBox text-object peers cannot be represented as descendants of <input>/<textarea>.
		if (isSemantic && child is TextBox or PasswordBox or RichEditBox)
		{
			return;
		}

		// Always recurse into children
		foreach (var childChild in child.GetChildren())
		{
			BuildSemanticsTreeRecursive(effectiveParent, childChild, depth + 1);
		}
	}

	private static Windows.Foundation.Rect GetRectInSemanticParent(UIElement element, UIElement semanticParent)
	{
		var localRect = new Windows.Foundation.Rect(0, 0, element.Visual.Size.X, element.Visual.Size.Y);

		// Semantic elements carry no CSS transform, so a transform shared by the element and its semantic parent
		// (an ancestor ScaleTransform, a scroller's zoom) must not cancel out: both are placed with their
		// transform to the root, and the element relative to where its parent's semantic element is placed.
		var parentToRoot = UIElement.GetTransform(from: semanticParent, to: null);
		var parentBounds = parentToRoot.Transform(new Windows.Foundation.Rect(0, 0, semanticParent.Visual.Size.X, semanticParent.Visual.Size.Y));

		Windows.Foundation.Rect bounds;

		// The semantic element of a scroll port is a native scroller that applies the scroll offset itself,
		// so its children are positioned in zoomed content coordinates: relative to the scrolled content, whose
		// arranged offset (unlike its visual transform) includes neither the scroll translation nor the zoom.
		if (semanticParent is IScrollPortGeometry port && GetScrollPortContent(element, semanticParent) is { } content)
		{
			var rect = UIElement.GetTransform(from: element, to: content).Transform(localRect);
			var zoom = port.ZoomFactor;
			bounds = parentToRoot.Transform(new Windows.Foundation.Rect(
				content.ActualOffset.X + rect.X * zoom,
				content.ActualOffset.Y + rect.Y * zoom,
				rect.Width * zoom,
				rect.Height * zoom));
		}
		else
		{
			bounds = UIElement.GetTransform(from: element, to: null).Transform(localRect);
		}

		return new Windows.Foundation.Rect(bounds.X - parentBounds.X, bounds.Y - parentBounds.Y, bounds.Width, bounds.Height);

		static UIElement? GetScrollPortContent(UIElement element, UIElement scrollPort)
		{
			for (var current = element; current is not null; current = current.GetParent() as UIElement)
			{
				if (current.GetParent() == scrollPort)
				{
					return current;
				}
			}

			return null;
		}
	}

	private bool AddSemanticElement(IntPtr parentHandle, UIElement child, int? index)
	{
		if (!CreateSemanticElement(parentHandle, child, index))
		{
			return false;
		}

		// Page content that appears while a dialog is open is background too. Dialogs, flyouts and other popups
		// opened from the dialog live under a popup panel, the page doesn't: popup content is hidden only when it lies
		// in a hidden subtree (a lower dialog).
		if (ActiveModalScope is not null)
		{
			ModalFocusScope.HideBehindModals(child.Visual.Handle, inHiddenOnly: IsInPopup(child));
		}

		return true;
	}

	private static bool IsInPopup(UIElement element)
	{
		for (var current = element; current is not null; current = current.GetParent() as UIElement)
		{
			if (current is PopupPanel)
			{
				return true;
			}
		}

		return false;
	}

	private bool CreateSemanticElement(IntPtr parentHandle, UIElement child, int? index)
	{
		var bounds = GetSemanticElementBounds(child, parentHandle);
		var x = (float)bounds.X;
		var y = (float)bounds.Y;
		var width = (float)bounds.Width;
		var height = (float)bounds.Height;

		var automationPeer = child.GetOrCreateAutomationPeer();

		// Try to create type-specific semantic elements (button, slider, checkbox, etc.)
		// This provides better keyboard support and screen reader compatibility
		if (automationPeer is not null)
		{
			var elementType = AriaMapper.GetSemanticElementType(automationPeer, child);
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] AddSemanticElement: factory dispatch — control={child.GetType().Name} handle={child.Visual.Handle} elementType={elementType} parent={parentHandle}");
			}

			var created = SemanticElementFactory.CreateElement(
				automationPeer,
				child.Visual.Handle,
				parentHandle,
				index,
				x,
				y,
				width,
				height,
				child,
				IsAccessibilityFocusable(child, child.IsFocusable));

			if (created)
			{
				return true;
			}

			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] AddSemanticElement: factory returned false for {child.GetType().Name} elementType={elementType} — falling through to generic path");
			}
		}

		// The accessible name (aria-label) must come ONLY from the resolved name (ResolveLabel),
		// never the raw GetName() or a descendant-text dump. It is also the gate for landmark/region
		// emission (FR-014): an unlabeled landmark/region MUST NOT be emitted.
		var resolvedName = automationPeer is not null
			? AriaMapper.ResolveLabel(automationPeer)
			: AutomationProperties.GetName(child);
		// A whitespace-only name is dropped by the TS side, so it does not name the node.
		var hasAccessibleName = !string.IsNullOrWhiteSpace(resolvedName);
		var role = ResolveGenericRole(automationPeer, child, hasAccessibleName);
		var landmarkType = AutomationProperties.GetLandmarkType(child);

		// The accessible name (aria-label) comes ONLY from the resolved name (ResolveLabel).
		// AutomationId is surfaced separately as the xamlautomationid attribute and
		// must never leak into aria-label.
		var name = resolvedName;
		var xamlAutomationId = AutomationProperties.GetAutomationId(child);
		var horizontallyScrollable = false;
		var verticallyScrollable = false;

		if (child is IScrollPortGeometry scrollPort)
		{
			// Kept in sync with the managed geometry by UpdateNativeScrollOffsets.
			horizontallyScrollable = scrollPort.ScrollableWidth > 0;
			verticallyScrollable = scrollPort.ScrollableHeight > 0;
		}
		else if (automationPeer is IScrollProvider scrollProvider)
		{
			horizontallyScrollable = scrollProvider.HorizontallyScrollable;
			verticallyScrollable = scrollProvider.VerticallyScrollable;
		}
		else if (child.IsScrollPort)
		{
			// Fallback for scroll ports without a ScrollViewerAutomationPeer
			horizontallyScrollable = true;
			verticallyScrollable = true;
		}

		string? ariaChecked = null;
		if (child is CheckBox checkBox)
		{
			ariaChecked = ConvertToAriaChecked(checkBox.IsChecked);
		}
		else if (child is RadioButton radioButton)
		{
			ariaChecked = ConvertToAriaChecked(radioButton.IsChecked);
		}
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"[A11y] AddSemanticElement: generic path — control={child.GetType().Name} handle={child.Visual.Handle} role='{role}' name='{name}' automationId='{xamlAutomationId}'");
		}

		var result = NativeMethods.AddSemanticElement(parentHandle, child.Visual.Handle, index, width, height, x, y, role ?? string.Empty, name ?? string.Empty, IsAccessibilityFocusable(child, child.IsFocusable), ariaChecked, child.Visual.IsVisible, horizontallyScrollable, verticallyScrollable, child.GetType().Name, xamlAutomationId);

		if (result)
		{
			UpdateNativeScrollOffsets(child);

			// Its semantic children are positioned at the current zoom from here on.
			if (child is IScrollPortGeometry port)
			{
				_scrollPortZoomFactors.AddOrUpdate(child, new StrongBox<float>(port.ZoomFactor));
			}
		}

		if (!result && this.Log().IsEnabled(LogLevel.Error))
		{
			this.Log().Error($"[A11y] AddSemanticElement failed for {child.GetType().Name} handle={child.Visual.Handle} — parent={parentHandle} may not exist in JS DOM");
		}

		// Apply additional ARIA attributes for generic elements (landmarks, live regions, custom role descriptions)
		if (result)
		{
			var handle = child.Visual.Handle;
			_genericPathHandles.Add(handle);

			// aria-roledescription from the AUTHORED AutomationProperties.LocalizedLandmarkType /
			// LocalizedControlType attached properties (null when unset) — NOT the peer's
			// GetLocalized*Type(), which DEFAULTS to the role name (e.g. "button") and would restate
			// the role on every named control (an ARIA anti-pattern). FR-014: roledescription is also
			// not a name substitute, so it is gated on hasAccessibleName.
			if (hasAccessibleName)
			{
				var roleDescription = landmarkType != AutomationLandmarkType.None
					? AutomationProperties.GetLocalizedLandmarkType(child)
					: null;
				if (string.IsNullOrEmpty(roleDescription))
				{
					roleDescription = AutomationProperties.GetLocalizedControlType(child);
				}

				if (!string.IsNullOrEmpty(roleDescription))
				{
					NativeMethods.UpdateAriaRoleDescription(handle, roleDescription);
				}
			}

			// Live regions → aria-live attribute on the element itself
			var childLiveSetting = AutomationProperties.GetLiveSetting(child);
			if (childLiveSetting != AutomationLiveSetting.Off)
			{
				var ariaLive = childLiveSetting == AutomationLiveSetting.Assertive ? "assertive" : "polite";
				NativeMethods.UpdateAriaLive(handle, ariaLive);
			}

			// Generic elements that still expose ExpandCollapse / shortcut keys (e.g. Expander
			// hosted inside a fallback role, custom controls) need aria-expanded / aria-haspopup /
			// aria-keyshortcuts / accesskey applied post-hoc. Factory paths handle their own
			// creation-time wiring.
			if (automationPeer is not null)
			{
				try
				{
					if (automationPeer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expandCollapseProvider)
					{
						var expanded = expandCollapseProvider.ExpandCollapseState == ExpandCollapseState.Expanded ||
									   expandCollapseProvider.ExpandCollapseState == ExpandCollapseState.PartiallyExpanded;
						NativeMethods.UpdateExpandCollapseState(handle, expanded);

						// aria-haspopup from the C# value (FR-028): the popup kind follows the control
						// type, mirroring AriaMapper.GetAriaAttributes.
						var controlType = automationPeer.GetAutomationControlType();
						var hasPopup = controlType switch
						{
							AutomationControlType.ComboBox => "listbox",
							AutomationControlType.Menu or AutomationControlType.MenuItem => "menu",
							_ => null,
						};
						if (!string.IsNullOrEmpty(hasPopup))
						{
							NativeMethods.UpdateAriaHasPopup(handle, hasPopup);
						}
					}
				}
				catch
				{
					// Some peers throw if queried before fully initialized. Update will arrive via property change.
				}

				// aria-keyshortcuts from AcceleratorKey only; AccessKey maps to the HTML accesskey
				// attribute, never conflated into aria-keyshortcuts (FR-028).
				var acceleratorKey = automationPeer.GetAcceleratorKey();
				if (!string.IsNullOrEmpty(acceleratorKey))
				{
					NativeMethods.UpdateAriaKeyShortcuts(handle, acceleratorKey);
				}

				var accessKey = automationPeer.GetAccessKey();
				if (!string.IsNullOrEmpty(accessKey))
				{
					NativeMethods.SetAccessKey(handle, accessKey);
				}

				// Relationship attributes, mirroring the factory path (no dangling IDREF — FR-019/FR-022).
				UpdateRelationships(automationPeer, handle, nodeCreated: true);
			}

			// Owner-scoped attributes sourced from AutomationProperties attached properties
			// (aria-level, aria-busy, lang). Mirrors the factory path so both surface them.
			SemanticElementFactory.ApplyOwnerScopedAriaAttributes(child, automationPeer, handle);
		}

		return result;
	}

	private void RemoveSemanticElement(IntPtr parentHandle, IntPtr childHandle)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"[A11y] RemoveSemanticElement: parent={parentHandle} child={childHandle}");
		}

		NativeMethods.RemoveSemanticElement(parentHandle, childHandle);
	}

	private static string? ConvertToAriaChecked(ToggleState isChecked)
	{
		return isChecked switch
		{
			ToggleState.On => "true",
			ToggleState.Off => "false",
			ToggleState.Indeterminate => "mixed",
			_ => null,
		};
	}

	private static string? ConvertToAriaChecked(bool? isChecked)
	{
		return isChecked switch
		{
			true => "true",
			false => "false",
			null => "mixed",
		};
	}

	private void OnAutomationNameChanged(UIElement element, AutomationPeer peer, string automationId)
	{
		Debug.Assert(IsAccessibilityEnabled);

		// A split button node is named by its explicit name and its (Raw) template parts, not by its peer name.
		if (FindOwningSplitButton(element) is { } splitButton)
		{
			if (HasSemanticElement(splitButton.Visual.Handle))
			{
				SemanticElementFactory.UpdateSplitButtonLabels(splitButton);
			}
			return;
		}

		// The name drives the role of a generic-path node (generic→group, named region/form landmarks),
		// so re-resolve it as creation would.
		if (_genericPathHandles.Contains(element.Visual.Handle))
		{
			var hasAccessibleName = !string.IsNullOrWhiteSpace(AriaMapper.ResolveLabel(peer));
			NativeMethods.UpdateLandmarkRole(element.Visual.Handle, ResolveGenericRole(peer, element, hasAccessibleName));
		}

		NativeMethods.UpdateAriaLabel(element.Visual.Handle, automationId);
	}

	// The split button a node belongs to: the split button itself or one of its (Raw) template parts.
	private static SplitButton? FindOwningSplitButton(UIElement element)
		=> element switch
		{
			SplitButton splitButton => splitButton,
			Button button when button.GetTemplatedParent() is SplitButton owner
				&& (owner.PrimaryButtonPart == button || owner.SecondaryButtonPart == button) => owner,
			_ => null,
		};

	/// <summary>
	/// The role of a node built by the generic path of <see cref="AddSemanticElement"/>. Creation, the live
	/// Name / LandmarkType updates and the post-layout scroll check share it, so a node ends up with the same role
	/// whatever order its state arrived in.
	/// </summary>
	private string? ResolveGenericRole(AutomationPeer? peer, UIElement element, bool hasAccessibleName)
	{
		// An open modal dialog's role belongs to its focus trap.
		if (IsActiveModal(element.Visual.Handle))
		{
			return "dialog";
		}

		if (peer is null && IsColumnHeaderRow(element))
		{
			return "row";
		}

		// Prefer AriaMapper role (covers Image, Group, etc.) over FindHtmlRole.
		var role = (peer is not null ? AriaMapper.GetAriaRole(peer.GetAutomationControlType()) : null)
			?? AutomationProperties.FindHtmlRole(element);

		// FR-013/FR-014: a ScrollViewer (control type Pane → "region") only earns role=region when it
		// is actually scrollable AND named. A non-scrollable or unnamed ScrollViewer must NOT become an
		// (unlabeled) landmark — drop the region role so it renders as a plain structural <div>.
		if (string.Equals(role, "region", StringComparison.Ordinal) &&
			!(hasAccessibleName && peer is not null && AriaMapper.IsScrollable(peer, element)))
		{
			role = null;
		}

		// Containers with AutomationProperties.Name but no peer/role act as accessible groups.
		// This matches WinUI3 where named containers create UIA Group elements.
		if (string.IsNullOrEmpty(role))
		{
			if (!string.IsNullOrWhiteSpace(AutomationProperties.GetName(element)))
			{
				role = "group";
			}
		}
		// WA-01: role=generic (control type Custom) is ARIA name-prohibited. When such an element has
		// an accessible name it would otherwise emit aria-label on a prohibited role (dropped by ATs /
		// flagged by axe "aria-label on prohibited role"). Promote it to role=group, which permits a
		// name — matching WinUI3's named-container → UIA Group.
		else if (string.Equals(role, "generic", StringComparison.Ordinal) && hasAccessibleName)
		{
			role = "group";
		}

		// Elements with a LandmarkType get the corresponding ARIA landmark role.
		// This overrides any other role since landmarks are a higher-level semantic.
		// FR-014: region/form landmarks are only exposed when named (an unnamed region/form is not a
		// landmark; axe "region must have a name"). main/navigation/search are top-level landmarks
		// identified by role alone and keep their role even when unnamed.
		var landmarkType = AutomationProperties.GetLandmarkType(element);
		if (landmarkType != AutomationLandmarkType.None)
		{
			var landmarkRole = AriaMapper.GetLandmarkRole(landmarkType);
			if (AriaMapper.CanExposeLandmarkRole(landmarkRole, hasAccessibleName))
			{
				role = landmarkRole;
			}
			else if (peer is LandmarkTargetAutomationPeer)
			{
				// This peer exists only to promote the landmark. If region/form is invalid because
				// it has no name, do not leak the peer's synthetic Group role into the DOM.
				role = null;
			}
		}

		return role;
	}

	// Whether the handle is an open modal dialog, or the element whose semantic node exposes one.
	private bool IsActiveModal(IntPtr handle)
	{
		for (var scope = ActiveModalScope; scope is not null; scope = scope.ParentScope)
		{
			if (scope.ModalHandle == handle || scope.ElementHandle == handle)
			{
				return true;
			}
		}

		return false;
	}

	protected override void AnnounceOnPlatform(string text, bool assertive)
	{
		if (!NativeDispatcher.Main.HasThreadAccess)
		{
			NativeDispatcher.Main.Enqueue(() => AnnounceOnPlatform(text, assertive));
			return;
		}

		if (assertive)
		{
			NativeMethods.AnnounceAssertive(text);
		}
		else
		{
			NativeMethods.AnnouncePolite(text);
		}
	}

	// WASM overrides to unpin virtualized items on focus change.
	public override void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
	{
		if (eventId == AutomationEvents.AutomationFocusChanged)
		{
			// When focus moves away from a virtualized item, unpin the previously-pinned
			// item so it can be recycled normally. Without this, items accumulate in the
			// semantic DOM forever once focused (memory/DOM leak).
			foreach (var region in _virtualizedRegions)
			{
				if (region.IsFocusPinned)
				{
					region.UnpinFocusedItem();
				}
			}
		}

		// A grid raises its selection and focus events on peers that have no element of their own, so a
		// selection change is only observable through them.
		QueueGridRefreshForPeer(peer);

		base.NotifyAutomationEvent(peer, eventId);
	}

	private void QueueGridRefreshForPeer(AutomationPeer peer)
	{
		if (_gridItems.Count > 0 && TryGetPeerOwner(peer, out var owner) && IsInTrackedGrid(owner))
		{
			QueueGridRefresh();
		}
	}

	// WASM overrides the full property change routing because it has
	// platform-specific behavior (roving tabindex, activedescendant, etc.)
	// that differs from the base routing pattern.
	protected override void NotifyPropertyChangedEventCore(AutomationPeer peer, AutomationProperty automationProperty, object oldValue, object newValue)
	{
		peer = peer.ResolveProviderPeer(resolveEventsSource: true);

		// A virtualized grid recycles its rows in place and reports the new content only as scroll
		// or selection changes on its own peer.
		QueueGridRefreshForPeer(peer);

		if (automationProperty == RichEditBoxAutomationPeer.IsSpellCheckEnabledProperty
			&& TryGetPeerOwner(peer, out var element))
		{
			NativeMethods.UpdateTextBoxSpellCheck(element.Visual.Handle, (bool)newValue);
		}
		else if (automationProperty == TogglePatternIdentifiers.ToggleStateProperty &&
			TryGetPeerOwner(peer, out element))
		{
			var ariaChecked = ConvertToAriaChecked((ToggleState)newValue);
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] PROP CHANGE: ToggleState handle={element.Visual.Handle} element={element.GetType().Name} old={oldValue} new={newValue} ariaChecked={ariaChecked}");
			}

			// ToggleButton uses aria-pressed, ToggleSwitch uses role="switch" + aria-checked,
			// CheckBox/RadioButton use native checked property + aria-checked
			var elementType = AriaMapper.GetSemanticElementType(peer, element);
			if (elementType is SemanticElementType.ToggleButton or SemanticElementType.SplitButton)
			{
				NativeMethods.UpdateAriaPressed(element.Visual.Handle, ariaChecked ?? "false");
			}
			else
			{
				NativeMethods.UpdateAriaChecked(element.Visual.Handle, ariaChecked);

				// Update roving tabindex for radio buttons: the checked radio gets tabindex=0
				if (elementType == SemanticElementType.RadioButton && (ToggleState)newValue == ToggleState.On)
				{
					NativeMethods.UpdateRovingTabindex(IntPtr.Zero, element.Visual.Handle);
				}
			}
		}
		else if (automationProperty == AutomationElementIdentifiers.NameProperty &&
			TryGetPeerOwner(peer, out element))
		{
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] PROP CHANGE: Name handle={element.Visual.Handle} element={element.GetType().Name} old='{oldValue}' new='{newValue}'");
			}
			// Resolve the name as creation does: the peer name alone is empty for a control named by a
			// LabeledBy element that has left the tree, and would drop the restored aria-label.
			OnAutomationNameChanged(element, peer, AriaMapper.ResolveLabel(peer) ?? (string)newValue);

			// A grid that rebinds its rows in place (e.g. after a sort) raises no structural change,
			// but its cells' names change, so re-read the grid's counts and sort state.
			if (IsInTrackedGrid(element))
			{
				QueueGridRefresh();
			}

			// When the accessible name changes on a live region element, trigger
			// the announcement. In WinUI3, the OS UIA framework monitors content
			// changes on live regions automatically. We replicate that here.
			var liveSetting = peer.GetLiveSetting();
			if (liveSetting != AutomationLiveSetting.Off)
			{
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[A11y] PROP CHANGE: Name on LiveRegion — triggering announcement liveSetting={liveSetting} content='{newValue}'");
				}
				_liveRegionManager?.HandleLiveRegionChanged(peer);
			}
		}
		else if (automationProperty == AutomationElementIdentifiers.HelpTextProperty &&
			TryGetPeerOwner(peer, out element))
		{
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] PROP CHANGE: HelpText handle={element.Visual.Handle} element={element.GetType().Name} new='{newValue}'");
			}
			var handle = element.Visual.Handle;
			// HelpText is only the aria-description fallback: an explicit FullDescription takes precedence (AriaMapper).
			var fullDescription = peer.GetFullDescription();
			var description = !string.IsNullOrEmpty(fullDescription)
				? fullDescription
				: _columnHeaders.ContainsKey(handle) && SemanticElementFactory.GetSortFromHelpText(newValue as string) is not null
					? string.Empty
					: newValue as string ?? string.Empty;
			NativeMethods.UpdateAriaDescription(handle, description);
			UpdateColumnHeaderSort(handle);
		}
		else if (automationProperty == AutomationElementIdentifiers.LandmarkTypeProperty &&
			TryGetPeerOwner(peer, out element))
		{
			var attributes = AriaMapper.GetAriaAttributes(peer);
			var hasAccessibleName = !string.IsNullOrWhiteSpace(attributes.Label);
			string? role;
			if (_genericPathHandles.Contains(element.Visual.Handle))
			{
				role = ResolveGenericRole(peer, element, hasAccessibleName);
			}
			else
			{
				role = AriaMapper.CanExposeLandmarkRole(attributes.LandmarkRole, hasAccessibleName)
					? attributes.LandmarkRole
					: attributes.Role;
			}

			NativeMethods.UpdateLandmarkRole(element.Visual.Handle, role);
			UpdateRoleDescription(element.Visual.Handle, attributes.RoleDescription);
		}
		else if (automationProperty == AutomationElementIdentifiers.LocalizedLandmarkTypeProperty &&
			TryGetPeerOwner(peer, out element))
		{
			var roleDescription = AriaMapper.GetAriaAttributes(peer).RoleDescription;
			UpdateRoleDescription(element.Visual.Handle, roleDescription);
		}
		else if (automationProperty == AutomationElementIdentifiers.IsEnabledProperty &&
			TryGetPeerOwner(peer, out element))
		{
			var isDisabled = !(bool)newValue;
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] PROP CHANGE: IsEnabled handle={element.Visual.Handle} element={element.GetType().Name} disabled={isDisabled}");
			}

			// A split button node mirrors each (Raw) part's own enabled state, e.g. a primary part disabled by CanExecute.
			if (FindOwningSplitButton(element) is { } splitButton)
			{
				if (HasSemanticElement(splitButton.Visual.Handle))
				{
					SemanticElementFactory.UpdateSplitButtonPartsDisabled(splitButton);
				}
			}
			else
			{
				NativeMethods.UpdateDisabledState(element.Visual.Handle, isDisabled);
			}
		}
		else if (automationProperty == ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty &&
			TryGetPeerOwner(peer, out element))
		{
			var expanded = (ExpandCollapseState)newValue == ExpandCollapseState.Expanded ||
							(ExpandCollapseState)newValue == ExpandCollapseState.PartiallyExpanded;
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] PROP CHANGE: ExpandCollapse handle={element.Visual.Handle} element={element.GetType().Name} expanded={expanded}");
			}
			NativeMethods.UpdateExpandCollapseState(element.Visual.Handle, expanded);
		}
		else if (automationProperty == SelectionItemPatternIdentifiers.IsSelectedProperty &&
			TryGetPeerOwner(peer, out element))
		{
			var selected = (bool)newValue;
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] PROP CHANGE: IsSelected handle={element.Visual.Handle} element={element.GetType().Name} selected={selected}");
			}
			if (element is RadioButton)
			{
				// RadioButton is a native <input type="radio">; reflect selection as the native
				// checked state (UpdateAriaChecked sets element.checked). aria-selected is invalid on role="radio".
				NativeMethods.UpdateAriaChecked(element.Visual.Handle, selected ? "true" : "false");
			}
			else
			{
				NativeMethods.UpdateSelectionState(element.Visual.Handle, selected);
			}

			// The options of a dropdown are never tab stops, and its head follows the focused option
			// (TryActivateDropDownItem), which WinUI keeps apart from the selected one.
			if (selected && element is not ComboBoxItem)
			{
				// Update roving tabindex: the newly selected item gets tabindex=0,
				// other group members get tabindex=-1 (for listbox options, radio groups, tabs)
				// Use groupHandle=0 to let TS infer the group from the element's context
				NativeMethods.UpdateRovingTabindex(IntPtr.Zero, element.Visual.Handle);

				// Update aria-activedescendant on the parent container (listbox)
				// so screen readers announce the active option without moving DOM focus.
				if (ItemsControl.ItemsControlFromItemContainer(element) is Selector ownerSelector)
				{
					// The peer's parent is only known once the list's children were enumerated.
					NativeMethods.UpdateActiveDescendant(ownerSelector.Visual.Handle, element.Visual.Handle);
				}
				else if (peer.GetParent() is FrameworkElementAutomationPeer { Owner: { } parentOwner })
				{
					NativeMethods.UpdateActiveDescendant(parentOwner.Visual.Handle, element.Visual.Handle);
				}
			}
		}
		else if (automationProperty == ValuePatternIdentifiers.ValueProperty &&
			TryGetPeerOwner(peer, out element))
		{
			if (element is ComboBox valueComboBox)
			{
				// The selected text is the value of the head, not its accessible name (FR-020):
				// it goes to the head's text content and leaves aria-label alone.
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[A11y] PROP CHANGE: ComboBox Value handle={element.Visual.Handle}");
				}
				UpdateComboBoxValue(valueComboBox);
			}
			else if (peer.GetPattern(PatternInterface.Value) is IValueProvider valueProvider)
			{
				// Sync programmatic text value changes to the semantic DOM element
				// (e.g., TextBox.Text set from code-behind)
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[A11y] PROP CHANGE: Value handle={element.Visual.Handle} element={element.GetType().Name} valueLen={valueProvider.Value?.Length ?? 0}");
				}
				UpdateTextBoxValueKeepingSelection(element.Visual.Handle, valueProvider.Value, (element as ITextBoxHost)?.Core);
			}
		}
		else if (automationProperty == ValuePatternIdentifiers.IsReadOnlyProperty &&
			TryGetPeerOwner(peer, out element))
		{
			var isReadOnly = (bool)newValue;
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] PROP CHANGE: IsReadOnly handle={element.Visual.Handle} element={element.GetType().Name} readOnly={isReadOnly}");
			}
			NativeMethods.UpdateTextBoxReadOnly(element.Visual.Handle, isReadOnly);
		}
		else if ((automationProperty == RangeValuePatternIdentifiers.ValueProperty ||
			automationProperty == RangeValuePatternIdentifiers.MinimumProperty ||
			automationProperty == RangeValuePatternIdentifiers.MaximumProperty) &&
			TryGetPeerOwner(peer, out element))
		{
			// Sync slider value/min/max and aria-valuetext to semantic DOM element
			if (peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider rangeValueProvider)
			{
				// Recompute aria-valuetext so VoiceOver announces the updated value
				string? valueText = null;
				if (element is Slider slider)
				{
					var headerText = slider.Header?.ToString();
					if (!string.IsNullOrEmpty(headerText))
					{
						valueText = $"{headerText}: {rangeValueProvider.Value}";
					}
				}

				NativeMethods.UpdateSliderValue(
					element.Visual.Handle,
					rangeValueProvider.Value,
					rangeValueProvider.Minimum,
					rangeValueProvider.Maximum,
					valueText);
			}
		}
		else if ((automationProperty == ScrollPatternIdentifiers.HorizontalScrollPercentProperty ||
			automationProperty == ScrollPatternIdentifiers.VerticalScrollPercentProperty ||
			automationProperty == ScrollPatternIdentifiers.HorizontalViewSizeProperty ||
			automationProperty == ScrollPatternIdentifiers.VerticalViewSizeProperty ||
			automationProperty == ScrollPatternIdentifiers.HorizontallyScrollableProperty ||
			automationProperty == ScrollPatternIdentifiers.VerticallyScrollableProperty) &&
			TryGetPeerOwner(peer, out element))
		{
			// ScrollViewer raises these through its own peer while its presenter is the scroll port;
			// ScrollPresenter is the scroll port itself.
			UpdateNativeScrollOffsets(element is ScrollViewer { Presenter: { } presenter } ? presenter : element);
		}
		else if ((automationProperty == AutomationElementIdentifiers.LabeledByProperty ||
			automationProperty == AutomationElementIdentifiers.DescribedByProperty ||
			automationProperty == AutomationElementIdentifiers.ControlledPeersProperty ||
			automationProperty == AutomationElementIdentifiers.FlowsToProperty) &&
			TryGetPeerOwner(peer, out element))
		{
			UpdateRelationships(peer, element.Visual.Handle);
		}
		else if (automationProperty == AutomationElementIdentifiers.PositionInSetProperty &&
			TryGetPeerOwner(peer, out element))
		{
			// Dynamic aria-posinset/aria-setsize: sync when position changes
			var positionInSet = peer.GetPositionInSet();
			var sizeOfSet = peer.GetSizeOfSet();
			if (positionInSet > 0 && sizeOfSet > 0)
			{
				NativeMethods.UpdatePositionInSet(element.Visual.Handle, positionInSet, sizeOfSet);
			}
		}
		else if (automationProperty == AutomationElementIdentifiers.SizeOfSetProperty &&
			TryGetPeerOwner(peer, out element))
		{
			// Dynamic aria-setsize: sync when set size changes
			var positionInSet = peer.GetPositionInSet();
			var sizeOfSet = peer.GetSizeOfSet();
			if (positionInSet > 0 && sizeOfSet > 0)
			{
				NativeMethods.UpdatePositionInSet(element.Visual.Handle, positionInSet, sizeOfSet);
			}
		}
		else if (automationProperty == AutomationElementIdentifiers.HeadingLevelProperty &&
			TryGetPeerOwner(peer, out element))
		{
			// FR-011: live-sync aria-level on HeadingLevel change. The <hN> tag is fixed at
			// creation (clamped to <h6>), but aria-level carries the true level (1-9), so a
			// runtime change to level 7-9 is reflected without re-creating the element.
			var level = ConvertHeadingLevel(newValue);
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] PROP CHANGE: HeadingLevel handle={element.Visual.Handle} element={element.GetType().Name} level={level}");
			}
			UpdateHeadingLevel(element.Visual.Handle, level);
		}
		else if (automationProperty == AutomationElementIdentifiers.IsDataValidForFormProperty &&
			TryGetPeerOwner(peer, out element))
		{
			// FR-023: live-sync aria-invalid on IsDataValidForForm change (inverted polarity —
			// false means invalid). The attribute is removed when the field becomes valid again.
			var invalid = !(bool)newValue;
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] PROP CHANGE: IsDataValidForForm handle={element.Visual.Handle} element={element.GetType().Name} invalid={invalid}");
			}
			NativeMethods.UpdateAriaInvalid(element.Visual.Handle, invalid);
		}
		else if ((automationProperty == AutomationElementIdentifiers.LiveSettingProperty ||
			automationProperty == AutomationElementIdentifiers.ItemStatusProperty) &&
			TryGetPeerOwner(peer, out element))
		{
			OnOwnerPropertyChanged(element, automationProperty, oldValue, newValue);
		}
	}

	protected override void OnOwnerPropertyChanged(UIElement element, AutomationProperty automationProperty, object oldValue, object newValue)
	{
		if (automationProperty == AutomationElementIdentifiers.LiveSettingProperty)
		{
			OnLiveSettingChanged(element, oldValue as AutomationLiveSetting? ?? AutomationLiveSetting.Off, newValue as AutomationLiveSetting? ?? AutomationLiveSetting.Off);
		}
		else if (automationProperty == AutomationElementIdentifiers.ItemStatusProperty)
		{
			// newValue is the attached value for a DP change but the peer value for InvalidatePeer: read one source.
			var itemStatus = SemanticElementFactory.GetItemStatus(element, element.GetOrCreateAutomationPeer());
			NativeMethods.UpdateAriaBusy(element.Visual.Handle, SemanticElementFactory.IsBusyStatus(itemStatus));
			UpdateColumnHeaderSort(element.Visual.Handle);
		}
	}

	private void OnLiveSettingChanged(UIElement element, AutomationLiveSetting oldValue, AutomationLiveSetting newValue)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"[A11y] PROP CHANGE: LiveSetting handle={element.Visual.Handle} element={element.GetType().Name} old={oldValue} new={newValue}");
		}

		var ariaLive = newValue switch
		{
			AutomationLiveSetting.Assertive => "assertive",
			AutomationLiveSetting.Polite => "polite",
			_ => "",
		};

		// Turning a live region on or off re-creates the node only when that changes whether the element is
		// semantic, or for text elements whose creation path depends on it (they leave the bare-text path).
		var changesNode = (oldValue == AutomationLiveSetting.Off) != (newValue == AutomationLiveSetting.Off)
			&& (element is TextBlock or RichTextBlock or RichTextBlockOverflow
				|| HasSemanticElement(element.Visual.Handle) != IsSemanticElement(element));

		if (changesNode)
		{
			ReAddSemanticElement(element);
		}

		var handle = element.Visual.Handle;
		if (IsRealizedVirtualizedItem(handle))
		{
			NativeMethods.UpdateVirtualizedAriaLive(handle, ariaLive);
		}
		else if (!changesNode)
		{
			NativeMethods.UpdateAriaLive(handle, ariaLive);
		}
	}

	public override void OnAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"OnAutomationEvent: eventId={eventId}, peer={peer.GetType().Name}");
		}

		switch (eventId)
		{
			case AutomationEvents.LiveRegionChanged:
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[A11y] AUTOMATION EVENT: LiveRegionChanged peer={peer.GetType().Name}");
				}
				_liveRegionManager?.HandleLiveRegionChanged(peer);
				break;

			case AutomationEvents.TextEditTextChanged:
			case AutomationEvents.TextPatternOnTextChanged:
				// Sync text value changes to the semantic DOM (handles programmatic TextBox.Text updates)
				if (TryGetPeerOwner(peer, out var textElement))
				{
					if (textElement is RichEditBox richEditBox)
					{
						UpdateRichEditBoxValueAndSelection(richEditBox);
					}
					else if (peer.GetPattern(PatternInterface.Value) is IValueProvider textValueProvider)
					{
						UpdateTextBoxValueKeepingSelection(textElement.Visual.Handle, textValueProvider.Value, (textElement as ITextBoxHost)?.Core);
					}
				}
				break;

			case AutomationEvents.TextPatternOnTextSelectionChanged:
				if (TryGetPeerOwner(peer, out var selectionElement)
					&& selectionElement is RichEditBox selectionRichEditBox)
				{
					UpdateRichEditBoxValueAndSelection(selectionRichEditBox);
				}
				break;

			case AutomationEvents.AutomationFocusChanged:
				// Route focus changes to the semantic DOM so the browser focus ring follows
				UIElement? mirroredFocusElement = null;
				if (TryGetPeerOwner(peer, out var focusElement))
				{
					if (this.Log().IsEnabled(LogLevel.Trace))
					{
						this.Log().Trace($"[A11y] AUTOMATION EVENT: AutomationFocusChanged handle={focusElement.Visual.Handle} element={focusElement.GetType().Name}");
					}

					// An option of an open dropdown never takes DOM focus: the focus synchronizer keeps it on the head.
					if (HasSemanticElement(focusElement.Visual.Handle) && !IsDropDownOption(focusElement))
					{
						MirrorFocusToBrowser(focusElement.Visual.Handle);
						mirroredFocusElement = focusElement;
					}
				}
				_focusSynchronizer?.OnFocusChangeMirrored(mirroredFocusElement);
				break;

			case AutomationEvents.StructureChanged:
				// Structure changes (children added/removed) require the screen reader to
				// re-scan the accessible tree. The browser handles this automatically when
				// DOM nodes are added/removed, so no explicit notification is needed.
				// This is here for completeness and logging.
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[A11y] AUTOMATION EVENT: StructureChanged peer={peer.GetType().Name}");
				}
				break;

			case AutomationEvents.InvokePatternOnInvoked:
				// After a button invoke, screen readers may need to update state.
				// The property change notifications handle the actual state updates;
				// this event is logged for diagnostics.
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[A11y] AUTOMATION EVENT: InvokePatternOnInvoked peer={peer.GetType().Name}");
				}
				break;

			case AutomationEvents.SelectionItemPatternOnElementSelected:
				// Selection events trigger property change notifications which handle
				// the DOM state updates. Log for diagnostics.
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[A11y] AUTOMATION EVENT: SelectionItemPatternOnElementSelected peer={peer.GetType().Name}");
				}
				break;

			case AutomationEvents.SelectionPatternOnInvalidated:
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[A11y] AUTOMATION EVENT: SelectionPatternOnInvalidated peer={peer.GetType().Name}");
				}
				break;
		}
	}

	// Abstract implementations for SkiaAccessibilityBase
	// WASM handles all property routing in the overridden NotifyPropertyChangedEventCore,
	// so these abstract methods are not called directly but must be implemented.
	protected override void UpdateName(nint handle, AutomationPeer peer, string? label)
		=> NativeMethods.UpdateAriaLabel(handle, label ?? string.Empty);
	protected override void UpdateToggleState(nint handle, AutomationPeer peer, ToggleState newState)
		=> NativeMethods.UpdateAriaChecked(handle, AriaMapper.ConvertToggleStateToAriaChecked(newState));
	protected override void UpdateRangeValue(nint handle, AutomationPeer peer, double value)
	{
		// Full range value updates are handled in NotifyPropertyChangedEventCore
		// (which also computes aria-valuetext). This fallback ensures correctness
		// if the base routing is ever invoked directly.
		if (peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider rangeProvider)
		{
			NativeMethods.UpdateSliderValue(handle, value, rangeProvider.Minimum, rangeProvider.Maximum, null);
		}
	}
	protected override void UpdateRangeBounds(nint handle, double min, double max)
		=> NativeMethods.UpdateSliderValue(handle, double.NaN, min, max, null);
	protected override void UpdateTextValue(nint handle, string? value)
		=> UpdateTextBoxValueKeepingSelection(handle, value);
	protected override void UpdateExpandCollapseState(nint handle, bool isExpanded)
		=> NativeMethods.UpdateExpandCollapseState(handle, isExpanded);
	protected override void UpdateEnabled(nint handle, bool enabled)
		=> NativeMethods.UpdateDisabledState(handle, !enabled);
	protected override void UpdateSelected(nint handle, bool selected)
		=> NativeMethods.UpdateSelectionState(handle, selected);
	protected override void UpdateHelpText(nint handle, string? helpText)
		=> NativeMethods.UpdateAriaDescription(handle, helpText ?? string.Empty);
	protected override void UpdateHeadingLevel(nint handle, int level)
		=> NativeMethods.UpdateAriaLevel(handle, level);
	protected override void UpdateLandmark(nint handle, string? landmarkRole)
		=> NativeMethods.UpdateLandmarkRole(handle, landmarkRole);
	protected override void UpdateRoleDescription(nint handle, string? roleDescription)
		=> NativeMethods.UpdateAriaRoleDescription(handle, roleDescription ?? string.Empty);
	protected override void UpdateIsReadOnly(nint handle, bool isReadOnly)
		=> NativeMethods.UpdateTextBoxReadOnly(handle, isReadOnly);
	protected override void UpdateFocusable(nint handle, bool focusable)
		=> NativeMethods.UpdateIsFocusable(handle, focusable);
	protected override void UpdateIsOffscreen(nint handle, bool isOffscreen)
	{
		// When going offscreen, hide the element. When coming back onscreen,
		// OnSizeOrOffsetChanged will restore positioning and visibility.
		if (isOffscreen)
		{
			NativeMethods.HideSemanticElement(handle);
		}
	}
	protected override void SetNativeFocus(nint handle)
	{
		if (HasSemanticElement(handle))
		{
			MirrorFocusToBrowser(handle);
		}
	}

	/// <summary>
	/// Moves browser focus to the semantic element of an element XAML already focused, without the browser's
	/// synchronous focus event coming back through <see cref="OnFocus"/> as a new focus change.
	/// </summary>
	private void MirrorFocusToBrowser(IntPtr handle)
	{
		var wasMirroring = _mirroringFocusToBrowser;
		_mirroringFocusToBrowser = true;
		try
		{
			NativeMethods.FocusSemanticElement(handle);
		}
		finally
		{
			_mirroringFocusToBrowser = wasMirroring;
		}
	}

	protected override void OnAccessibilityViewChanged(
		UIElement element,
		AccessibilityView oldValue,
		AccessibilityView newValue)
		=> ReAddSemanticElement(element);

	private void ReAddSemanticElement(UIElement element)
	{
		if (TryUpdateVirtualizedItemMembership(element))
		{
			return;
		}

		// A detached element has no nodes yet; attaching it builds them from its current properties.
		if (!element.IsActiveInVisualTree)
		{
			return;
		}

		// Restore only browser focus that was in the subtree: XAML focus does not change when the user
		// moves to HTML outside the app, so it alone would steal focus back.
		var focused = element.XamlRoot is { } xamlRoot ? FocusManager.GetFocusedElement(xamlRoot) as UIElement : null;
		var focusHandle = focused is not null && IsSelfOrDescendant(focused, element) ? ResolveToSemanticHandle(focused) : IntPtr.Zero;
		var restoreFocus = focusHandle != IntPtr.Zero && NativeMethods.IsSemanticElementFocused(focusHandle);

		// Re-creating the input would discard the uncommitted IME text; replay once the composition ends.
		if (restoreFocus && NativeMethods.IsSemanticElementComposing(focusHandle))
		{
			if (!_reAddsAfterComposition.Exists(r => r.TryGetTarget(out var queued) && queued == element))
			{
				_reAddsAfterComposition.Add(new WeakReference<UIElement>(element));
			}
			return;
		}

		var parent = element.GetParent() as UIElement
			?? element.GetParentInternal(publicParentOnly: false) as UIElement;
		if (parent is null)
		{
			if (WebAssemblyWindowWrapper.Instance?.Window?.RootElement is { } rootElement)
			{
				RebuildSemanticTree(rootElement);
			}
		}
		else
		{
			var semanticParentHandle = FindSemanticParent(parent);
			var semanticParent = FindAncestorByHandle(parent, semanticParentHandle);
			var anchorHandle = semanticParent is not null
				? FindNextSemanticSibling(semanticParent, semanticParentHandle, element)
				: IntPtr.Zero;

			OnChildRemoved(parent, element);
			OnChildAdded(parent, element, null);

			// The subtree was appended under its semantic parent: move its top-level nodes back to their
			// reading-order position, i.e. before the next semantic sibling in the flattened tree.
			if (anchorHandle != IntPtr.Zero)
			{
				foreach (var handle in GetTopLevelSemanticHandles(element, semanticParentHandle))
				{
					NativeMethods.MoveSemanticElementBefore(handle, anchorHandle);
				}
			}
		}

		// Re-creating (or moving) the nodes drops browser focus while XAML focus is unchanged, so no GotFocus restores it.
		if (restoreFocus && ResolveToSemanticHandle(focused!) is var newFocusHandle && newFocusHandle != IntPtr.Zero)
		{
			MirrorFocusToBrowser(newFocusHandle);
		}
	}

	private void FlushReAddsAfterComposition()
	{
		if (_reAddsAfterComposition.Count == 0)
		{
			return;
		}

		var pending = _reAddsAfterComposition.ToArray();
		_reAddsAfterComposition.Clear();
		foreach (var reference in pending)
		{
			if (reference.TryGetTarget(out var element))
			{
				ReAddSemanticElement(element);
			}
		}
	}

	private static UIElement? FindAncestorByHandle(UIElement start, IntPtr handle)
	{
		for (var current = start; current is not null; current = current.GetParent() as UIElement)
		{
			if (current.Visual.Handle == handle)
			{
				return current;
			}
		}

		return null;
	}

	private static bool IsSelfOrDescendant(UIElement element, UIElement ancestor)
	{
		for (var current = element; current is not null; current = current.GetParent() as UIElement)
		{
			if (current == ancestor)
			{
				return true;
			}
		}

		return false;
	}

	// The first node after `element` (in visual order) that is a direct DOM child of the semantic parent.
	private IntPtr FindNextSemanticSibling(UIElement semanticParent, IntPtr semanticParentHandle, UIElement element)
	{
		var passed = false;
		var result = IntPtr.Zero;

		bool Visit(UIElement node)
		{
			foreach (var child in node.GetChildren())
			{
				if (child == element)
				{
					passed = true;
					continue;
				}

				if (_semanticParentMap.TryGetValue(child.Visual.Handle, out var p) && p == semanticParentHandle)
				{
					if (passed)
					{
						result = child.Visual.Handle;
						return true;
					}

					continue;
				}

				if (Visit(child))
				{
					return true;
				}
			}

			return false;
		}

		Visit(semanticParent);
		return result;
	}

	private List<IntPtr> GetTopLevelSemanticHandles(UIElement element, IntPtr semanticParentHandle)
	{
		var handles = new List<IntPtr>();

		void Visit(UIElement node)
		{
			if (_semanticParentMap.TryGetValue(node.Visual.Handle, out var p) && p == semanticParentHandle)
			{
				handles.Add(node.Visual.Handle);
				return;
			}

			foreach (var child in node.GetChildren())
			{
				Visit(child);
			}
		}

		Visit(element);
		return handles;
	}

	// A virtualized region owns its realized nodes. Update retained nodes in place to preserve focus.
	private bool TryUpdateVirtualizedItemMembership(UIElement element)
	{
		var listView = ItemsControl.ItemsControlFromItemContainer(element) as ListViewBase;
		var container = (UIElement?)listView ?? element.GetParent() as ItemsRepeater;
		if (container is null ||
			_virtualizedRegions.FirstOrDefault(region => region.ContainerHandle == container.Visual.Handle) is not { } region)
		{
			return false;
		}

		var (index, totalCount) = container switch
		{
			ListViewBase list => (list.IndexFromContainer(element), list.Items?.Count ?? 0),
			ItemsRepeater repeater when ItemsRepeater.GetVirtualizationInfo(element) is { IsRealized: true } info
				=> (info.Index, repeater.ItemsSourceView?.Count ?? 0),
			_ => (-1, 0),
		};

		var handle = element.Visual.Handle;
		var isSemantic = index >= 0 && IsSemanticElement(element);
		var isRealized = region.TryGetRealizedIndex(handle, out var realizedIndex);
		if (isRealized && (!isSemantic || realizedIndex != index))
		{
			region.RemoveRealizedItem(handle, realizedIndex);
		}
		else if (!isRealized && !isSemantic && _semanticParentMap.ContainsKey(handle) && element.GetParent() is UIElement parent)
		{
			// A container added to the panel before it was prepared got its node from the tree walk, not the region.
			OnChildRemoved(parent, element);
		}

		if (isSemantic)
		{
			EmitRealizedItem(region, container.Visual.Handle, element, index, totalCount, GetVirtualizedItemRole(container), listView);
		}

		return true;
	}

	private void RebuildSemanticTree(UIElement rootElement)
	{
		foreach (var child in rootElement.GetChildren().ToList())
		{
			OnChildRemoved(rootElement, child);
		}

		NativeMethods.RemoveSemanticElement(IntPtr.Zero, _rootElementHandle);
		_semanticParentMap.Clear();
		_prunedHandles.Clear();
		_scrollPortZoomFactors.Clear();
		_genericPathHandles.Clear();
		_relationshipPeers.Clear();
		_grids.Clear();
		_columnHeaders.Clear();
		_gridItems.Clear();
		// The rebuild reads every element's current state, which supersedes re-adds waiting on a composition.
		_reAddsAfterComposition.Clear();

		_isCreatingAOM = true;
		try
		{
			CreateAOM(rootElement);
		}
		finally
		{
			_isCreatingAOM = false;
		}
	}

	protected override void OnNativeStructureChanged() { }

	internal void SyncTextBoxValueAndSelection(TextBoxCore core)
	{
		if (!_isAccessibilityEnabled || !HasSemanticElement(core.Owner.Visual.Handle))
		{
			return;
		}

		UpdateTextBoxValueKeepingSelection(core.Owner.Visual.Handle, core.Text, core);
	}

	protected override void OnTextControlStateChanged(UIElement element)
	{
		if (element is RichEditBox richEditBox && HasSemanticElement(element.Visual.Handle))
		{
			UpdateRichEditBoxValueAndSelection(richEditBox);
			NativeMethods.UpdateTextBoxReadOnly(element.Visual.Handle, richEditBox.IsReadOnly);
			NativeMethods.UpdateTextBoxPlaceholder(element.Visual.Handle, richEditBox.PlaceholderText ?? string.Empty);
			NativeMethods.UpdateTextBoxSpellCheck(element.Visual.Handle, richEditBox.IsSpellCheckEnabled);
		}
	}

	private static void UpdateRichEditBoxValueAndSelection(RichEditBox richEditBox)
	{
		richEditBox.GetAccessibilitySelection(
			out var selectionStart,
			out var selectionEnd,
			out var selectionIsBackward);
		NativeMethods.UpdateTextBoxValue(
			richEditBox.Visual.Handle,
			richEditBox.GetAccessibilityText(),
			selectionStart,
			selectionEnd,
			selectionIsBackward);
	}

	private static void UpdateTextBoxValueKeepingSelection(IntPtr handle, string? value, TextBoxCore? core = null)
	{
		core ??= TryGetTextBoxForHandle(handle, out var resolvedCore) ? resolvedCore : null;
		var normalizedValue = value ?? core?.Text ?? string.Empty;

		if (TryGetTextSelection(core, normalizedValue.Length, out var selectionStart, out var selectionEnd))
		{
			NativeMethods.UpdateTextBoxValue(handle, normalizedValue, selectionStart, selectionEnd, false);
			return;
		}

		UpdateTextBoxValuePreservingSelection(handle, normalizedValue);
	}

	private static void UpdateTextBoxValuePreservingSelection(IntPtr handle, string value)
		=> NativeMethods.UpdateTextBoxValue(
			handle,
			value ?? string.Empty,
			PreserveTextSelectionSentinel,
			PreserveTextSelectionSentinel,
			false);

	private static bool TryGetTextBoxForHandle(IntPtr handle, [NotNullWhen(true)] out TextBoxCore? core)
	{
		core = null;

		if (handle == IntPtr.Zero)
		{
			return false;
		}

		if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: ITextBoxHost owner })
		{
			core = owner.Core;
			return true;
		}

		return false;
	}

	private static bool TryGetTextSelection(TextBoxCore? core, int maxLength, out int selectionStart, out int selectionEnd)
	{
		selectionStart = PreserveTextSelectionSentinel;
		selectionEnd = PreserveTextSelectionSentinel;

		if (core is null)
		{
			return false;
		}

		selectionStart = Math.Max(0, Math.Min(core.SelectionStart, maxLength));
		selectionEnd = Math.Max(selectionStart, Math.Min(core.SelectionStart + core.SelectionLength, maxLength));
		return true;
	}

	private static partial class NativeMethods
	{
		// ===== Existing Methods =====

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.addRootElementToSemanticsRoot")]
		internal static partial void AddRootElementToSemanticsRoot(IntPtr rootHandle, float width, float height, float x, float y, bool isFocusable);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.addSemanticElement")]
		internal static partial bool AddSemanticElement(IntPtr parentHandle, IntPtr handle, int? index, float width, float height, float x, float y, string role, string automationId, bool isFocusable, string? ariaChecked, bool isVisible, bool horizontallyScrollable, bool verticallyScrollable, string temporary, string? xamlAutomationId);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.removeSemanticElement")]
		internal static partial void RemoveSemanticElement(IntPtr parentHandle, IntPtr childHandle);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaLabel")]
		internal static partial void UpdateAriaLabel(IntPtr handle, string automationId);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaChecked")]
		internal static partial void UpdateAriaChecked(IntPtr handle, string? ariaChecked);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateNativeScrollOffsets")]
		internal static partial void UpdateNativeScrollOffsets(IntPtr handle, double horizontalOffset, double verticalOffset, double extentWidth, double extentHeight, bool horizontallyScrollable, bool verticallyScrollable);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateSemanticElementPositioning")]
		internal static partial void UpdateSemanticElementPositioning(IntPtr handle, float width, float height, float x, float y);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateIsFocusable")]
		internal static partial void UpdateIsFocusable(IntPtr handle, bool isFocusable);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.hideSemanticElement")]
		internal static partial void HideSemanticElement(IntPtr handle);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.announcePolite")]
		internal static partial void AnnouncePolite(string text);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.announceAssertive")]
		internal static partial void AnnounceAssertive(string text);

		// ===== State Update Methods =====

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateSliderValue")]
		internal static partial void UpdateSliderValue(IntPtr handle, double value, double min, double max, string? valueText);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateTextBoxValue")]
		internal static partial void UpdateTextBoxValue(IntPtr handle, string value, int selectionStart, int selectionEnd, bool selectionIsBackward);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateTextBoxReadOnly")]
		internal static partial void UpdateTextBoxReadOnly(IntPtr handle, bool isReadOnly);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateTextBoxSpellCheck")]
		internal static partial void UpdateTextBoxSpellCheck(IntPtr handle, bool isSpellCheckEnabled);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateTextBoxPlaceholder")]
		internal static partial void UpdateTextBoxPlaceholder(IntPtr handle, string placeholder);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateExpandCollapseState")]
		internal static partial void UpdateExpandCollapseState(IntPtr handle, bool expanded);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateSelectionState")]
		internal static partial void UpdateSelectionState(IntPtr handle, bool selected);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateDisabledState")]
		internal static partial void UpdateDisabledState(IntPtr handle, bool disabled);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateActiveDescendant")]
		internal static partial void UpdateActiveDescendant(IntPtr containerHandle, IntPtr activeItemHandle);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateComboBoxValue")]
		internal static partial void UpdateComboBoxValue(IntPtr handle, string? value);

		// ===== VoiceOver Enhancement Methods =====

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaDescription")]
		internal static partial void UpdateAriaDescription(IntPtr handle, string description);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateLandmarkRole")]
		internal static partial void UpdateLandmarkRole(IntPtr handle, string? role);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaRoleDescription")]
		internal static partial void UpdateAriaRoleDescription(IntPtr handle, string roleDescription);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaLevel")]
		internal static partial void UpdateAriaLevel(IntPtr handle, int level);

		// ===== Additional ARIA Attribute Updates =====

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updatePositionInSet")]
		internal static partial void UpdatePositionInSet(IntPtr handle, int positionInSet, int sizeOfSet);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaInvalid")]
		internal static partial void UpdateAriaInvalid(IntPtr handle, bool invalid);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaPressed")]
		internal static partial void UpdateAriaPressed(IntPtr handle, string pressed);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaKeyShortcuts")]
		internal static partial void UpdateAriaKeyShortcuts(IntPtr handle, string keyShortcuts);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaHasPopup")]
		internal static partial void UpdateAriaHasPopup(IntPtr handle, string hasPopup);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.setAccessKey")]
		internal static partial void SetAccessKey(IntPtr handle, string accessKey);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaLive")]
		internal static partial void UpdateAriaLive(IntPtr handle, string ariaLive);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateVirtualizedAriaLive")]
		internal static partial void UpdateVirtualizedAriaLive(IntPtr handle, string ariaLive);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaBusy")]
		internal static partial void UpdateAriaBusy(IntPtr handle, bool busy);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.moveSemanticElementBefore")]
		internal static partial void MoveSemanticElementBefore(IntPtr handle, IntPtr anchorHandle);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateGridCounts")]
		internal static partial void UpdateGridCounts(IntPtr handle, int rowCount, int columnCount);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateGridRowState")]
		internal static partial void UpdateGridRowState(IntPtr handle, int rowIndex, bool selectable, bool selected);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateGridCellState")]
		internal static partial void UpdateGridCellState(IntPtr handle, string? label, int rowIndex, int colIndex, bool selectable, bool selected);

		[JSImport("globalThis.Uno.UI.Runtime.SemanticElements.updateAriaSort")]
		internal static partial void UpdateAriaSort(IntPtr handle, string sort);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.isSemanticElementFocused")]
		internal static partial bool IsSemanticElementFocused(IntPtr handle);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.isSemanticElementComposing")]
		internal static partial bool IsSemanticElementComposing(IntPtr handle);

		// ===== Relationship Attributes =====

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaDescribedBy")]
		internal static partial void UpdateAriaDescribedBy(IntPtr handle, string idList);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaControls")]
		internal static partial void UpdateAriaControls(IntPtr handle, string idList);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateAriaFlowTo")]
		internal static partial void UpdateAriaFlowTo(IntPtr handle, string idList);

		// ===== Roving Tabindex =====

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateRovingTabindex")]
		internal static partial void UpdateRovingTabindex(IntPtr groupHandle, IntPtr activeHandle);

		// ===== Focus Management =====

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.focusSemanticElement")]
		internal static partial void FocusSemanticElement(IntPtr handle);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.resetSemanticsRoot")]
		internal static partial void ResetSemanticsRoot();

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.installFocusSentinels")]
		internal static partial void InstallFocusSentinels();

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.focusDepartureSentinel")]
		internal static partial void FocusDepartureSentinel(bool isForward);
	}
}
