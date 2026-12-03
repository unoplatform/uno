#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Accessibility;
using CoreGraphics;
using Foundation;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using UIKit;
using Uno.Foundation.Logging;
using Uno.UI.Helpers.WinUI;
using Uno.UI.Dispatching;

namespace Uno.UI.Runtime.AppleUIKit;

/// <summary>
/// Per-XamlRoot accessibility adapter for Skia iOS/tvOS/macCatalyst.
/// Owns a stable registry of <see cref="UnoUIAccessibilityElement"/> objects hosted by the
/// Skia/Metal view's accessibility and automation element collections, and pulls all
/// accessibility property values live from the resolved automation peer on native demand.
/// </summary>
internal sealed class AppleUIKitAccessibility : SkiaAccessibilityBase
{
	private const int MaxRecordedEventCount = 256;

	// Stored so GetAllElementsForRoot can reject queries for a different window.
	private readonly XamlRoot _xamlRoot;
	private readonly WeakReference<RootViewController> _controllerRef;
	private readonly WeakReference<AppleUIKitAccessibility> _selfRef;

	// Native IDs identify peer occurrences, never reusable visual containers.
	private readonly Dictionary<nint, UnoUIAccessibilityElement> _nodeElements = new();
	private readonly Dictionary<nint, PeerBinding> _nodePeers = new();
	private readonly ConditionalWeakTable<AutomationPeer, NodeIdentity> _peerToNodeId = new();
	private readonly ConditionalWeakTable<UIElement, PeerOccurrenceNodeIdentity> _peerOccurrenceToNodeId = new();
	private readonly ConditionalWeakTable<AutomationPeer, List<nint>> _nodeIdsByProviderPeer = new();
	private readonly Dictionary<nint, nint> _nodeIdByHandle = new();
	private readonly Dictionary<nint, List<nint>> _nodeIdsByHandle = new();
	private nint _nextNodeId;
	private UIAccessibilityElement[] _currentAccessibilityElements = Array.Empty<UIAccessibilityElement>();
	private static readonly NSString _accessibilityElementsKey = new("accessibilityElements");
	private static readonly NSString _automationElementsKey = new("automationElements");

	private sealed class NodeIdentity
	{
		internal nint Value { get; init; }
	}

	private sealed class PeerOccurrenceNodeIdentity
	{
		internal PeerOccurrenceNodeIdentity(
			AutomationPeer peer,
			AutomationPeer providerPeer,
			nint value)
		{
			Peer = new(peer);
			ProviderPeer = new(providerPeer);
			Value = value;
		}

		internal WeakReference<AutomationPeer> Peer { get; }

		internal WeakReference<AutomationPeer> ProviderPeer { get; }

		internal nint Value { get; }

		internal bool Matches(AccessibilityPeerNode node)
			=> Peer.TryGetTarget(out var peer) &&
				ReferenceEquals(peer, node.Peer) &&
				ProviderPeer.TryGetTarget(out var providerPeer) &&
				ReferenceEquals(providerPeer, node.ProviderPeer);
	}

	private sealed class PeerBinding
	{
		internal PeerBinding(AccessibilityPeerNode node)
		{
			Peer = new(node.Peer);
			ProviderPeer = new(node.ProviderPeer);
			Owner = node.Owner is { } owner ? new(owner) : null;
		}

		internal WeakReference<AutomationPeer> Peer { get; }
		internal WeakReference<AutomationPeer> ProviderPeer { get; }
		internal WeakReference<UIElement>? Owner { get; }

		internal bool Matches(AccessibilityPeerNode node)
			=> Peer.TryGetTarget(out var peer) && ReferenceEquals(peer, node.Peer) &&
				ProviderPeer.TryGetTarget(out var provider) && ReferenceEquals(provider, node.ProviderPeer) &&
				(Owner is null
					? node.Owner is null
					: Owner.TryGetTarget(out var owner) && ReferenceEquals(owner, node.Owner));
	}

	// Set once a client (VoiceOver, Switch Control, XCTest, a test hook) asks for the elements, or VoiceOver or
	// Switch Control is running: until then the tree is neither built nor kept in sync. Reset when VoiceOver and
	// Switch Control both stop; the next query enables it again.
	private bool _clientRequestedTree;
	private NSObject? _voiceOverStatusObserver;
	private NSObject? _switchControlStatusObserver;

	private bool _rebuildPending;
	private bool _isRebuildingTree;
	private int _rebuildGeneration;
	private bool _initialBuildDone;
	private bool _forceStructureNotification;
	private bool _screenChangeRequested;
	private nint _screenChangeTargetHandle;
	private List<nint> _lastOrderedHandles = new();
	private List<nint> _nextOrderedHandles = new();
	private readonly HashSet<nint> _pendingInvalidationHandles = new();
	private bool _invalidationFlushScheduled;
	private readonly List<AccessibilityNativeEventRecord> _recordedEvents = new();
	private bool _recordEvents;

	// Tracks ALL subscribed scroll sources in the current visual tree, including
	// Raw/peerless containers that are not promoted accessibility owners.
	private readonly Dictionary<nint, WeakReference<UIElement>> _allScrollSources = new();

	// Focus synchronization state
	// Guards against XAML -> native -> XAML and native -> XAML -> native loops.

	// Handle last set via SetNativeFocus (XAML -> native). Cleared when VoiceOver
	// confirms focus by firing accessibilityElementDidBecomeFocused.
	private nint _pendingNativeFocusHandle;

	// True while the native -> XAML handoff is in progress (setting XAML focus from
	// accessibilityElementDidBecomeFocused). Prevents SetNativeFocus from re-posting.
	private bool _settingXamlFocus;

	// The last handle whose native element received or was requested for focus.
	// Exposed via IOSFocusedNativeNodeAccessor.
	private nint _lastNativeFocusedHandle;

	// Modal state
	// Handle of the modal peer owner element while a modal is active.
	private nint _activeModalHandle;
	private WeakReference<UIElement>? _modalScopeOwner;
	private volatile bool _modalScopeDirty = true;

	private readonly List<(nint ModalHandle, nint PreviousFocusHandle)> _modalFocusStack = new();

	private sealed class AdapterRegistration
	{
		internal AdapterRegistration(AppleUIKitAccessibility adapter)
			=> Adapter = new WeakReference<AppleUIKitAccessibility>(adapter);

		internal WeakReference<AppleUIKitAccessibility> Adapter { get; }
	}

	private static readonly ConditionalWeakTable<XamlRoot, AdapterRegistration> _adapterRegistry = new();

	private static readonly object _registryLock = new();

	private static volatile bool _staticDispatchersInstalled;

	/// <summary>
	/// Installs process-stable static dispatchers on the global IOS* hooks once.
	/// Each dispatcher resolves the target adapter from the registry and delegates.
	/// Safe to call from every constructor; subsequent calls are no-ops.
	/// </summary>
	private static void EnsureStaticDispatchers()
	{
		if (_staticDispatchersInstalled)
		{
			return;
		}

		lock (_registryLock)
		{
			if (_staticDispatchersInstalled)
			{
				return;
			}

			AccessibilityPeerHelper.IOSAccessibilityElementAccessor =
				element => FindClientAdapterForElement(element)?.GetElementForOwner(element);

			AccessibilityPeerHelper.IOSAccessibilityElementCountAccessor =
				root => FindClientAdapterForRoot(root)?._nodeElements.Count ?? 0;

			AccessibilityPeerHelper.IOSAllElementsForRootAccessor =
				root => FindClientAdapterForRoot(root)?.GetAllElementsForRoot(root);

			AccessibilityPeerHelper.IOSAutomationElementsCountAccessor =
				root => FindClientAdapterForRoot(root)?.GetAutomationElementsCountForRoot(root) ?? 0;

			AccessibilityPeerHelper.IOSAutomationElementsForRootAccessor =
				root => FindClientAdapterForRoot(root)?.GetAutomationElementsForRoot(root);

			AccessibilityPeerHelper.IOSAccessibilityNodeSnapshotAccessor =
				element => FindClientAdapterForElement(element)?.GetSnapshotForOwner(element);

			AccessibilityPeerHelper.IOSAllNodeSnapshotsForRootAccessor =
				root => FindClientAdapterForRoot(root)?.GetAllSnapshotsForRoot(root);

			AccessibilityPeerHelper.IOSAccessibilityCustomContentValuesAccessor =
				element => FindClientAdapterForElement(element)?.GetCustomContentValuesForOwner(element);

			AccessibilityPeerHelper.IOSAccessibilityHitTestAccessor =
				(root, x, y) => FindClientAdapterForRoot(root)?.HitTestSnapshotForRoot(root, x, y);

			AccessibilityPeerHelper.IOSAccessibilityElementDidBecomeFocusedAction =
				element =>
				{
					if (FindClientAdapterForElement(element)?.GetElementForOwner(element) is UnoUIAccessibilityElement native)
					{
						native.AccessibilityElementDidBecomeFocused();
					}
				};

			AccessibilityPeerHelper.IOSAccessibilityElementRespondsToSelectorAccessor =
				(element, selector) =>
					FindClientAdapterForElement(element)?.GetElementForOwner(element) is NSObject native &&
					native.RespondsToSelector(new ObjCRuntime.Selector(selector));

			AccessibilityPeerHelper.IOSAccessibilityActionAccessor =
				(element, request) =>
					FindClientAdapterForElement(element)?.ExecuteAction(element, request) ?? false;

			AccessibilityPeerHelper.IOSAccessibilityFocusAccessor =
				element => FindClientAdapterForElement(element)?.RequestNativeFocus(element) ?? false;

			AccessibilityPeerHelper.IOSFocusedNativeNodeAccessor =
				root => FindClientAdapterForRoot(root)?.GetFocusedNativeNode(root);

			AccessibilityPeerHelper.IOSAccessibilityEventsAccessor =
				root => FindClientAdapterForRoot(root)?.GetEventsForRoot(root);

			AccessibilityPeerHelper.IOSClearAccessibilityEventsAction =
				root => FindClientAdapterForRoot(root)?.ClearEventsForRoot(root);

			// Not a client: looking the adapter up must not enable the tree it is about to release.
			AccessibilityPeerHelper.IOSDisableAccessibilityAction =
				root => FindAdapterForRoot(root)?.DisableAccessibility();

			AccessibilityPeerHelper.IOSIsAccessibilityEnabledAccessor =
				root => FindAdapterForRoot(root)?.IsAccessibilityEnabled is true;

			AccessibilityPeerHelper.IOSAccessibilityRebuildGenerationAccessor =
				root => FindClientAdapterForRoot(root)?._rebuildGeneration ?? 0;

			_staticDispatchersInstalled = true;
		}
	}

	private static void RegisterAdapter(XamlRoot root, AppleUIKitAccessibility adapter)
	{
		lock (_registryLock)
		{
			_adapterRegistry.Remove(root);
			_adapterRegistry.Add(root, new AdapterRegistration(adapter));
		}
	}

	private static void UnregisterAdapter(XamlRoot root, AppleUIKitAccessibility adapter)
	{
		lock (_registryLock)
		{
			if (_adapterRegistry.TryGetValue(root, out var registration) &&
				registration.Adapter.TryGetTarget(out var existing) &&
				ReferenceEquals(existing, adapter))
			{
				_adapterRegistry.Remove(root);
			}
		}
	}

	/// <summary>Resolves the live adapter for <paramref name="root"/>, or null.</summary>
	private static AppleUIKitAccessibility? FindAdapterForRoot(XamlRoot? root)
	{
		if (root is null)
		{
			return null;
		}

		if (_adapterRegistry.TryGetValue(root, out var registration) &&
			registration.Adapter.TryGetTarget(out var adapter) &&
			!adapter.IsDisposed)
		{
			return adapter;
		}

		return null;
	}

	// Test hooks read the tree the way a client does, so they enable it like one.
	private static AppleUIKitAccessibility? FindClientAdapterForRoot(XamlRoot? root)
	{
		var adapter = FindAdapterForRoot(root);
		adapter?.EnsureTreeRequested();
		return adapter;
	}

	private static AppleUIKitAccessibility? FindClientAdapterForElement(UIElement? element)
		=> FindClientAdapterForRoot(element?.XamlRoot);

	internal AppleUIKitAccessibility(XamlRoot xamlRoot, RootViewController viewController)
	{
		_xamlRoot = xamlRoot;
		_controllerRef = new WeakReference<RootViewController>(viewController);
		_selfRef = new WeakReference<AppleUIKitAccessibility>(this);

		// Install process-stable static dispatchers on the first created root, then
		// register this adapter so dispatchers can route queries to the right instance.
		EnsureStaticDispatchers();
		RegisterAdapter(_xamlRoot, this);
		Trace("Configured AppleUIKit accessibility adapter.");

		_voiceOverStatusObserver = UIApplication.Notifications.ObserveVoiceOverStatusDidChange(OnAssistiveTechnologyStatusChanged);
		_switchControlStatusObserver = UIApplication.Notifications.ObserveSwitchControlStatusDidChange(OnAssistiveTechnologyStatusChanged);
		if (IsAssistiveTechnologyRunning)
		{
			_clientRequestedTree = true;
			AccessibilityRouter.EnsureTreeNotifications();
			ScheduleRebuild();
		}
	}

	// IAccessibilityOwner

	public override bool IsAccessibilityEnabled => !IsDisposed && _clientRequestedTree;

	protected override bool IsAutomationListenerActive
		=> IsAccessibilityEnabled && (_recordEvents || IsAssistiveTechnologyRunning);

	protected override bool ShouldInvalidateOnScroll
		=> IsAccessibilityEnabled && IsAssistiveTechnologyRunning;

	protected override bool PushesTextValue => false;

	private static bool IsAssistiveTechnologyRunning
		=> UIAccessibility.IsVoiceOverRunning || UIAccessibility.IsSwitchControlRunning;

	// Resolving the modal scope walks the whole peer tree, which only a client should cause.
	protected override bool IsBlockedByActiveModal(UIElement element)
	{
		if (!IsAccessibilityEnabled)
		{
			return false;
		}

		var modalOwner = GetCurrentModalScopeOwner();
		return modalOwner is not null && !IsWithinModalScope(element, modalOwner);
	}

	// Builds the tree ahead of the screen reader's first query, and stops keeping it in sync once none is left.
	private void OnAssistiveTechnologyStatusChanged(object? sender, NSNotificationEventArgs? e)
	{
		if (IsAssistiveTechnologyRunning)
		{
			EnsureTreeRequested();
		}
		else
		{
			ReleaseTreeRequest();
		}
	}

	// Mirrors Android's OnAccessibilityServiceStateChanged. Clients iOS doesn't report (Voice Control, Full Keyboard
	// Access, XCTest) re-enable the tree on their next query; an event-recording test hook keeps it enabled.
	private void ReleaseTreeRequest()
	{
		if (!_clientRequestedTree || IsDisposed || _recordEvents)
		{
			return;
		}

		_clientRequestedTree = false;
		_rebuildPending = false;
		Trace("No accessibility client left; stopped tracking the tree.");

		// Nothing keeps these in sync while disabled: scroll subscriptions would keep firing for nothing, and cached
		// custom content/actions could go stale before the next query rebuilds the tree.
		UnsubscribeAllScrollSources();
		_allScrollSources.Clear();
		_pendingInvalidationHandles.Clear();
		foreach (var element in _nodeElements.Values)
		{
			element.InvalidateCachedAccessibilityData();
		}

		_modalScopeDirty = true;
	}

	/// <summary>
	/// Undoes what accessibility clients and test hooks latched on: stops recording events and, unless VoiceOver or
	/// Switch Control is running, stops tracking the tree. The next client query enables it again.
	/// </summary>
	private void DisableAccessibility()
	{
		_recordEvents = false;
		_recordedEvents.Clear();
		Trace("Accessibility disabled by request.");

		if (!IsAssistiveTechnologyRunning)
		{
			ReleaseTreeRequest();
		}
	}

	/// <summary>
	/// Called before answering a client's query. The first one builds the tree synchronously, so it already sees the
	/// elements.
	/// </summary>
	internal void EnsureTreeRequested()
	{
		if (_clientRequestedTree || IsDisposed)
		{
			return;
		}

		_clientRequestedTree = true;
		Trace("An accessibility client requested the tree.");
		AccessibilityRouter.EnsureTreeNotifications();
		ScheduleRebuild();
		RebuildTree();
	}

	/// <summary>The elements the render view reports to VoiceOver, Switch Control and XCTest.</summary>
	internal UIAccessibilityElement[] GetAccessibilityElementsForClient()
	{
		EnsureTreeRequested();
		return _currentAccessibilityElements;
	}

	private void Trace(string message)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"[A11y] {message}");
		}
	}

	private void RecordEvent(
		AccessibilityNativeEventKind kind,
		string? name = null,
		string? text = null)
	{
		if (!_recordEvents)
		{
			return;
		}

		if (_recordedEvents.Count >= MaxRecordedEventCount)
		{
			_recordedEvents.RemoveAt(0);
		}

		var record = new AccessibilityNativeEventRecord(kind, name, text);
		_recordedEvents.Add(record);
		Trace($"Recorded native event {record.Kind}.");
	}

	// Narrow test access

	private object? GetElementForOwner(UIElement element)
	{
		if (IsBlockedByActiveModal(element))
		{
			return null;
		}

		var nativeElement = FindNodeForOwnerHandle(element.Visual.Handle);
		return nativeElement is not null && ResolvePeer(nativeElement.NodeId) is not null
			? nativeElement
			: null;
	}

	/// <summary>
	/// Invokes the real native focus-notification path for the given element.
	/// Posts UIAccessibilityPostNotification.LayoutChanged targeting the stable element, which
	/// moves VoiceOver focus without the full-screen reset a ScreenChanged notification causes.
	/// Returns false if the element has no registered native node.
	/// Registered as <see cref="AccessibilityPeerHelper.IOSAccessibilityFocusAccessor"/>.
	/// </summary>
	private bool RequestNativeFocus(UIElement element)
	{
		if (IsBlockedByActiveModal(element))
		{
			return false;
		}

		if (GetElementForOwner(element) is not UnoUIAccessibilityElement el)
		{
			return false;
		}

		_pendingNativeFocusHandle = el.NodeId;
		_lastNativeFocusedHandle = el.NodeId;
		var captured = el;
		PostOnMain(() =>
			UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, captured));
		return true;
	}

	/// <summary>
	/// Returns the native UIAccessibilityElement (as object?) for the last focused node
	/// on the given XamlRoot, or null if none. Used by tests without UIKit references.
	/// Registered as <see cref="AccessibilityPeerHelper.IOSFocusedNativeNodeAccessor"/>.
	/// </summary>
	private object? GetFocusedNativeNode(XamlRoot xamlRoot)
	{
		if (!ReferenceEquals(xamlRoot, _xamlRoot))
		{
			return null;
		}

		if (_lastNativeFocusedHandle == 0 ||
			!_nodeElements.TryGetValue(_lastNativeFocusedHandle, out var el))
		{
			return null;
		}

		return el;
	}

	private object[]? GetAllElementsForRoot(XamlRoot xamlRoot)
	{
		// Reject queries for a different window's root.
		if (!ReferenceEquals(xamlRoot, _xamlRoot))
		{
			return null;
		}

		return _currentAccessibilityElements.Length > 0
			? _currentAccessibilityElements.Cast<object>().ToArray()
			: null;
	}

	private int GetAutomationElementsCountForRoot(XamlRoot xamlRoot)
		=> GetAutomationElementsForRoot(xamlRoot)?.Length ?? 0;

	private object[]? GetAutomationElementsForRoot(XamlRoot xamlRoot)
	{
		if (!ReferenceEquals(xamlRoot, _xamlRoot) ||
			!_controllerRef.TryGetTarget(out var controller) ||
			controller.RenderView is not { } metalView)
		{
			return null;
		}

		return metalView.ValueForKey(_automationElementsKey) is NSArray array
			? array.Cast<object>().ToArray()
			: null;
	}

	private AccessibilityNativeNodeSnapshot? GetSnapshotForOwner(UIElement element)
	{
		if (IsBlockedByActiveModal(element))
		{
			return null;
		}

		return GetElementForOwner(element) is UnoUIAccessibilityElement accessibilityElement
			? CreateSnapshot(accessibilityElement)
			: null;
	}

	private AccessibilityNativeNodeSnapshot[]? GetAllSnapshotsForRoot(XamlRoot xamlRoot)
	{
		if (!ReferenceEquals(xamlRoot, _xamlRoot))
		{
			return null;
		}

		return _currentAccessibilityElements
			.OfType<UnoUIAccessibilityElement>()
			.Select(CreateSnapshot)
			.ToArray();
	}

	private string[]? GetCustomContentValuesForOwner(UIElement owner)
		=> GetElementForOwner(owner) is UnoUIAccessibilityElement element
			? element.AccessibilityCustomContent?
				.Select(static content => content.Value)
				.ToArray()
			: null;

	private void SetAccessibilityElements(
		UIView metalView,
		IReadOnlyList<UIAccessibilityElement>? elements)
	{
		if (elements is not { Count: > 0 })
		{
			if (_currentAccessibilityElements.Length == 0)
			{
				return;
			}

			_currentAccessibilityElements = Array.Empty<UIAccessibilityElement>();
			using var emptyArray = NSArray.FromNSObjects(_currentAccessibilityElements);
			metalView.SetValueForKey(emptyArray, _accessibilityElementsKey);
			return;
		}

		if (_currentAccessibilityElements.Length == elements.Count)
		{
			var unchanged = true;
			for (var i = 0; i < elements.Count; i++)
			{
				if (!ReferenceEquals(_currentAccessibilityElements[i], elements[i]))
				{
					unchanged = false;
					break;
				}
			}

			if (unchanged)
			{
				return;
			}
		}

		_currentAccessibilityElements = elements.ToArray();
		using var array = NSArray.FromNSObjects(_currentAccessibilityElements);
		metalView.SetValueForKey(array, _accessibilityElementsKey);
	}

	// Initial build hook called from NativeWindowWrapper.ShowCore

	/// <summary>
	/// Schedules an accessibility tree build once the window's root content is loaded.
	/// Called from <see cref="NativeWindowWrapper.ShowCore"/> after the root
	/// FrameworkElement raises its <c>Loaded</c> event, ensuring the tree is built even
	/// when no child-add callbacks arrive (e.g., static content set before adapter creation).
	/// </summary>
	/// <remarks>No-op until a client has requested the tree.</remarks>
	internal void TriggerInitialBuild() => ScheduleRebuild();

	// Tree management

	protected override void OnChildAdded(UIElement parent, UIElement child, int? index)
		=> ScheduleRebuild();

	protected override void OnChildRemoved(UIElement parent, UIElement child)
		=> ScheduleRebuild();

	// Placeholder, read-only and spell-check changes on text editors raise no automation event.
	protected override void OnTextControlStateChanged(UIElement element)
		=> InvalidateElement(element.Visual.Handle);

	protected override void OnSizeOrOffsetChanged(Visual visual)
	{
		if (visual is ContainerVisual { Owner.Target: UIElement owner })
		{
			InvalidateElement(owner.Visual.Handle);
		}
	}

	private void ScheduleRebuild()
	{
		_modalScopeDirty = true;

		// Prevent scheduling after the adapter has been disposed, before any client asked for the tree,
		// or while a rebuild is already pending.
		if (_rebuildPending || IsDisposed || !_clientRequestedTree)
		{
			return;
		}

		_rebuildPending = true;
		Trace("Queued accessibility tree rebuild.");
		NativeDispatcher.Main.Enqueue(RebuildTree);
	}

	private void RebuildTree()
	{
		if (!_rebuildPending || _isRebuildingTree || IsDisposed)
		{
			return;
		}

		_rebuildPending = false;
		_isRebuildingTree = true;
		try
		{
			RebuildTreeCore();
			_rebuildGeneration++;
		}
		finally
		{
			_isRebuildingTree = false;
		}
	}

	private void RebuildTreeCore()
	{
		if (IsDisposed)
		{
			return;
		}

		if (!_controllerRef.TryGetTarget(out var controller))
		{
			return;
		}

		var metalView = controller.RenderView;
		if (metalView is null)
		{
			return;
		}

		var root = controller.RootElement;
		if (root is null)
		{
			var hadNodes = _lastOrderedHandles.Count > 0;

			// Clear stale state when root is removed; _allScrollSources is the authoritative
			// source for scroll subscriptions so we unsubscribe from it directly.
			foreach (var (_, weakEl) in _allScrollSources)
			{
				if (weakEl.TryGetTarget(out var scrollEl))
				{
					TryUnsubscribeScrollSource(scrollEl);
				}
			}

			_allScrollSources.Clear();
			_nodeElements.Clear();
			_nodePeers.Clear();
			_peerToNodeId.Clear();
			_peerOccurrenceToNodeId.Clear();
			_nodeIdsByProviderPeer.Clear();
			_nodeIdByHandle.Clear();
			_nodeIdsByHandle.Clear();
			_lastOrderedHandles.Clear();
			_nextOrderedHandles.Clear();
			_pendingInvalidationHandles.Clear();
			_forceStructureNotification = false;
			_screenChangeRequested = false;
			_screenChangeTargetHandle = 0;
			_activeModalHandle = 0;
			_modalScopeOwner = null;
			_modalScopeDirty = true;
			_modalFocusStack.Clear();
			_pendingNativeFocusHandle = 0;
			_lastNativeFocusedHandle = 0;
			metalView.IsAccessibilityElement = false;
			SetAccessibilityElements(metalView, null);
			if (hadNodes)
			{
				RecordEvent(AccessibilityNativeEventKind.StructureChanged);
				UIAccessibility.PostNotification(
					UIAccessibilityPostNotification.LayoutChanged,
					null);
			}
			return;
		}

		var forceStructureNotification = _forceStructureNotification;
		_forceStructureNotification = false;
		var screenChangeRequested = _screenChangeRequested;
		var screenChangeTargetHandle = _screenChangeTargetHandle;
		_screenChangeRequested = false;
		_screenChangeTargetHandle = 0;

		var compareOrder = _initialBuildDone;
		_initialBuildDone = true;

		var nodes = AccessibilityPeerHelper.GetPeerTree(root);
		Trace($"Rebuilding accessibility tree from {nodes.Count} peer node(s).");
		var newHandles = new HashSet<nint>(nodes.Count);
		var orderedElements = new List<UIAccessibilityElement>(nodes.Count);

		// Build handle-to-node-index mapping for modal-subtree filtering.
		var handleToNodeIndex = new Dictionary<nint, int>(nodes.Count);
		_nodeIdsByProviderPeer.Clear();
		_nodeIdByHandle.Clear();
		_nodeIdsByHandle.Clear();

		for (int i = 0; i < nodes.Count; i++)
		{
			var node = nodes[i];
			var owner = node.Owner;
			if (owner is null &&
				(node.Peer is ItemAutomationPeer || node.ProviderPeer is ItemAutomationPeer))
			{
				continue;
			}

			var handle = GetOrCreateNodeId(node);
			newHandles.Add(handle);
			handleToNodeIndex.TryAdd(handle, i);
			_nodeIdsByProviderPeer.GetValue(node.ProviderPeer, static _ => new()).Add(handle);

			var refreshCachedData = false;
			if (!_nodeElements.TryGetValue(handle, out var el))
			{
				el = new UnoUIAccessibilityElement(metalView, handle, _selfRef);
				_nodeElements[handle] = el;
				_nodePeers[handle] = new PeerBinding(node);
				refreshCachedData = true;
			}
			else if (!_nodePeers.TryGetValue(handle, out var binding) ||
				!binding.Matches(node))
			{
				_nodePeers[handle] = new PeerBinding(node);
				el.InvalidateCachedAccessibilityData();
				refreshCachedData = true;
			}

			if (owner is not null)
			{
				var ownerHandle = owner.Visual.Handle;
				if (!_nodeIdsByHandle.TryGetValue(ownerHandle, out var ownerIds))
				{
					_nodeIdsByHandle[ownerHandle] = ownerIds = new();
				}
				ownerIds.Add(handle);

				var canonicalPeer = owner.GetOrCreateAutomationPeer();
				if (!_nodeIdByHandle.ContainsKey(ownerHandle) ||
					ReferenceEquals(canonicalPeer?.ResolveProviderPeer(resolveEventsSource: true), node.ProviderPeer))
				{
					_nodeIdByHandle[ownerHandle] = handle;
				}
			}

			if (refreshCachedData)
			{
				el.RefreshCachedAccessibilityData();
			}
			orderedElements.Add(el);
		}

		// Remove stale nodes no longer in the promoted tree.
		var toRemove = new List<nint>();
		foreach (var handle in _nodeElements.Keys)
		{
			if (!newHandles.Contains(handle))
			{
				toRemove.Add(handle);
			}
		}

		foreach (var handle in toRemove)
		{
			_nodeElements[handle].InvalidateCachedAccessibilityData();
			_nodeElements.Remove(handle);
			_nodePeers.Remove(handle);
		}

		// If the tracked focus handle was removed from the registry, clear it.
		if (_lastNativeFocusedHandle != 0 && !_nodeElements.ContainsKey(_lastNativeFocusedHandle))
		{
			_lastNativeFocusedHandle = 0;
		}

		// Subscribe scroll sources for the full visual tree (including Raw/peerless containers)
		// and unsubscribe any that are no longer present.
		RefreshScrollSources(root);

		// The Metal view is a container, not an element itself.
		metalView.IsAccessibilityElement = false;

		// Detect add, remove, or reorder by comparing the ordered handle sequence.
		_nextOrderedHandles.Clear();
		foreach (var el in orderedElements)
		{
			_nextOrderedHandles.Add(((UnoUIAccessibilityElement)el).NodeId);
		}

		var structureChanged = forceStructureNotification ||
			(compareOrder &&
				!_nextOrderedHandles.SequenceEqual(_lastOrderedHandles));

		if (structureChanged)
		{
			RecordEvent(AccessibilityNativeEventKind.StructureChanged);
		}

		(_lastOrderedHandles, _nextOrderedHandles) = (_nextOrderedHandles, _lastOrderedHandles);

		// Apply modal filtering if an active modal is present in the tree.
		var modalOwner = FindActiveModalOwner(nodes, out int modalNodeIndex);
		var currentModalHandle = modalOwner?.Visual.Handle ?? 0;
		_modalScopeOwner = modalOwner is null ? null : new(modalOwner);
		_modalScopeDirty = false;
		var screenChangeHandled = false;

		if (currentModalHandle != 0)
		{
			var isNewModal = _activeModalHandle != currentModalHandle;
			nint transitionFocusHandle = 0;
			if (isNewModal)
			{
				if (FindNodeForOwnerHandle(_activeModalHandle) is { } previousModalElement)
				{
					previousModalElement.IsModalContainer = false;
				}

				var existingIndex = _modalFocusStack.FindLastIndex(
					entry => entry.ModalHandle == currentModalHandle);
				if (existingIndex >= 0)
				{
					for (var index = _modalFocusStack.Count - 1; index > existingIndex; index--)
					{
						transitionFocusHandle = _modalFocusStack[index].PreviousFocusHandle;
						_modalFocusStack.RemoveAt(index);
					}
				}
				else
				{
					while (_modalFocusStack.Count > 0 &&
						!_nodeIdByHandle.ContainsKey(_modalFocusStack[^1].ModalHandle))
					{
						_modalFocusStack.RemoveAt(_modalFocusStack.Count - 1);
					}

					_modalFocusStack.Add((currentModalHandle, _lastNativeFocusedHandle));
				}

				_activeModalHandle = currentModalHandle;
			}

			// Filter to only the modal's peer subtree.
			var modalElements = FilterToModalSubtree(
				nodes, modalOwner!, modalNodeIndex, orderedElements, handleToNodeIndex);

			// Mark the modal owner element so VoiceOver excludes background peers.
			if (FindNodeForOwnerHandle(currentModalHandle) is { } modalEl)
			{
				modalEl.IsModalContainer = true;
			}

			SetAccessibilityElements(metalView, modalElements);

			if (isNewModal && modalElements.Count > 0)
			{
				var target = transitionFocusHandle != 0 &&
					_nodeElements.TryGetValue(transitionFocusHandle, out var transitionFocusElement)
						? transitionFocusElement
						: modalElements[0];
				PostOnMain(() =>
					UIAccessibility.PostNotification(
						UIAccessibilityPostNotification.ScreenChanged, target));
				screenChangeHandled = true;
			}
			else if (!isNewModal && structureChanged)
			{
				PostOnMain(() =>
				{
					if (!IsDisposed)
					{
						// null: structure updated within active modal; do not move focus.
						UIAccessibility.PostNotification(
							UIAccessibilityPostNotification.LayoutChanged, null);
					}
				});
			}
		}
		else if (_activeModalHandle != 0)
		{
			// The modal just closed; clear modal state and restore the full element list.
			if (FindNodeForOwnerHandle(_activeModalHandle) is { } prevModalEl)
			{
				prevModalEl.IsModalContainer = false;
			}

			_activeModalHandle = 0;
			SetAccessibilityElements(metalView, orderedElements);

			var restoreHandle = _modalFocusStack.Count > 0
				? _modalFocusStack[0].PreviousFocusHandle
				: 0;
			_modalFocusStack.Clear();

			if (restoreHandle != 0 && _nodeElements.TryGetValue(restoreHandle, out var restoreEl))
			{
				var captured = restoreEl;
				PostOnMain(() =>
					UIAccessibility.PostNotification(
						UIAccessibilityPostNotification.ScreenChanged, captured));
				screenChangeHandled = true;
			}
			else if (orderedElements.Count > 0)
			{
				var firstEl = orderedElements[0];
				PostOnMain(() =>
					UIAccessibility.PostNotification(
						UIAccessibilityPostNotification.ScreenChanged, firstEl));
				screenChangeHandled = true;
			}

			ResetAnnouncementTracking();
		}
		else
		{
			// Normal path with no active modal.
			SetAccessibilityElements(metalView, orderedElements);

			if (structureChanged)
			{
				PostOnMain(() =>
				{
					if (!IsDisposed)
					{
						// null: structure updated; do not move VoiceOver focus.
						UIAccessibility.PostNotification(
							UIAccessibilityPostNotification.LayoutChanged, null);
					}
				});
			}
		}

		if (screenChangeRequested && !screenChangeHandled)
		{
			UIAccessibilityElement? target = null;
			if (screenChangeTargetHandle != 0 &&
				FindNodeForOwnerHandle(screenChangeTargetHandle) is { } requestedTarget)
			{
				target = requestedTarget;
			}

			if (target is null &&
				_lastNativeFocusedHandle != 0 &&
				_nodeElements.TryGetValue(_lastNativeFocusedHandle, out var focusedTarget))
			{
				target = focusedTarget;
			}

			target ??= orderedElements.FirstOrDefault();
			PostOnMain(() =>
			{
				if (!IsDisposed)
				{
					UIAccessibility.PostNotification(
						UIAccessibilityPostNotification.ScreenChanged,
						target);
				}
			});
		}
	}

	// Modal helpers

	/// <summary>
	/// Finds the active modal container: the last node in tree order that is a dialog or exposes a modal
	/// Window pattern. Plain non-dismiss popups (e.g. caret grippers) expose no Window pattern, so they stay non-modal.
	/// </summary>
	private UIElement? FindActiveModalOwner(
		IReadOnlyList<AccessibilityPeerNode> nodes,
		out int modalNodeIndex)
	{
		UIElement? modalOwner = null;
		modalNodeIndex = -1;

		for (int i = 0; i < nodes.Count; i++)
		{
			var peer = nodes[i].ProviderPeer;
			if (nodes[i].Owner is not { } owner)
			{
				continue;
			}

			if (peer.IsDialog())
			{
				modalOwner = owner;
				modalNodeIndex = i;
				continue;
			}

			try
			{
				var wp = peer.GetPattern(PatternInterface.Window) as IWindowProvider;
				if (wp?.IsModal is true)
				{
					modalOwner = owner;
					modalNodeIndex = i;
				}
			}
			catch (ElementNotAvailableException exception)
			{
				Trace($"Ignored unavailable modal peer: {exception.Message}");
			}
			catch (AutomationPeerUnavailableException exception)
			{
				Trace($"Ignored unavailable modal peer: {exception.Message}");
			}
			catch (ElementNotEnabledException exception)
			{
				Trace($"Ignored disabled modal peer: {exception.Message}");
			}
		}

		return modalOwner;
	}

	private UIElement? GetCurrentModalScopeOwner()
	{
		if (!_modalScopeDirty)
		{
			return _modalScopeOwner?.TryGetTarget(out var cachedOwner) is true
				? cachedOwner
				: null;
		}

		var root = _xamlRoot.Content as UIElement ?? _xamlRoot.VisualTree.RootElement;
		var modalOwner = root is null
			? null
			: FindActiveModalOwner(AccessibilityPeerHelper.GetPeerTree(root), out _);
		_modalScopeOwner = modalOwner is null ? null : new(modalOwner);
		_modalScopeDirty = false;
		return modalOwner;
	}

	private static bool IsWithinModalScope(UIElement element, UIElement modalOwner)
		=> AccessibilityPeerHelper.IsWithinModalScope(element, modalOwner);

	/// <summary>
	/// Returns the subset of <paramref name="allElements"/> whose peer nodes are the modal
	/// peer itself or one of its logical, popup-content, or peer-tree descendants.
	/// </summary>
	private static List<UIAccessibilityElement> FilterToModalSubtree(
		IReadOnlyList<AccessibilityPeerNode> nodes,
		UIElement modalOwner,
		int modalNodeIndex,
		List<UIAccessibilityElement> allElements,
		Dictionary<nint, int> handleToNodeIndex)
	{
		var modalIndices = new HashSet<int>();
		for (int i = 0; i < nodes.Count; i++)
		{
			if (i == modalNodeIndex ||
				(nodes[i].Owner is { } owner && IsWithinModalScope(owner, modalOwner)) ||
				(nodes[i].ParentIndex is { } parentIndex && modalIndices.Contains(parentIndex)))
			{
				modalIndices.Add(i);
			}
		}

		var result = new List<UIAccessibilityElement>(allElements.Count);
		foreach (var el in allElements)
		{
			var nodeId = ((UnoUIAccessibilityElement)el).NodeId;
			if (handleToNodeIndex.TryGetValue(nodeId, out var nodeIdx) &&
				modalIndices.Contains(nodeIdx))
			{
				result.Add(el);
			}
		}

		return result;
	}

	// Pull property methods called by UnoUIAccessibilityElement

	internal string? GetLabel(nint handle)
	{
		var peer = ResolvePeer(handle);
		return peer is null ? null : ResolveLabel(peer);
	}

	internal string? GetHint(nint handle)
	{
		var peer = ResolvePeer(handle);
		if (peer is null)
		{
			return null;
		}

		List<string>? parts = null;
		var fullDescription = peer.GetFullDescription();
		if (!string.IsNullOrEmpty(fullDescription))
		{
			(parts ??= new()).Add(fullDescription);
		}
		else if (peer.GetHelpText() is { Length: > 0 } helpText)
		{
			(parts ??= new()).Add(helpText);
		}

		if (GetOwner(handle) is { } owner)
		{
			if (owner.GetValue(AutomationProperties.DescribedByProperty) is
				IEnumerable<DependencyObject> describedBy)
			{
				foreach (var candidate in describedBy)
				{
					if (candidate is not UIElement descriptionElement)
					{
						continue;
					}

					var description = ReferenceEquals(descriptionElement.XamlRoot, _xamlRoot) &&
						GetElementForOwner(descriptionElement) is not null &&
						descriptionElement.GetOrCreateAutomationPeer() is { } descriptionPeer
						? ResolveLabel(descriptionPeer)
						: null;
					if (!string.IsNullOrEmpty(description) &&
						(parts is null || !parts.Contains(description)))
					{
						(parts ??= new()).Add(description);
					}
				}
			}
		}

		return parts is { Count: > 0 } ? string.Join(". ", parts) : null;
	}

	internal string? GetValue(nint handle)
	{
		var peer = ResolvePeer(handle);
		if (peer is null)
		{
			return null;
		}

		if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle)
		{
			return toggle.ToggleState switch
			{
				ToggleState.On => "1",
				ToggleState.Off => "0",
				_ => "mixed",
			};
		}

		if (peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider range)
		{
			return range.Value.ToString(CultureInfo.CurrentCulture);
		}

		if (peer.GetPattern(PatternInterface.Value) is IValueProvider value)
		{
			// Never expose password text across the accessibility boundary.
			return peer.IsPassword() ? null : value.Value;
		}

		// Editors without a Value pattern (RichEditBox) expose their content through the Text pattern.
		if (peer.GetAutomationControlType() == AutomationControlType.Edit &&
			AccessibilityPeerHelper.TryGetText(peer, out var editText, out _))
		{
			return peer.IsPassword() ? null : editText;
		}

		// Selection is reported by the Selected trait; VoiceOver would speak a "0"/"1" value as a number.
		return peer.GetItemStatus() is { Length: > 0 } itemStatus
			? itemStatus
			: null;
	}

	internal UIAccessibilityTrait GetTraits(nint handle)
	{
		var peer = ResolvePeer(handle);
		if (peer is null)
		{
			return UIAccessibilityTrait.None;
		}

		var isSelected = peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selection &&
			IsSelected(handle, peer, selection);
		return BuildTraits(peer, isSelected);
	}

	private bool IsSelected(
		nint handle,
		AutomationPeer peer,
		ISelectionItemProvider selection)
		=> peer.IsEnabled()
			? selection.IsSelected
			: GetOwner(handle) is SelectorItem { IsSelected: true };

	internal string? GetIdentifier(nint handle)
	{
		var id = ResolvePeer(handle)?.GetAutomationId();
		return string.IsNullOrEmpty(id) ? null : id;
	}

	internal CGRect GetFrameInContainerSpace(nint handle)
	{
		var peer = ResolvePeer(handle);
		if (peer is null)
		{
			return CGRect.Empty;
		}

		try
		{
			var owner = GetOwner(handle);
			// The peer's rectangle is clipped to what's visible, as in WinUI. Content scrolled out of view keeps its real
			// frame (below) instead of an empty one that VoiceOver would skip, so swiping can move onto it.
			if (AccessibilityPeerHelper.GetBoundingRectangle(peer, owner) is { Width: > 0, Height: > 0 } peerBounds &&
				HasFiniteBounds(peerBounds))
			{
				return new CGRect(
					peerBounds.X,
					peerBounds.Y,
					peerBounds.Width,
					peerBounds.Height);
			}

			if (owner is not { } element)
			{
				return CGRect.Empty;
			}

			var transform = element.TransformToVisual(null);
			var bounds = transform.TransformBounds(
				new Windows.Foundation.Rect(
					0,
					0,
					element.Visual.Size.X,
					element.Visual.Size.Y));
			return new CGRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
		}
		catch (InvalidOperationException ex)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"[A11y] GetFrameInContainerSpace failed: {ex.Message}");
			}

			return CGRect.Empty;
		}
	}

	private static bool HasFiniteBounds(Windows.Foundation.Rect bounds)
		=> double.IsFinite(bounds.X)
			&& double.IsFinite(bounds.Y)
			&& double.IsFinite(bounds.Width)
			&& double.IsFinite(bounds.Height);

	/// <summary>
	/// Resolves VoiceOver touch exploration from the visual tree, as Android's GetVirtualViewAt does. UIKit's default
	/// returns the first element whose frame contains the point, i.e. a list rather than its row, or content under an overlay.
	/// </summary>
	internal NSObject? HitTest(CGPoint point)
	{
		if (IsDisposed)
		{
			return null;
		}

		EnsureTreeRequested();

		if (_rebuildPending && !_isRebuildingTree)
		{
			RebuildTree();
		}

		var exposedIds = new HashSet<nint>();
		foreach (var element in _currentAccessibilityElements)
		{
			if (element is UnoUIAccessibilityElement { NodeId: var nodeId })
			{
				exposedIds.Add(nodeId);
			}
		}

		var (hitElement, _) = Microsoft.UI.Xaml.Media.VisualTreeHelper.HitTest(
			new Windows.Foundation.Point(point.X, point.Y),
			_xamlRoot.VisualTree.RootElement);
		for (var current = hitElement; current is not null; current = current.GetUIElementAdjustedParentInternal())
		{
			var handle = current.Visual.Handle;
			if (_nodeIdByHandle.TryGetValue(handle, out var primaryId) && exposedIds.Contains(primaryId))
			{
				return _nodeElements[primaryId];
			}

			if (!_nodeIdsByHandle.TryGetValue(handle, out var ids))
			{
				continue;
			}

			for (var i = ids.Count - 1; i >= 0; i--)
			{
				if (exposedIds.Contains(ids[i]) && FrameContains(ids[i], point))
				{
					return _nodeElements[ids[i]];
				}
			}
		}

		// Peer-only and secondary nodes have no element of their own for the visual hit-test to reach.
		for (var i = _currentAccessibilityElements.Length - 1; i >= 0; i--)
		{
			if (_currentAccessibilityElements[i] is UnoUIAccessibilityElement element &&
				(GetOwner(element.NodeId) is not { } owner ||
					!_nodeIdByHandle.TryGetValue(owner.Visual.Handle, out var ownerPrimaryId) ||
					ownerPrimaryId != element.NodeId) &&
				FrameContains(element.NodeId, point))
			{
				return element;
			}
		}

		return null;
	}

	private bool FrameContains(nint nodeId, CGPoint point)
		=> GetFrameInContainerSpace(nodeId) is { IsEmpty: false } frame && frame.Contains(point);

	// Goes through Objective-C, as VoiceOver does, so it also covers the render view's accessibilityHitTest export.
	private AccessibilityNativeNodeSnapshot? HitTestSnapshotForRoot(XamlRoot xamlRoot, double x, double y)
		=> ReferenceEquals(xamlRoot, _xamlRoot) &&
			_controllerRef.TryGetTarget(out var controller) &&
			controller.RenderView is { } renderView &&
			renderView.AccessibilityHitTest(new CGPoint(x, y), null) is UnoUIAccessibilityElement element
				? CreateSnapshot(element)
				: null;

	internal bool Activate(nint handle)
		=> WithOccurrence(handle, () =>
		{
			var peer = ResolvePeer(handle);
			if (peer is null)
			{
				return false;
			}

			// Invoke wins, as in InvokeAutomationPeer: ItemClick list items support selection too.
			return AccessibilityPeerHelper.TryInvoke(peer)
				|| (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider
					? AccessibilityPeerHelper.TryToggleSelection(peer)
					: AccessibilityPeerHelper.TryInvokeDefaultAction(peer));
		});

	// A repeated item's occurrences share one item peer, so act on the occurrence this element represents.
	private T WithOccurrence<T>(nint handle, Func<T> action)
		=> _nodePeers.TryGetValue(handle, out var binding) &&
			binding.Peer.TryGetTarget(out var nodePeer) &&
			nodePeer is ItemAutomationPeer itemPeer &&
			GetOwner(handle) is { } occurrence
				? itemPeer.WithOccurrenceContainer(occurrence, action)
				: action();

	internal bool Increment(nint handle)
	{
		var peer = ResolvePeer(handle);
		return peer is not null && AccessibilityPeerHelper.TryIncrement(peer);
	}

	internal bool Decrement(nint handle)
	{
		var peer = ResolvePeer(handle);
		return peer is not null && AccessibilityPeerHelper.TryDecrement(peer);
	}

	internal bool Scroll(nint handle, UIAccessibilityScrollDirection direction)
	{
		if (ResolvePeer(handle) is null)
		{
			return false;
		}

		foreach (var peer in GetScrollAncestors(handle))
		{
			if (!TryGetLiveOwner(peer, out _) ||
				AccessibilityPeerHelper.ResolveProviderPeer(peer).GetPattern(PatternInterface.Scroll) is not IScrollProvider provider)
			{
				continue;
			}

			if (TryScroll(peer, provider, direction))
			{
				return true;
			}
		}

		return false;
	}

	private IEnumerable<AutomationPeer> GetScrollAncestors(nint nodeId)
	{
		if (!_nodePeers.TryGetValue(nodeId, out var binding) ||
			!binding.Peer.TryGetTarget(out var peer))
		{
			yield break;
		}

		var visited = new HashSet<AutomationPeer>(ReferenceEqualityComparer.Instance);
		AutomationPeer? current = peer;
		while (current is not null && visited.Add(current))
		{
			yield return current;
			current = current.GetParent();
		}

		if (!TryGetLiveOwner(peer, out var owner))
		{
			yield break;
		}

		var visitedOwners = new HashSet<UIElement>(ReferenceEqualityComparer.Instance);
		while (owner is not null && visitedOwners.Add(owner))
		{
			if (!IsLiveOwner(owner))
			{
				yield break;
			}

			if (owner.GetOrCreateAutomationPeer() is { } ownerPeer && visited.Add(ownerPeer))
			{
				yield return ownerPeer;
			}

			owner = owner.GetUIElementAdjustedParentInternal();
		}
	}

	private bool TryScroll(
		AutomationPeer peer,
		IScrollProvider provider,
		UIAccessibilityScrollDirection direction)
	{
		var forward = direction is
			UIAccessibilityScrollDirection.Right or
			UIAccessibilityScrollDirection.Down or
			UIAccessibilityScrollDirection.Next;

		bool scrolled;
		bool horizontal;
		if (direction is UIAccessibilityScrollDirection.Right or UIAccessibilityScrollDirection.Left)
		{
			horizontal = true;
			scrolled = provider.HorizontallyScrollable &&
				TryScrollByPage(
					peer,
					provider.HorizontalScrollPercent,
					provider.HorizontalViewSize,
					forward,
					horizontal: true);
		}
		else if (provider.VerticallyScrollable)
		{
			horizontal = false;
			scrolled = TryScrollByPage(
				peer,
				provider.VerticalScrollPercent,
				provider.VerticalViewSize,
				forward,
				horizontal: false);
		}
		else
		{
			horizontal = true;
			scrolled = provider.HorizontallyScrollable &&
				TryScrollByPage(
					peer,
					provider.HorizontalScrollPercent,
					provider.HorizontalViewSize,
					forward,
					horizontal: true);
		}

		if (scrolled)
		{
			// UIKit contract: a successful accessibilityScroll must post PageScrolled with a
			// description of the new position, otherwise VoiceOver stays silent after the gesture.
			// https://developer.apple.com/documentation/uikit/uiaccessibility/notification/pagescrolled
			PostScrollPositionAnnouncement(provider, horizontal);
		}

		return scrolled;
	}

	private static bool TryScrollByPage(
		AutomationPeer peer,
		double currentPercent,
		double viewSize,
		bool forward,
		bool horizontal)
	{
		if (!AccessibilityPeerHelper.TryGetPageScrollTargetPercent(
			currentPercent,
			viewSize,
			forward,
			out var targetPercent))
		{
			return false;
		}

		return AccessibilityPeerHelper.TrySetScrollPercent(
			peer,
			horizontal ? targetPercent : ScrollPatternIdentifiers.NoScroll,
			horizontal ? ScrollPatternIdentifiers.NoScroll : targetPercent);
	}

	private void PostScrollPositionAnnouncement(IScrollProvider provider, bool horizontal)
	{
		var percent = horizontal ? provider.HorizontalScrollPercent : provider.VerticalScrollPercent;
		if (!double.IsFinite(percent) || percent < 0)
		{
			return;
		}

		// Percentage is the only position information IScrollProvider exposes; it is formatted
		// with the current culture so VoiceOver reads a localized value.
		var description = string.Format(CultureInfo.CurrentCulture, "{0:P0}", percent / 100d);

		PostOnMain(() =>
		{
			if (IsDisposed)
			{
				return;
			}

			using var content = new NSString(description);
			UIAccessibility.PostNotification(UIAccessibilityPostNotification.PageScrolled, content);
		});
	}

	internal bool PerformEscape(nint handle)
	{
		var peer = ResolvePeer(handle);
		return peer is not null && AccessibilityPeerHelper.TryClose(peer);
	}

	/// <summary>
	/// Returns the currently-valid custom actions for a native element.
	/// Advertises only actions that are applicable given the peer's current state.
	/// </summary>
	internal UIAccessibilityCustomAction[]? GetCustomActions(nint handle)
	{
		var peer = ResolvePeer(handle);
		if (peer is null)
		{
			return null;
		}

		if (!peer.IsEnabled())
		{
			return null;
		}

		var list = new List<UIAccessibilityCustomAction>();
		var weakSelf = _selfRef;

		if (peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider ec)
		{
			if (ec.ExpandCollapseState is ExpandCollapseState.Collapsed)
			{
				list.Add(CreateCustomAction(
					weakSelf,
					handle,
					GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionExpand),
					_ =>
					{
						if (!weakSelf.TryGetTarget(out var self))
						{
							return false;
						}
						var p = self.ResolvePeer(handle);
						return p is not null && AccessibilityPeerHelper.TryExpand(p);
					}));
			}
			else if (ec.ExpandCollapseState is ExpandCollapseState.Expanded)
			{
				list.Add(CreateCustomAction(
					weakSelf,
					handle,
					GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionCollapse),
					_ =>
					{
						if (!weakSelf.TryGetTarget(out var self))
						{
							return false;
						}
						var p = self.ResolvePeer(handle);
						return p is not null && AccessibilityPeerHelper.TryCollapse(p);
					}));
			}
		}

		if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selectionItem)
		{
			var selectionContainer = peer.GetParent();
			var canSelectMultiple =
				selectionContainer?.GetPattern(PatternInterface.Selection) is ISelectionProvider
				{
					CanSelectMultiple: true,
				};
			var label = canSelectMultiple && selectionItem.IsSelected
				? GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionDeselect)
				: GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionSelect);
			list.Add(CreateCustomAction(
				weakSelf,
				handle,
				label,
				_ =>
				{
					if (!weakSelf.TryGetTarget(out var self))
					{
						return false;
					}
					var p = self.ResolvePeer(handle);
					return p is not null && AccessibilityPeerHelper.TryToggleSelection(p);
				}));
		}

		if (peer.GetPattern(PatternInterface.Scroll) is IScrollProvider scrollProvider &&
			(scrollProvider.HorizontallyScrollable || scrollProvider.VerticallyScrollable))
		{
			list.Add(CreateCustomAction(
				weakSelf,
				handle,
				GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionScrollForward),
				_ =>
				{
					if (!weakSelf.TryGetTarget(out var self))
					{
						return false;
					}
					return self.Scroll(handle, UIAccessibilityScrollDirection.Down);
				}));
			list.Add(CreateCustomAction(
				weakSelf,
				handle,
				GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionScrollBackward),
				_ =>
				{
					if (!weakSelf.TryGetTarget(out var self))
					{
						return false;
					}
					return self.Scroll(handle, UIAccessibilityScrollDirection.Up);
				}));
		}

		if (peer.GetPattern(PatternInterface.ScrollItem) is IScrollItemProvider)
		{
			list.Add(CreateCustomAction(
				weakSelf,
				handle,
				GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionScrollIntoView),
				_ =>
				{
					if (!weakSelf.TryGetTarget(out var self))
					{
						return false;
					}
					var p = self.ResolvePeer(handle);
					return p is not null && AccessibilityPeerHelper.TryScrollIntoView(p);
				}));
		}

		if (peer.GetPattern(PatternInterface.VirtualizedItem) is IVirtualizedItemProvider)
		{
			list.Add(CreateCustomAction(
				weakSelf,
				handle,
				GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionRealize),
				_ =>
				{
					if (!weakSelf.TryGetTarget(out var self))
					{
						return false;
					}
					var p = self.ResolvePeer(handle);
					return p is not null && AccessibilityPeerHelper.TryRealize(p);
				}));
		}

		if (peer.GetPattern(PatternInterface.Window) is IWindowProvider wp)
		{
			list.Add(CreateCustomAction(
				weakSelf,
				handle,
				GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionDismiss),
				_ =>
				{
					if (!weakSelf.TryGetTarget(out var self))
					{
						return false;
					}
					var p = self.ResolvePeer(handle);
					return p is not null && AccessibilityPeerHelper.TryClose(p);
				}));

			// Maximize / Minimize / Restore — advertised only when the provider says the
			// operation is supported and the window is not already in that state.
			var visualState = wp.VisualState;
			var canMax = wp.Maximizable;
			var canMin = wp.Minimizable;

			if (canMax && visualState != WindowVisualState.Maximized)
			{
				list.Add(CreateCustomAction(
					weakSelf,
					handle,
					GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionMaximize),
					_ =>
					{
						if (!weakSelf.TryGetTarget(out var self))
						{
							return false;
						}
						var p = self.ResolvePeer(handle);
						return p is not null &&
							AccessibilityPeerHelper.TrySetWindowVisualState(p, WindowVisualState.Maximized);
					}));
			}

			if (canMin && visualState != WindowVisualState.Minimized)
			{
				list.Add(CreateCustomAction(
					weakSelf,
					handle,
					GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionMinimize),
					_ =>
					{
						if (!weakSelf.TryGetTarget(out var self))
						{
							return false;
						}
						var p = self.ResolvePeer(handle);
						return p is not null &&
							AccessibilityPeerHelper.TrySetWindowVisualState(p, WindowVisualState.Minimized);
					}));
			}

			if (visualState is WindowVisualState.Maximized or WindowVisualState.Minimized)
			{
				list.Add(CreateCustomAction(
					weakSelf,
					handle,
					GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionRestore),
					_ =>
					{
						if (!weakSelf.TryGetTarget(out var self))
						{
							return false;
						}
						var p = self.ResolvePeer(handle);
						return p is not null &&
							AccessibilityPeerHelper.TrySetWindowVisualState(p, WindowVisualState.Normal);
					}));
			}
		}

		// MultipleView: one action per supported view when there is more than one choice.
		if (peer.GetPattern(PatternInterface.MultipleView) is IMultipleViewProvider mvp)
		{
			var supportedViews = mvp.GetSupportedViews() ?? Array.Empty<int>();
			var currentView = mvp.CurrentView;

			if (supportedViews.Length > 1)
			{
				foreach (var viewId in supportedViews)
				{
					if (viewId == currentView)
					{
						continue;
					}

					var capturedId = viewId;
					var viewLabel = mvp.GetViewName(viewId);

					if (string.IsNullOrEmpty(viewLabel))
					{
						viewLabel = string.Format(
							CultureInfo.CurrentCulture,
							GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionViewFormat),
							viewId);
					}

					list.Add(CreateCustomAction(
						weakSelf,
						handle,
						viewLabel,
						_ =>
						{
							if (!weakSelf.TryGetTarget(out var self))
							{
								return false;
							}
							var p = self.ResolvePeer(handle);
							return p is not null && AccessibilityPeerHelper.TryChangeView(p, capturedId);
						}));
				}
			}
		}

		// Transform2 zoom: Zoom In / Zoom Out when CanZoom. Requires no caller-supplied
		// coordinate, so these are suitable VoiceOver custom actions.
		if (peer.GetPattern(PatternInterface.Transform2) is ITransformProvider2 t2 && t2.CanZoom)
		{
			list.Add(CreateCustomAction(
				weakSelf,
				handle,
				GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionZoomIn),
				_ =>
				{
					if (!weakSelf.TryGetTarget(out var self))
					{
						return false;
					}
					var p = self.ResolvePeer(handle);
					return p is not null && AccessibilityPeerHelper.TryZoomByUnit(p, ZoomUnit.SmallIncrement);
				}));
			list.Add(CreateCustomAction(
				weakSelf,
				handle,
				GetLocalizedActionLabel(ResourceAccessor.SR_AccessibilityActionZoomOut),
				_ =>
				{
					if (!weakSelf.TryGetTarget(out var self))
					{
						return false;
					}
					var p = self.ResolvePeer(handle);
					return p is not null && AccessibilityPeerHelper.TryZoomByUnit(p, ZoomUnit.SmallDecrement);
				}));
		}

		// Dock: one action per non-current position. Uses fixed localized labels because
		// dock positions are a closed set.
		if (peer.GetPattern(PatternInterface.Dock) is IDockProvider dockProvider)
		{
			var currentPos = dockProvider.DockPosition;

			foreach (var pos in new[]
				{ DockPosition.Top, DockPosition.Left, DockPosition.Bottom,
				  DockPosition.Right, DockPosition.Fill, DockPosition.None })
			{
				if (pos == currentPos)
				{
					continue;
				}
				var capturedPos = pos;
				list.Add(CreateCustomAction(
					weakSelf,
					handle,
					GetDockActionLabel(pos),
					_ =>
					{
						if (!weakSelf.TryGetTarget(out var self))
						{
							return false;
						}
						var p = self.ResolvePeer(handle);
						return p is not null && AccessibilityPeerHelper.TrySetDockPosition(p, capturedPos);
					}));
			}
		}

		// Move, Resize, Rotate require caller-supplied coordinates; they cannot be
		// expressed as parameterless VoiceOver custom actions. They are supported
		// only through the test/native action hook (ExecuteAction). No VoiceOver
		// custom actions are added here for those patterns.

		return list.Count > 0 ? list.ToArray() : null;
	}

	// Action test hook calls through the real UIAccessibilityElement override/
	// custom-action path so test assertions exercise the live UIKit dispatch chain.
	private bool ExecuteAction(UIElement element, AccessibilityNativeActionRequest request)
	{
		Trace($"Native action requested: {request.Action}.");
		if (!NativeDispatcher.Main.HasThreadAccess)
		{
			if (IsDisposed)
			{
				return false;
			}

			// UIKit calls and dictionary access must only occur on the main thread.
			NativeDispatcher.Main.Enqueue(() =>
			{
				if (!IsDisposed)
				{
					ExecuteAction(element, request);
				}
			});
			Trace($"Native action {request.Action} queued for the main thread.");
			return true;
		}

		if (IsBlockedByActiveModal(element))
		{
			Trace($"Rejected native action {request.Action} outside the active modal.");
			return false;
		}

		if (GetElementForOwner(element) is not UnoUIAccessibilityElement el)
		{
			Trace($"Rejected native action {request.Action} for stale handle {element.Visual.Handle}.");
			return false;
		}

		switch (request.Action)
		{
			case AccessibilityNativeAction.Activate:
				return el.AccessibilityActivate();

			case AccessibilityNativeAction.Increment:
				{
					// Translate disabled/read-only to native failure before calling the UIKit path.
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}

					if (peer.GetPattern(PatternInterface.RangeValue) is not IRangeValueProvider rangeInc ||
						rangeInc.IsReadOnly)
					{
						return false;
					}

					el.AccessibilityIncrement();
					return true;
				}

			case AccessibilityNativeAction.Decrement:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}

					if (peer.GetPattern(PatternInterface.RangeValue) is not IRangeValueProvider rangeDec ||
						rangeDec.IsReadOnly)
					{
						return false;
					}

					el.AccessibilityDecrement();
					return true;
				}

			case AccessibilityNativeAction.SetValue:
				{
					var peer = ResolvePeer(el.NodeId);
					return peer is not null &&
						peer.IsEnabled() &&
						request.Text is not null &&
						AccessibilityPeerHelper.TrySetValue(peer, request.Text);
				}

			case AccessibilityNativeAction.ScrollForward:
				return el.AccessibilityScroll(UIAccessibilityScrollDirection.Down);

			case AccessibilityNativeAction.ScrollBackward:
				return el.AccessibilityScroll(UIAccessibilityScrollDirection.Up);

			case AccessibilityNativeAction.Dismiss:
				return el.AccessibilityPerformEscape();

			case AccessibilityNativeAction.ChangeView:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}
					return AccessibilityPeerHelper.TryChangeView(peer, request.Number);
				}

			case AccessibilityNativeAction.ZoomIn:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}
					return AccessibilityPeerHelper.TryZoomByUnit(peer, ZoomUnit.SmallIncrement);
				}

			case AccessibilityNativeAction.ZoomOut:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}
					return AccessibilityPeerHelper.TryZoomByUnit(peer, ZoomUnit.SmallDecrement);
				}

			case AccessibilityNativeAction.Zoom:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}
					return AccessibilityPeerHelper.TryZoom(peer, request.Number);
				}

			case AccessibilityNativeAction.SetDockPosition:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}
					if (!double.IsFinite(request.Number) ||
						request.Number != Math.Truncate(request.Number) ||
						request.Number is < (int)DockPosition.Top or > (int)DockPosition.None)
					{
						return false;
					}
					return AccessibilityPeerHelper.TrySetDockPosition(peer, (DockPosition)(int)request.Number);
				}

			case AccessibilityNativeAction.SetWindowVisualState:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}
					if (!double.IsFinite(request.Number) ||
						request.Number != Math.Truncate(request.Number) ||
						request.Number is < (int)WindowVisualState.Normal or > (int)WindowVisualState.Minimized)
					{
						return false;
					}
					return AccessibilityPeerHelper.TrySetWindowVisualState(peer, (WindowVisualState)(int)request.Number);
				}

			case AccessibilityNativeAction.Move:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}
					return AccessibilityPeerHelper.TryMove(peer, request.Number, request.Number2);
				}

			case AccessibilityNativeAction.Resize:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}
					return AccessibilityPeerHelper.TryResize(peer, request.Number, request.Number2);
				}

			case AccessibilityNativeAction.Rotate:
				{
					var peer = ResolvePeer(el.NodeId);
					if (peer is null || !peer.IsEnabled())
					{
						return false;
					}
					return AccessibilityPeerHelper.TryRotate(peer, request.Number);
				}

			default:
				return InvokeMatchingCustomAction(el, request);
		}
	}

	private bool InvokeMatchingCustomAction(
		UnoUIAccessibilityElement el,
		AccessibilityNativeActionRequest request)
	{
		var actions = el.AccessibilityCustomActions;
		if (actions is null)
		{
			return false;
		}

		var actionResourceKey = request.Action switch
		{
			AccessibilityNativeAction.Expand => ResourceAccessor.SR_AccessibilityActionExpand,
			AccessibilityNativeAction.Collapse => ResourceAccessor.SR_AccessibilityActionCollapse,
			AccessibilityNativeAction.ScrollIntoView => ResourceAccessor.SR_AccessibilityActionScrollIntoView,
			AccessibilityNativeAction.Realize => ResourceAccessor.SR_AccessibilityActionRealize,
			_ => null,
		};

		if (actionResourceKey is null)
		{
			return false;
		}

		var actionName = GetLocalizedActionLabel(actionResourceKey);
		foreach (var action in actions)
		{
			if (action.Name == actionName)
			{
				if (action.ActionHandler is { } handler)
				{
					return handler(action);
				}

				var peer = ResolvePeer(el.NodeId);
				return peer is not null &&
					(request.Action switch
					{
						AccessibilityNativeAction.Expand => AccessibilityPeerHelper.TryExpand(peer),
						AccessibilityNativeAction.Collapse => AccessibilityPeerHelper.TryCollapse(peer),
						AccessibilityNativeAction.ScrollIntoView => AccessibilityPeerHelper.TryScrollIntoView(peer),
						AccessibilityNativeAction.Realize => AccessibilityPeerHelper.TryRealize(peer),
						_ => false,
					});
			}
		}

		return false;
	}

	// Abstract property updates invalidate the native node so VoiceOver re-queries.

	protected override void UpdateName(nint handle, AutomationPeer peer, string? label)
		=> InvalidateElement(handle);

	protected override void UpdateToggleState(nint handle, AutomationPeer peer, ToggleState newState)
		=> InvalidateElement(handle);

	protected override void UpdateRangeValue(nint handle, AutomationPeer peer, double value)
		=> InvalidateElement(handle);

	protected override void UpdateRangeBounds(nint handle, double min, double max)
		=> InvalidateElement(handle);

	protected override void UpdateTextValue(nint handle, string? value)
		=> InvalidateElement(handle);

	protected override void UpdateExpandCollapseState(nint handle, bool isExpanded)
		=> InvalidateElement(handle);

	protected override void UpdateEnabled(nint handle, bool enabled)
		=> InvalidateElement(handle);

	protected override void UpdateSelected(nint handle, bool selected)
		=> InvalidateElement(handle);

	protected override void UpdateHelpText(nint handle, string? helpText)
		=> InvalidateElement(handle);

	protected override void UpdateHeadingLevel(nint handle, int level)
		=> InvalidateElement(handle);

	protected override void UpdateLandmark(nint handle, string? landmarkRole)
		=> InvalidateElement(handle);

	protected override void UpdateRoleDescription(nint handle, string? roleDescription)
		=> InvalidateElement(handle);

	protected override void UpdateIsReadOnly(nint handle, bool isReadOnly)
		=> InvalidateElement(handle);

	protected override void UpdateFocusable(nint handle, bool focusable)
		=> InvalidateElement(handle);

	protected override void UpdateIsOffscreen(nint handle, bool isOffscreen)
		=> InvalidateElement(handle);

	protected override void SetNativeFocus(nint handle)
	{
		Trace($"Native focus requested for handle {handle}.");
		if (FindNodeForOwnerHandle(handle) is not { } el || ResolvePeer(el.NodeId) is null)
		{
			return;
		}

		// Re-entry guard: if this call originated from us setting XAML focus in
		// OnNativeElementFocused; updating the tracking handle is enough, so do not
		// re-post the ScreenChanged notification and restart the loop.
		if (_settingXamlFocus)
		{
			_lastNativeFocusedHandle = el.NodeId;
			return;
		}

		_pendingNativeFocusHandle = el.NodeId;
		_lastNativeFocusedHandle = el.NodeId;
		PostOnMain(() =>
			UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, el));
	}

	protected override void OnNativeStructureChanged()
	{
		_modalScopeDirty = true;
		PostOnMain(() =>
		{
			if (!IsDisposed)
			{
				_forceStructureNotification = true;
				ScheduleRebuild();
			}
		});
	}

	private void RequestScreenChange(nint targetHandle)
		=> PostOnMain(() =>
		{
			if (!IsDisposed)
			{
				_screenChangeRequested = true;
				_screenChangeTargetHandle = targetHandle;
				ScheduleRebuild();
			}
		});

	// Native focus callbacks

	/// <summary>
	/// Called by <see cref="UnoUIAccessibilityElement.AccessibilityElementDidBecomeFocused"/>
	/// when VoiceOver moves focus to a native element. Updates tracking state and
	/// optionally sets XAML focus when the receiving peer is keyboard-focusable.
	/// The re-entry guard prevents a XAML -> native -> XAML loop.
	/// </summary>
	internal void OnNativeElementFocused(nint nodeId)
	{
		if (ResolvePeer(nodeId) is not { } providerPeer)
		{
			return;
		}

		Trace($"Native focus received for handle {nodeId}.");
		_lastNativeFocusedHandle = nodeId;

		// If the focus confirmation matches the handle we programmatically set via
		// SetNativeFocus, this is the expected round-trip from the XAML side; do not
		// feed it back to XAML and loop.
		if (_pendingNativeFocusHandle == nodeId && nodeId != 0)
		{
			_pendingNativeFocusHandle = 0;
			return;
		}

		_pendingNativeFocusHandle = 0;

		// As native scroll views do, keep the element VoiceOver moved onto in view, e.g. a row scrolled out of view.
		GetOwner(nodeId)?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });

		// Native -> XAML direction: set XAML keyboard focus if the peer supports it.
		// Only Control subclasses accept programmatic focus in Uno.
		if (GetOwner(nodeId) is not Control control || !providerPeer.IsKeyboardFocusable())
		{
			return;
		}

		// Guard the XAML focus call so SetNativeFocus does not re-post ScreenChanged.
		_settingXamlFocus = true;
		try
		{
			// Pointer, as for Android's accessibility focus: a VoiceOver cursor move isn't keyboard input, so it must not
			// draw keyboard focus visuals, which would stay behind when the cursor moves on to non-focusable text.
			control.Focus(FocusState.Pointer);
		}
		finally
		{
			_settingXamlFocus = false;
		}
	}

	/// <summary>
	/// Called by <see cref="UnoUIAccessibilityElement.AccessibilityElementDidLoseFocus"/>
	/// when VoiceOver moves focus away from a native element. No immediate action is taken;
	/// XAML focus management handles recovery when elements are removed or disabled.
	/// </summary>
	internal void OnNativeElementLostFocus(nint nodeId)
	{
		// No action needed here. Removal/disable recovery is handled by the base class
		// TrackFocusedElement/RecoverFocus mechanism in SkiaAccessibilityBase.
	}

	protected override void AnnounceOnPlatform(string text, bool assertive)
	{
		// Invoked from debounce timers on thread-pool threads; PostNotification requires main thread.
		var capturedText = text;
		PostOnMain(() =>
		{
			if (IsDisposed)
			{
				return;
			}

			if (!assertive ||
				!SupportsAnnouncementPriority ||
				!TryPostAssertiveAnnouncement(capturedText))
			{
				using var content = new NSString(capturedText);
				UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, content);
			}

			RecordEvent(AccessibilityNativeEventKind.Announcement, text: capturedText);
		});
	}

	private static bool SupportsAnnouncementPriority =>
		OperatingSystem.IsIOSVersionAtLeast(17) ||
		OperatingSystem.IsTvOSVersionAtLeast(17) ||
		OperatingSystem.IsMacCatalystVersionAtLeast(17);

	// Assertive live regions must interrupt VoiceOver. Plain announcements are queued, so the
	// iOS 17+ announcement-priority speech attribute is required to honour the assertive policy.
	// https://developer.apple.com/documentation/uikit/uiaccessibilitypriority
	private static bool TryPostAssertiveAnnouncement(string text)
	{
		if (UIAccessibilityPriorityExtensions.GetConstant(UIAccessibilityPriority.High) is not { } priority)
		{
			return false;
		}

		using var attributes = new NSMutableDictionary<NSString, NSObject>();
		attributes[UIView.SpeechAttributeAnnouncementPriority] = priority;

		using var content = new NSAttributedString(text, attributes);
		UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, content);
		return true;
	}

	protected override void DisposeCore()
	{
		Trace("Disposing AppleUIKit accessibility adapter.");
		// Remove this root from the per-root registry. Static dispatchers remain
		// installed for any other live roots; do not null them out.
		UnregisterAdapter(_xamlRoot, this);

		_voiceOverStatusObserver?.Dispose();
		_voiceOverStatusObserver = null;
		_switchControlStatusObserver?.Dispose();
		_switchControlStatusObserver = null;

		_pendingInvalidationHandles.Clear();
		_invalidationFlushScheduled = false;
		_forceStructureNotification = false;
		_screenChangeRequested = false;
		_screenChangeTargetHandle = 0;
		_lastOrderedHandles.Clear();
		_nextOrderedHandles.Clear();
		_modalScopeOwner = null;
		_modalFocusStack.Clear();
		_allScrollSources.Clear();
		_recordedEvents.Clear();
		_recordEvents = false;
		_nodeElements.Clear();
		_nodePeers.Clear();
		_peerToNodeId.Clear();
		_peerOccurrenceToNodeId.Clear();
		_nodeIdsByProviderPeer.Clear();
		_nodeIdByHandle.Clear();
		_nodeIdsByHandle.Clear();

		if (_controllerRef.TryGetTarget(out var controller) &&
			controller.RenderView is { } metalView)
		{
			metalView.InvokeOnMainThread(() => SetAccessibilityElements(metalView, null));
		}
	}

	// Helpers

	/// <summary>
	/// Posts a UIKit notification invalidation. Dispatches to the main thread when the
	/// caller is on a background thread (render thread, timer callback, etc.).
	/// </summary>
	private static void PostOnMain(Action action)
	{
		if (NativeDispatcher.Main.HasThreadAccess)
		{
			action();
		}
		else
		{
			NativeDispatcher.Main.Enqueue(action);
		}
	}

	/// <summary>
	/// Walks the full visual tree, subscribing every ScrollViewer/ScrollPresenter found,
	/// then unsubscribes any sources that were present in the previous tree but are gone now.
	/// This ensures Raw/peerless scroll containers still invalidate accessible descendant bounds.
	/// </summary>
	private void RefreshScrollSources(UIElement root)
	{
		var newSources = new Dictionary<nint, WeakReference<UIElement>>();
		CollectScrollSources(root, newSources);

		foreach (var (handle, weakEl) in _allScrollSources)
		{
			if (!newSources.ContainsKey(handle) && weakEl.TryGetTarget(out var stale))
			{
				TryUnsubscribeScrollSource(stale);
			}
		}

		_allScrollSources.Clear();
		foreach (var (handle, weakRef) in newSources)
		{
			_allScrollSources[handle] = weakRef;
		}
	}

	private void CollectScrollSources(UIElement element, Dictionary<nint, WeakReference<UIElement>> found)
	{
		if (element is ScrollViewer or ScrollPresenter)
		{
			var handle = element.Visual.Handle;
			if (found.TryAdd(handle, new WeakReference<UIElement>(element)))
			{
				TrySubscribeScrollSource(element);
			}
		}

		foreach (var child in element.GetChildren())
		{
			CollectScrollSources(child, found);
		}
	}

	private void InvalidateElement(nint handle)
	{
		if (NativeDispatcher.Main.HasThreadAccess)
		{
			// All dictionary/set access on the main thread only.
			if (!_nodeIdsByHandle.TryGetValue(handle, out var nodeIds))
			{
				return;
			}
			foreach (var nodeId in nodeIds)
			{
				InvalidateNode(nodeId);
			}
			Trace($"Queued targeted invalidation for handle {handle}.");
		}
		else
		{
			// Marshal unconditionally; no shared state read off the main thread.
			NativeDispatcher.Main.Enqueue(() => InvalidateElement(handle));
		}
	}

	private void InvalidateNode(nint nodeId)
	{
		if (IsDisposed || !_nodeElements.TryGetValue(nodeId, out var element))
		{
			return;
		}

		element.RefreshCachedAccessibilityData();
		_pendingInvalidationHandles.Add(nodeId);
		if (!_invalidationFlushScheduled)
		{
			_invalidationFlushScheduled = true;
			NativeDispatcher.Main.Enqueue(FlushPendingInvalidations);
		}
	}

	private void FlushPendingInvalidations()
	{
		_invalidationFlushScheduled = false;
		if (IsDisposed || _pendingInvalidationHandles.Count == 0)
		{
			_pendingInvalidationHandles.Clear();
			return;
		}

		_pendingInvalidationHandles.Clear();
		Trace("Flushing coalesced targeted invalidations.");

		// One LayoutChanged(null) per dispatch-cycle burst. Passing a non-null element
		// argument would move VoiceOver focus to it, which is wrong for property/bounds
		// invalidations. One NodeInvalidated record covers the entire flush.
		UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, null);
		RecordEvent(AccessibilityNativeEventKind.NodeInvalidated);
	}

	private AccessibilityNativeEventRecord[]? GetEventsForRoot(XamlRoot xamlRoot)
	{
		if (!ReferenceEquals(xamlRoot, _xamlRoot))
		{
			return null;
		}

		_recordEvents = true;
		return _recordedEvents.ToArray();
	}

	private void ClearEventsForRoot(XamlRoot xamlRoot)
	{
		if (ReferenceEquals(xamlRoot, _xamlRoot))
		{
			_recordEvents = true;
			_recordedEvents.Clear();
		}
	}

	/// <summary>
	/// Ensures every property change invalidates the native element, including properties
	/// not in the base mapping. The coalesced flush records the native invalidation.
	/// </summary>
	protected override void NotifyPropertyChangedEventCore(
		AutomationPeer peer,
		AutomationProperty automationProperty,
		object oldValue,
		object newValue)
	{
		Trace("Automation property change routed.");
		base.NotifyPropertyChangedEventCore(peer, automationProperty, oldValue, newValue);

		var resolvedPeer = peer.ResolveProviderPeer(resolveEventsSource: true);
		PostOnMain(() =>
		{
			var sourceId = _peerToNodeId.TryGetValue(peer, out var identity) ? identity.Value : 0;
			if (sourceId != 0)
			{
				InvalidateNode(sourceId);
			}

			if (_nodeIdsByProviderPeer.TryGetValue(resolvedPeer, out var nodeIds))
			{
				foreach (var nodeId in nodeIds)
				{
					if (nodeId != sourceId)
					{
						InvalidateNode(nodeId);
					}
				}
			}
		});

		if (automationProperty == AutomationElementIdentifiers.IsDialogProperty)
		{
			PostOnMain(() =>
			{
				if (!IsDisposed)
				{
					_forceStructureNotification = true;
					ScheduleRebuild();
				}
			});
		}
	}

	public override void NotifyInvalidatePeer(AutomationPeer peer)
	{
		base.NotifyInvalidatePeer(peer);
		if (IsAccessibilityEnabled)
		{
			PostOnMain(ScheduleRebuild);
		}
	}

	public override void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
	{
		if (IsDisposed || !IsAccessibilityEnabled)
		{
			return;
		}
		Trace($"Automation event routed: {eventId}.");
		base.NotifyAutomationEvent(peer, eventId);

		var resolvedPeer = peer.ResolveProviderPeer(resolveEventsSource: true);

		switch (eventId)
		{
			case AutomationEvents.TextPatternOnTextChanged:
			case AutomationEvents.TextEditTextChanged:
			case AutomationEvents.ConversionTargetChanged:
				// Base updated the text value; record that a text change occurred.
				RecordEvent(AccessibilityNativeEventKind.TextChanged);
				break;

			case AutomationEvents.SelectionItemPatternOnElementSelected:
			case AutomationEvents.SelectionItemPatternOnElementAddedToSelection:
			case AutomationEvents.SelectionItemPatternOnElementRemovedFromSelection:
				RecordEvent(AccessibilityNativeEventKind.SelectionChanged);
				break;

			case AutomationEvents.WindowOpened:
			case AutomationEvents.MenuOpened:
				RecordEvent(AccessibilityNativeEventKind.WindowChanged);
				RequestScreenChange(
					TryGetPeerOwner(resolvedPeer, peer, out var openedOwner)
						? openedOwner.Visual.Handle
						: 0);
				break;

			case AutomationEvents.WindowClosed:
			case AutomationEvents.MenuClosed:
				RecordEvent(AccessibilityNativeEventKind.WindowChanged);
				RequestScreenChange(0);
				break;

			case AutomationEvents.TextPatternOnTextSelectionChanged:
				RecordEvent(AccessibilityNativeEventKind.SelectionChanged);
				if (TryGetPeerOwner(resolvedPeer, peer, out var textOwner))
				{
					InvalidateElement(textOwner.Visual.Handle);
				}
				break;

			case AutomationEvents.SelectionPatternOnInvalidated:
				RecordEvent(AccessibilityNativeEventKind.SelectionChanged);
				break;

			case AutomationEvents.ToolTipOpened:
			case AutomationEvents.ToolTipClosed:
				// Base has no handler for tooltip events; invalidate the element directly.
				RecordEvent(AccessibilityNativeEventKind.WindowChanged);
				if (TryGetPeerOwner(resolvedPeer, peer, out var tipOwner))
				{
					InvalidateElement(tipOwner.Visual.Handle);
				}

				break;

				// StructureChanged, LayoutInvalidated, and AsyncContentLoaded are recorded when
				// the rebuild scheduled by base posts the coalesced native notification.
				// SelectionPatternOnInvalidated is recorded above and also schedules that rebuild.
				// LiveRegionChanged: base announces with correct assertiveness via AnnounceOnPlatform.
		}
	}

	public override void NotifyTextEditTextChangedEvent(
		AutomationPeer peer,
		AutomationTextEditChangeType changeType,
		System.Collections.Generic.IReadOnlyList<string> changedData)
	{
		if (IsDisposed || !IsAccessibilityEnabled)
		{
			return;
		}
		base.NotifyTextEditTextChangedEvent(peer, changeType, changedData);

		// Base called UpdateTextValue; record the text-edit change and ensure invalidation.
		var resolvedPeer = peer.ResolveProviderPeer(resolveEventsSource: true);
		if (TryGetPeerOwner(resolvedPeer, peer, out var owner))
		{
			InvalidateElement(owner.Visual.Handle);
		}

		RecordEvent(AccessibilityNativeEventKind.TextChanged);
	}

	private nint GetOrCreateNodeId(AccessibilityPeerNode node)
	{
		if (node.Peer is ItemAutomationPeer && node.Owner is { } owner)
		{
			if (_peerOccurrenceToNodeId.TryGetValue(owner, out var occurrence))
			{
				if (occurrence.Matches(node))
				{
					return occurrence.Value;
				}

				_peerOccurrenceToNodeId.Remove(owner);
			}

			var occurrenceNodeId = checked(++_nextNodeId);
			_peerOccurrenceToNodeId.Add(
				owner,
				new PeerOccurrenceNodeIdentity(
					node.Peer,
					node.ProviderPeer,
					occurrenceNodeId));
			return occurrenceNodeId;
		}

		if (_peerToNodeId.TryGetValue(node.Peer, out var identity) &&
			_nodePeers.TryGetValue(identity.Value, out var binding) &&
			binding.Matches(node))
		{
			return identity.Value;
		}

		var nodeId = checked(++_nextNodeId);
		_peerToNodeId.Remove(node.Peer);
		_peerToNodeId.Add(node.Peer, new NodeIdentity { Value = nodeId });
		return nodeId;
	}

	private UnoUIAccessibilityElement? FindNodeForOwnerHandle(nint handle)
	{
		if (_rebuildPending && !_isRebuildingTree)
		{
			RebuildTree();
		}

		return _nodeIdByHandle.TryGetValue(handle, out var nodeId) &&
			_nodeElements.TryGetValue(nodeId, out var element)
				? element
				: null;
	}

	private UIElement? GetOwner(nint nodeId)
		=> _nodePeers.TryGetValue(nodeId, out var binding) &&
			binding.Owner is { } weakOwner &&
			weakOwner.TryGetTarget(out var owner)
				? owner
				: null;

	private bool IsLiveOwner(UIElement owner)
		=> ReferenceEquals(owner.XamlRoot, _xamlRoot) &&
			(owner is Popup popup
				? popup.IsOpen &&
					popup.PopupPanel is { IsLoaded: true } panel &&
					ReferenceEquals(panel.XamlRoot, _xamlRoot)
				: owner is not FrameworkElement { IsLoaded: false }) &&
			!IsBlockedByActiveModal(owner);

	private bool TryGetLiveOwner(AutomationPeer peer, out UIElement? owner)
	{
		var visited = new HashSet<AutomationPeer>(ReferenceEqualityComparer.Instance);
		while (visited.Add(peer))
		{
			if (TryGetPeerOwner(AccessibilityPeerHelper.ResolveProviderPeer(peer), peer, out owner))
			{
				return IsLiveOwner(owner);
			}

			var parent = peer.GetParent();
			if (parent?.GetChildren() is not { } children ||
				!children.Any(child => ReferenceEquals(child, peer)))
			{
				break;
			}

			peer = parent;
		}

		owner = null;
		return false;
	}

	private AutomationPeer? ResolvePeer(nint nodeId)
	{
		if (_rebuildPending && !_isRebuildingTree)
		{
			RebuildTree();
		}

		if (IsDisposed ||
			!_nodePeers.TryGetValue(nodeId, out var binding) ||
			!binding.Peer.TryGetTarget(out var peer) ||
			!binding.ProviderPeer.TryGetTarget(out var providerPeer))
		{
			return null;
		}

		if (!ReferenceEquals(AccessibilityPeerHelper.ResolveProviderPeer(peer), providerPeer))
		{
			ScheduleRebuild();
			return null;
		}

		TryGetPeerOwner(providerPeer, peer, out var owner);
		if (binding.Owner is { } ownerReference)
		{
			// Duplicated items share one item peer, whose own container is only the last realized occurrence.
			if (!ownerReference.TryGetTarget(out var boundOwner) ||
				!(ReferenceEquals(boundOwner, owner) || IsItemOccurrenceContainer(peer, boundOwner)))
			{
				ScheduleRebuild();
				return null;
			}

			owner = boundOwner;
		}
		else if (owner is not null)
		{
			ScheduleRebuild();
			return null;
		}

		return (owner is not null ? IsLiveOwner(owner) : TryGetLiveOwner(peer, out _))
			? providerPeer
			: null;
	}

	private static bool IsItemOccurrenceContainer(AutomationPeer peer, UIElement container)
		=> peer is ItemAutomationPeer { ItemsControlAutomationPeer.Owner: ItemsControl itemsControl } itemPeer &&
			ReferenceEquals(itemsControl.ItemFromContainer(container), itemPeer.Item);

	private AccessibilityNativeNodeSnapshot CreateSnapshot(UnoUIAccessibilityElement element)
	{
		var traits = (UIAccessibilityTrait)element.AccessibilityTraits;
		var nativeTraits = AccessibilityNativeTraits.None;

		if ((traits & UIAccessibilityTrait.Button) != 0)
		{
			nativeTraits |= AccessibilityNativeTraits.Button;
		}
		if ((traits & UIAccessibilityTrait.StaticText) != 0)
		{
			nativeTraits |= AccessibilityNativeTraits.StaticText;
		}
		if ((traits & UIAccessibilityTrait.NotEnabled) != 0)
		{
			nativeTraits |= AccessibilityNativeTraits.NotEnabled;
		}
		if ((traits & UIAccessibilityTrait.Adjustable) != 0)
		{
			nativeTraits |= AccessibilityNativeTraits.Adjustable;
		}
		if ((traits & UIAccessibilityTrait.Link) != 0)
		{
			nativeTraits |= AccessibilityNativeTraits.Link;
		}
		if ((traits & UIAccessibilityTrait.Image) != 0)
		{
			nativeTraits |= AccessibilityNativeTraits.Image;
		}
		if ((traits & UIAccessibilityTrait.Header) != 0)
		{
			nativeTraits |= AccessibilityNativeTraits.Header;
		}
		if ((traits & UIAccessibilityTrait.Selected) != 0)
		{
			nativeTraits |= AccessibilityNativeTraits.Selected;
		}

		var peer = ResolvePeer(element.NodeId);
		var value = element.AccessibilityValue;
		var frame = element.AccessibilityFrameInContainerSpace;
		var toggleProvider = peer?.GetPattern(PatternInterface.Toggle) as IToggleProvider;
		var checkable = toggleProvider is not null;
		bool? isChecked = toggleProvider?.ToggleState switch
		{
			ToggleState.On => true,
			ToggleState.Off => false,
			_ => null,
		};

		var owner = GetOwner(element.NodeId);

		AccessibilityNativeNodeDetails? details = null;
		if (peer is not null)
		{
			details = BuildDetails(peer, owner);
		}

		return new AccessibilityNativeNodeSnapshot(
			element,
			element.AccessibilityLabel,
			peer?.GetAutomationControlType().ToString(),
			element.AccessibilityHint,
			value,
			element.AccessibilityIdentifier,
			(nativeTraits & AccessibilityNativeTraits.NotEnabled) == 0,
			(nativeTraits & AccessibilityNativeTraits.Header) != 0,
			peer?.IsPassword() is true,
			checkable,
			isChecked,
			nativeTraits,
			new Windows.Foundation.Rect(frame.X, frame.Y, frame.Width, frame.Height),
			details);
	}

	private AccessibilityNativeNodeDetails? BuildDetails(AutomationPeer peer, UIElement? owner)
	{
		var actions = BuildSupportedActions(peer);
		var range = BuildRange(peer);
		var textState = BuildTextState(peer);
		var scroll = BuildScroll(peer);
		var collection = BuildCollection(peer);
		var collectionItem = BuildCollectionItem(peer);
		var hierarchy = BuildHierarchy(peer, owner);
		var relations = owner is not null ? BuildRelations(owner) : null;
		var fallbacks = AccessibilityPeerHelper.GetFallbackDetails(peer);

		string? itemStatus = peer.GetItemStatus() is { Length: > 0 } s ? s : null;
		string? itemType = peer.GetItemType() is { Length: > 0 } t ? t : null;
		string? localizedControlType = peer.GetLocalizedControlType() is { Length: > 0 } lct ? lct : null;
		string? fullDescription = peer.GetFullDescription() is { Length: > 0 } fd ? fd : null;
		bool? isRequired = null;
		bool? isDataValid = null;
		int? culture = null;
		AutomationLandmarkType? landmarkType = null;
		string? localizedLandmarkType = null;

		if (peer.IsRequiredForForm())
		{
			isRequired = true;
		}

		if (!peer.IsDataValidForForm())
		{
			isDataValid = false;
		}

		var lcid = peer.GetCulture();
		if (lcid != 0)
		{
			culture = lcid;
		}

		var lt = peer.GetLandmarkType();
		if (lt != AutomationLandmarkType.None)
		{
			landmarkType = lt;
			var ll = peer.GetLocalizedLandmarkType();
			if (!string.IsNullOrEmpty(ll))
			{
				localizedLandmarkType = ll;
			}
		}

		bool hasContent = actions.Count > 0 || range is not null || textState is not null
			|| scroll is not null || collection is not null || collectionItem is not null
			|| hierarchy is not null || relations is not null || fallbacks is not null
			|| itemStatus is not null || itemType is not null || localizedControlType is not null
			|| fullDescription is not null || isRequired.HasValue || isDataValid.HasValue
			|| culture.HasValue || landmarkType.HasValue;

		if (!hasContent)
		{
			return null;
		}

		return new AccessibilityNativeNodeDetails(
			supportedActions: actions.Count > 0 ? actions : null,
			range: range,
			textState: textState,
			scroll: scroll,
			collection: collection,
			collectionItem: collectionItem,
			hierarchy: hierarchy,
			relations: relations,
			itemStatus: itemStatus,
			itemType: itemType,
			localizedControlType: localizedControlType,
			fullDescription: fullDescription,
			isRequiredForForm: isRequired,
			isDataValidForForm: isDataValid,
			culture: culture,
			landmarkType: landmarkType,
			localizedLandmarkType: localizedLandmarkType,
			fallbacks: fallbacks);
	}

	private static AccessibilityNativeRangeDetails? BuildRange(AutomationPeer peer)
	{
		if (peer.GetPattern(PatternInterface.RangeValue) is not IRangeValueProvider rv)
		{
			return null;
		}

		return new AccessibilityNativeRangeDetails(
			value: rv.Value,
			minimum: rv.Minimum,
			maximum: rv.Maximum,
			smallChange: rv.SmallChange,
			largeChange: rv.LargeChange,
			isReadOnly: rv.IsReadOnly || !peer.IsEnabled(),
			orientation: peer.GetOrientation());
	}

	private static AccessibilityNativeScrollDetails? BuildScroll(AutomationPeer peer)
	{
		if (peer.GetPattern(PatternInterface.Scroll) is not IScrollProvider sp)
		{
			return null;
		}

		return new AccessibilityNativeScrollDetails(
			isHorizontallyScrollable: sp.HorizontallyScrollable,
			isVerticallyScrollable: sp.VerticallyScrollable,
			horizontalScrollPercent: sp.HorizontalScrollPercent,
			verticalScrollPercent: sp.VerticalScrollPercent,
			horizontalViewSize: sp.HorizontalViewSize,
			verticalViewSize: sp.VerticalViewSize);
	}

	private static AccessibilityNativeTextStateDetails? BuildTextState(AutomationPeer peer)
	{
		var controlType = peer.GetAutomationControlType();
		if (controlType != AutomationControlType.Edit &&
			controlType != AutomationControlType.Document)
		{
			return null;
		}

		bool isReadOnly = AccessibilityPeerHelper.IsTextReadOnly(peer);
		bool isMultiline = AccessibilityPeerHelper.IsMultilineText(peer);

		bool hasTextSelection = peer.GetPattern(PatternInterface.Text) is ITextProvider;

		return new AccessibilityNativeTextStateDetails(
			isEditable: !isReadOnly,
			isReadOnly: isReadOnly,
			isMultiline: isMultiline,
			hasTextSelection: hasTextSelection);
	}

	private static AccessibilityNativeCollectionDetails? BuildCollection(AutomationPeer peer)
	{
		// IGridProvider carries explicit row/column counts.
		if (peer.GetPattern(PatternInterface.Grid) is IGridProvider grid)
		{
			var sel = peer.GetPattern(PatternInterface.Selection) as ISelectionProvider;
			return new AccessibilityNativeCollectionDetails(
				rowCount: grid.RowCount,
				columnCount: grid.ColumnCount,
				canSelectMultiple: sel?.CanSelectMultiple ?? false,
				isSelectionRequired: sel?.IsSelectionRequired ?? false);
		}

		// ISelectionProvider without grid: derive item count from peer children.
		if (peer.GetPattern(PatternInterface.Selection) is ISelectionProvider selOnly)
		{
			return new AccessibilityNativeCollectionDetails(
				rowCount: GetCollectionSize(peer),
				columnCount: 1,
				canSelectMultiple: selOnly.CanSelectMultiple,
				isSelectionRequired: selOnly.IsSelectionRequired);
		}

		// A container without selection (e.g. a ListView with SelectionMode None) is still a collection, as on Android.
		if (peer.GetAutomationControlType() is AutomationControlType.List
			or AutomationControlType.DataGrid
			or AutomationControlType.Tree
			or AutomationControlType.Tab
			or AutomationControlType.Menu)
		{
			return new AccessibilityNativeCollectionDetails(
				rowCount: GetCollectionSize(peer),
				columnCount: 1,
				canSelectMultiple: false,
				isSelectionRequired: false);
		}

		return null;
	}

	private static int GetCollectionSize(AutomationPeer peer)
	{
		var sizeOfSet = peer.GetSizeOfSet();
		if (sizeOfSet > 0)
		{
			return sizeOfSet;
		}

		if (peer is FrameworkElementAutomationPeer { Owner: ItemsControl itemsControl })
		{
			return itemsControl.Items.Count;
		}

		return peer.GetChildren()?.Count ?? 0;
	}

	private static AccessibilityNativeCollectionItemDetails? BuildCollectionItem(AutomationPeer peer)
	{
		if (peer.GetPattern(PatternInterface.GridItem) is not IGridItemProvider gip)
		{
			return null;
		}

		return new AccessibilityNativeCollectionItemDetails(
			row: gip.Row,
			column: gip.Column,
			rowSpan: gip.RowSpan,
			columnSpan: gip.ColumnSpan);
	}

	private static AccessibilityNativeHierarchyDetails? BuildHierarchy(AutomationPeer peer, UIElement? owner)
	{
		int level = peer.GetLevel();
		int position = peer.GetPositionInSet();
		int size = peer.GetSizeOfSet();

		if (level < 0 && position < 0 && size < 0)
		{
			return null;
		}

		return new AccessibilityNativeHierarchyDetails(
			positionInSet: position > 0 ? position : 0,
			sizeOfSet: size > 0 ? size : 0,
			level: level > 0 ? level : 0);
	}

	private AccessibilityNativeRelationDetails? BuildRelations(UIElement owner)
	{
		var labeledByIds = BuildIdList(AsEnumerable(AutomationProperties.GetLabeledBy(owner)));
		var describedByIds = BuildIdList(
			(owner.GetValue(AutomationProperties.DescribedByProperty) as IEnumerable<DependencyObject>)
				?.OfType<UIElement>()
			?? Array.Empty<UIElement>());
		var controlledPeerIds = BuildIdList(
			owner.GetValue(AutomationProperties.ControlledPeersProperty) as IEnumerable<UIElement>
			?? Array.Empty<UIElement>());
		var flowsToIds = BuildIdList(
			(owner.GetValue(AutomationProperties.FlowsToProperty) as IEnumerable<DependencyObject>)
				?.OfType<UIElement>()
			?? Array.Empty<UIElement>());
		var flowsFromIds = BuildIdList(
			(owner.GetValue(AutomationProperties.FlowsFromProperty) as IEnumerable<DependencyObject>)
				?.OfType<UIElement>()
			?? Array.Empty<UIElement>());

		List<string>? annotationTypeNames = null;
		var annotations =
			owner.GetValue(AutomationProperties.AnnotationsProperty) as IEnumerable<AutomationAnnotation>;
		if (annotations is not null)
		{
			annotationTypeNames = new List<string>();
			foreach (var ann in annotations)
			{
				annotationTypeNames.Add(ann.Type.ToString());
			}

			if (annotationTypeNames.Count == 0)
			{
				annotationTypeNames = null;
			}
		}

		if (labeledByIds is null && describedByIds is null && controlledPeerIds is null
			&& flowsToIds is null && flowsFromIds is null && annotationTypeNames is null)
		{
			return null;
		}

		return new AccessibilityNativeRelationDetails(
			labeledByIds: labeledByIds,
			describedByIds: describedByIds,
			controlledPeerIds: controlledPeerIds,
			flowsFromIds: flowsFromIds,
			flowsToIds: flowsToIds,
			annotationTypeNames: annotationTypeNames);
	}

	private List<string>? BuildIdList(IEnumerable<UIElement> elements)
	{
		List<string>? ids = null;
		foreach (var el in elements)
		{
			if (GetElementForOwner(el) is not UnoUIAccessibilityElement nativeElement)
			{
				continue;
			}

			var id = nativeElement.AccessibilityIdentifier;
			if (!string.IsNullOrEmpty(id))
			{
				(ids ??= new List<string>()).Add(id);
			}
		}

		return ids;
	}

	// Wraps a single nullable element as a zero-or-one-element sequence.
	private static IEnumerable<UIElement> AsEnumerable(UIElement? element)
		=> element is not null ? new[] { element } : Array.Empty<UIElement>();

	private static List<AccessibilityNativeAction> BuildSupportedActions(AutomationPeer peer)
	{
		var actions = new List<AccessibilityNativeAction>();

		if (peer.IsEnabled() &&
			(peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider
				|| peer.GetPattern(PatternInterface.Toggle) is IToggleProvider
				|| peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider))
		{
			actions.Add(AccessibilityNativeAction.Activate);
		}

		if (peer.IsEnabled() &&
			peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider rv &&
			!rv.IsReadOnly)
		{
			actions.Add(AccessibilityNativeAction.Increment);
			actions.Add(AccessibilityNativeAction.Decrement);
		}

		if (peer.IsEnabled() &&
			peer.GetPattern(PatternInterface.Value) is IValueProvider { IsReadOnly: false })
		{
			actions.Add(AccessibilityNativeAction.SetValue);
		}

		if (peer.GetPattern(PatternInterface.Scroll) is IScrollProvider sp
			&& (sp.HorizontallyScrollable || sp.VerticallyScrollable))
		{
			actions.Add(AccessibilityNativeAction.ScrollForward);
			actions.Add(AccessibilityNativeAction.ScrollBackward);
		}

		if (peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider ec)
		{
			if (ec.ExpandCollapseState == ExpandCollapseState.Collapsed)
			{
				actions.Add(AccessibilityNativeAction.Expand);
			}
			else if (ec.ExpandCollapseState == ExpandCollapseState.Expanded)
			{
				actions.Add(AccessibilityNativeAction.Collapse);
			}
		}

		if (peer.GetPattern(PatternInterface.ScrollItem) is IScrollItemProvider)
		{
			actions.Add(AccessibilityNativeAction.ScrollIntoView);
		}

		if (peer.GetPattern(PatternInterface.VirtualizedItem) is IVirtualizedItemProvider)
		{
			actions.Add(AccessibilityNativeAction.Realize);
		}

		if (peer.GetPattern(PatternInterface.Window) is IWindowProvider)
		{
			actions.Add(AccessibilityNativeAction.Dismiss);
		}

		// MultipleView: ChangeView is supported when there is more than one view to switch to.
		if (peer.IsEnabled() &&
			peer.GetPattern(PatternInterface.MultipleView) is IMultipleViewProvider mvpActions)
		{
			var views = mvpActions.GetSupportedViews() ?? Array.Empty<int>();
			if (views.Length > 1)
			{
				actions.Add(AccessibilityNativeAction.ChangeView);
			}
		}

		// Transform2: zoom actions when CanZoom; absolute Zoom via hook.
		if (peer.IsEnabled() &&
			peer.GetPattern(PatternInterface.Transform2) is ITransformProvider2 t2Actions &&
			t2Actions.CanZoom)
		{
			actions.Add(AccessibilityNativeAction.ZoomIn);
			actions.Add(AccessibilityNativeAction.ZoomOut);
		}

		// Dock: advertised when the provider is present and the element is enabled.
		if (peer.IsEnabled() && peer.GetPattern(PatternInterface.Dock) is IDockProvider)
		{
			actions.Add(AccessibilityNativeAction.SetDockPosition);
		}

		// Window visual state: advertised for elements that carry IWindowProvider.
		if (peer.IsEnabled() && peer.GetPattern(PatternInterface.Window) is IWindowProvider)
		{
			actions.Add(AccessibilityNativeAction.SetWindowVisualState);
		}

		return actions;
	}

	internal string? GetLanguage(nint handle)
	{
		if (ResolvePeer(handle) is not { } peer)
		{
			return null;
		}

		var lcid = peer.GetCulture();
		if (lcid == 0)
		{
			return null;
		}

		try
		{
			return new System.Globalization.CultureInfo(lcid).Name;
		}
		catch (CultureNotFoundException ex)
		{
			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"[A11y] Ignoring invalid automation peer culture LCID {lcid}: {ex.Message}");
			}

			return null;
		}
	}

	private static string Localize(string key)
		=> NSBundle.MainBundle.GetLocalizedString(key, key, null).ToString();

	private static string GetLocalizedActionLabel(string resourceKey)
		=> ResourceAccessor.GetLocalizedStringResource(resourceKey);

	private static string GetDockActionLabel(DockPosition position)
		=> GetLocalizedActionLabel(position switch
		{
			DockPosition.Top => ResourceAccessor.SR_AccessibilityActionDockTop,
			DockPosition.Left => ResourceAccessor.SR_AccessibilityActionDockLeft,
			DockPosition.Bottom => ResourceAccessor.SR_AccessibilityActionDockBottom,
			DockPosition.Right => ResourceAccessor.SR_AccessibilityActionDockRight,
			DockPosition.Fill => ResourceAccessor.SR_AccessibilityActionDockFill,
			DockPosition.None => ResourceAccessor.SR_AccessibilityActionUndock,
			_ => ResourceAccessor.SR_AccessibilityActionUndock,
		});

	private static UIAccessibilityCustomAction CreateCustomAction(
		WeakReference<AppleUIKitAccessibility> adapterRef,
		nint handle,
		string name,
		Func<UIAccessibilityCustomAction, bool> handler)
	{
		Func<UIAccessibilityCustomAction, bool> occurrenceHandler = action => adapterRef.TryGetTarget(out var adapter)
			? adapter.WithOccurrence(handle, () => handler(action))
			: handler(action);
		return new(name, occurrenceHandler);
	}

	internal AXCustomContent[]? GetCustomContent(nint handle)
	{
		var peer = ResolvePeer(handle);
		if (peer is null)
		{
			return null;
		}

		var content = new List<AXCustomContent>();

		void Add(string label, string? value, AXCustomContentImportance importance = AXCustomContentImportance.Default)
		{
			if (string.IsNullOrEmpty(value))
			{
				return;
			}

			var item = AXCustomContent.Create(
				Localize(label),
				value);
			item.Importance = importance;
			content.Add(item);
		}

		Add("Item Type", peer.GetItemType());
		Add("Control Type", peer.GetLocalizedControlType());

		if (peer.GetPattern(PatternInterface.GridItem) is IGridItemProvider gridItemProvider)
		{
			Add("Row", (gridItemProvider.Row + 1).ToString(CultureInfo.CurrentCulture));
			Add("Column", (gridItemProvider.Column + 1).ToString(CultureInfo.CurrentCulture));
			if (gridItemProvider.RowSpan > 1)
			{
				Add("Row Span", gridItemProvider.RowSpan.ToString(CultureInfo.CurrentCulture));
			}
			if (gridItemProvider.ColumnSpan > 1)
			{
				Add("Column Span", gridItemProvider.ColumnSpan.ToString(CultureInfo.CurrentCulture));
			}
		}

		if (peer.IsRequiredForForm())
		{
			Add("Required", Localize("Yes"));
		}

		if (!peer.IsDataValidForForm())
		{
			Add(
				"Validation",
				Localize("Invalid"),
				AXCustomContentImportance.High);
		}

		var level = peer.GetLevel();
		if (level > 0)
		{
			Add("Level", level.ToString(CultureInfo.CurrentCulture));
		}

		var position = peer.GetPositionInSet();
		var size = peer.GetSizeOfSet();
		if (position > 0)
		{
			var value = size > 0
				? string.Format(CultureInfo.CurrentCulture, "{0} of {1}", position, size)
				: position.ToString(CultureInfo.CurrentCulture);
			Add("Position", value);
		}

		if (peer.GetLandmarkType() != AutomationLandmarkType.None)
		{
			Add(
				"Landmark",
				peer.GetLocalizedLandmarkType() is { Length: > 0 } localizedLandmark
					? localizedLandmark
					: peer.GetLandmarkType().ToString());
		}

		if (GetOwner(handle)?.GetValue(AutomationProperties.AnnotationsProperty) is
			IEnumerable<AutomationAnnotation> annotations)
		{
			foreach (var annotation in annotations)
			{
				Add("Annotation", annotation.Type.ToString());
			}
		}

		return content.Count > 0 ? content.ToArray() : null;
	}

	private static UIAccessibilityTrait BuildTraits(AutomationPeer peer, bool isSelected)
	{
		var traits = UIAccessibilityTrait.None;

		if (!peer.IsEnabled())
		{
			traits |= UIAccessibilityTrait.NotEnabled;
		}

		if (peer.GetHeadingLevel() != AutomationHeadingLevel.None)
		{
			traits |= UIAccessibilityTrait.Header;
		}

		// Adjustable only for writable range; read-only progress bars must not advertise this.
		if (peer.IsEnabled() &&
			peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider rv &&
			!rv.IsReadOnly)
		{
			traits |= UIAccessibilityTrait.Adjustable;
		}

		// Live regions change on their own; the trait lets VoiceOver coalesce speech for them
		// instead of interrupting on every update (capability matrix: LiveSetting -> iOS).
		if (peer.GetLiveSetting() != AutomationLiveSetting.Off)
		{
			traits |= UIAccessibilityTrait.UpdatesFrequently;
		}

		// Selected item: UIKit reads this on focused elements to announce selection state.
		if (isSelected)
		{
			traits |= UIAccessibilityTrait.Selected;
		}

		switch (peer.GetAutomationControlType())
		{
			case AutomationControlType.Button:
			case AutomationControlType.CheckBox:
			case AutomationControlType.RadioButton:
				traits |= UIAccessibilityTrait.Button;
				break;

			case AutomationControlType.Hyperlink:
				traits |= UIAccessibilityTrait.Link;
				break;

			case AutomationControlType.Image:
				traits |= UIAccessibilityTrait.Image;
				break;

			case AutomationControlType.Text:
				traits |= UIAccessibilityTrait.StaticText;
				break;

			case AutomationControlType.Header:
				traits |= UIAccessibilityTrait.Header;
				break;
		}

		return traits;
	}
}
