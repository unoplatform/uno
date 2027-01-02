#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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

namespace Uno.UI.Runtime.MacOS;

/// <summary>
/// Manages the macOS VoiceOver accessibility tree for a single Skia-rendered
/// Uno top-level window. Creates a parallel native accessibility tree
/// (UNOAccessibilityElement objects inside a per-window UNOAccessibilityContext)
/// that mirrors the XAML visual tree.
///
/// Uses the shared <see cref="AriaMapper"/> to resolve attributes from
/// automation peers, with macOS-specific attribute resolution for VoiceOver.
/// </summary>
internal sealed class MacOSAccessibility : SkiaAccessibilityBase
{
	private static readonly Dictionary<nint, MacOSAccessibility> _byWindow = new();

	private nint _windowHandle;
	private bool _accessibilityTreeInitialized;
	private bool _clientRequestedTree;
	private bool _isCreatingAOM;
	private nint _activeModalHandle;
	private nint _modalTriggerHandle;
	private WeakReference<UIElement>? _rootElement;

	// Detach actions for the ContentDialogs whose Opened/Closed events drive the modal state. A dialog re-enters the
	// tree on every show, so it must be subscribed only once; weak so a closed dialog is not kept alive.
	private readonly ConditionalWeakTable<ContentDialog, Action> _trackedDialogs = new();

	/// <summary>
	/// Registers the process-wide native callbacks. Must be called once from
	/// <c>MacOSHost</c> static construction before any window is created.
	/// </summary>
	internal static unsafe void RegisterCallbacks()
	{
		NativeUno.uno_accessibility_set_callbacks(&OnNativeInvoke, &OnNativeFocus);
		NativeUno.uno_accessibility_set_range_callbacks(&OnNativeIncrement, &OnNativeDecrement);
		NativeUno.uno_accessibility_set_expand_collapse_callback(&OnNativeExpandCollapse);
		NativeUno.uno_accessibility_set_text_callbacks(&OnNativeSetText, &OnNativeSetSelection);
		NativeUno.uno_accessibility_set_tree_requested_callback(&OnNativeTreeRequested);
	}

	internal MacOSAccessibility(nint windowHandle)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"Initializing {nameof(MacOSAccessibility)} for window 0x{windowHandle:X}");
		}

		_windowHandle = windowHandle;
		NativeUno.uno_accessibility_init_context(_windowHandle);
		_byWindow[windowHandle] = this;
	}

	internal nint WindowHandle => _windowHandle;

	/// <summary>Provides the window's root element when an accessibility client asks for the tree.</summary>
	internal Func<UIElement?>? RootElementProvider { get; set; }

	/// <remarks>
	/// Only true once an accessibility client (VoiceOver, Switch Control, Accessibility Inspector, UI automation) has
	/// queried this window: until then the native tree is neither built nor kept in sync, which would otherwise cost
	/// native calls for every moved or resized visual in every app.
	/// </remarks>
	public override bool IsAccessibilityEnabled => !IsDisposed && _windowHandle != nint.Zero && _clientRequestedTree;

	// Called from native code the first time an accessibility client queries the window, before the native side
	// answers: the tree is built synchronously so that first query already sees it.
	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnNativeTreeRequested(nint window)
	{
		try
		{
			if (_byWindow.TryGetValue(window, out var accessibility) && !accessibility.IsDisposed)
			{
				accessibility._clientRequestedTree = true;
				AccessibilityRouter.EnsureTreeNotifications();
				if (accessibility.RootElementProvider?.Invoke() is { } rootElement)
				{
					accessibility.BuildTree(rootElement);
				}
			}
		}
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSAccessibility));
		}
	}

	// Called from native code when VoiceOver triggers a press action on an element.
	// The GCHandle target carries the UIElement directly so there's no per-instance
	// ambiguity — the handle intptr is unique across all open windows.
	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnNativeInvoke(nint handle)
	{
		if (handle == nint.Zero)
		{
			return;
		}

		try
		{
			if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
			{
				if (owner is Control { IsEnabled: false })
				{
					return;
				}

				var peer = owner.GetOrCreateAutomationPeer();
				if (peer is IInvokeProvider invokeProvider)
				{
					invokeProvider.Invoke();
				}
				else if (peer is IToggleProvider toggleProvider)
				{
					toggleProvider.Toggle();
				}
				else if (peer is IExpandCollapseProvider expandCollapseProvider)
				{
					if (expandCollapseProvider.ExpandCollapseState == ExpandCollapseState.Collapsed)
					{
						expandCollapseProvider.Expand();
					}
					else
					{
						expandCollapseProvider.Collapse();
					}
				}
				else if (peer is ISelectionItemProvider selectionItemProvider)
				{
					selectionItemProvider.Select();
				}
			}
		}
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSAccessibility));
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnNativeFocus(nint handle)
	{
		if (handle == nint.Zero)
		{
			return;
		}

		try
		{
			if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
			{
				if (owner is Control control)
				{
					control.Focus(FocusState.Programmatic);
				}
			}
		}
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSAccessibility));
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnNativeIncrement(nint handle)
	{
		if (handle == nint.Zero)
		{
			return;
		}

		try
		{
			if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
			{
				if (owner is Control { IsEnabled: false })
				{
					return;
				}

				var peer = owner.GetOrCreateAutomationPeer();
				if (peer is IRangeValueProvider rangeProvider && !rangeProvider.IsReadOnly)
				{
					var newValue = Math.Min(rangeProvider.Value + rangeProvider.SmallChange, rangeProvider.Maximum);
					rangeProvider.SetValue(newValue);
				}
			}
		}
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSAccessibility));
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnNativeDecrement(nint handle)
	{
		if (handle == nint.Zero)
		{
			return;
		}

		try
		{
			if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
			{
				if (owner is Control { IsEnabled: false })
				{
					return;
				}

				var peer = owner.GetOrCreateAutomationPeer();
				if (peer is IRangeValueProvider rangeProvider && !rangeProvider.IsReadOnly)
				{
					var newValue = Math.Max(rangeProvider.Value - rangeProvider.SmallChange, rangeProvider.Minimum);
					rangeProvider.SetValue(newValue);
				}
			}
		}
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSAccessibility));
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnNativeExpandCollapse(nint handle)
	{
		if (handle == nint.Zero)
		{
			return;
		}

		try
		{
			if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
			{
				var peer = owner.GetOrCreateAutomationPeer();
				if (peer is IExpandCollapseProvider expandCollapseProvider)
				{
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
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSAccessibility));
		}
	}

	// The bits of the native set-text callback's flags (UNOAccessibility.h).
	private const int NativeSetTextSelectionIsBackward = 1;
	private const int NativeSetTextIsValueSet = 2;

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnNativeSetText(
		nint handle,
		nint valuePtr,
		int selectionStart,
		int selectionEnd,
		int flags)
	{
		if (handle == nint.Zero || valuePtr == nint.Zero)
		{
			return;
		}

		try
		{
			var value = Marshal.PtrToStringUTF8(valuePtr);
			if (value != null &&
				GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
			{
				if (owner is RichEditBox richEditBox)
				{
					richEditBox.ApplyAccessibilityTextInput(
						value,
						selectionStart,
						selectionEnd,
						(flags & NativeSetTextSelectionIsBackward) != 0);
				}
				else if ((flags & NativeSetTextIsValueSet) == 0 && owner is ITextBoxHost { Core: { } core })
				{
					// A selected-text replacement, such as dictation, is user input, so MaxLength applies.
					if (!core.ApplyAccessibilityTextInput(value, selectionStart, selectionEnd))
					{
						ResyncNativeText(owner);
					}
				}
				else
				{
					// Setting the whole value is like UI Automation's SetValue: the peer refuses a value longer than MaxLength.
					var peer = owner.GetOrCreateAutomationPeer();
					if (peer?.GetPattern(PatternInterface.Value) is IValueProvider valueProvider &&
						!valueProvider.IsReadOnly)
					{
						try
						{
							valueProvider.SetValue(value);
						}
						catch (InvalidOperationException) when (owner is ITextBoxHost)
						{
							ResyncNativeText(owner);
							return;
						}

						if (owner is TextBox textBox)
						{
							var start = Math.Clamp(selectionStart, 0, textBox.Text.Length);
							var end = Math.Clamp(selectionEnd, start, textBox.Text.Length);
							textBox.Select(start, end - start);
						}
					}
				}
			}
		}
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSAccessibility));
		}
	}

	// After a refused edit, shows the native element the text again through the shared text sync, which hides a password.
	private static void ResyncNativeText(UIElement owner)
		=> (AccessibilityRouter.Resolve(owner) as MacOSAccessibility)?.ResyncTextValue(owner);

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnNativeSetSelection(
		nint handle,
		int selectionStart,
		int selectionEnd,
		int selectionIsBackward)
	{
		if (handle == nint.Zero)
		{
			return;
		}

		try
		{
			if (GCHandle.FromIntPtr(handle).Target is ContainerVisual { Owner.Target: UIElement owner })
			{
				if (owner is RichEditBox richEditBox)
				{
					richEditBox.ApplyAccessibilitySelection(
						selectionStart,
						selectionEnd,
						selectionIsBackward != 0);
				}
				else if (owner is TextBox { IsReadOnly: false } textBox)
				{
					var start = Math.Clamp(selectionStart, 0, textBox.Text.Length);
					var end = Math.Clamp(selectionEnd, start, textBox.Text.Length);
					textBox.Select(start, end - start);
				}
			}
		}
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSAccessibility));
		}
	}

	/// <summary>
	/// Builds the initial accessibility tree for this window. Called by the
	/// host wrapper after the root <see cref="UIElement"/> is set.
	/// </summary>
	internal void BuildTree(UIElement rootElement)
	{
		if (_accessibilityTreeInitialized || !IsAccessibilityEnabled)
		{
			return;
		}

		_rootElement = new(rootElement);
		_accessibilityTreeInitialized = true;
		InitializeAccessibilityTree(rootElement);
		NativeUno.uno_accessibility_post_layout_changed(_windowHandle);

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"Accessibility tree initialized for window 0x{_windowHandle:X}");
		}
	}

	private void InitializeAccessibilityTree(UIElement rootElement)
	{
		if (!IsAccessibilityEnabled)
		{
			return;
		}

		_isCreatingAOM = true;
		try
		{
			CreateAOM(rootElement);
		}
		finally
		{
			_isCreatingAOM = false;
		}

		// Focus changes are only pushed while the tree exists. Like WinUI's CUIAWindow::GetFocus, take the
		// current focus from the FocusManager so an element focused before the first query is reported.
		if (rootElement.XamlRoot is { } xamlRoot && FocusManager.GetFocusedElement(xamlRoot) is UIElement focusedElement)
		{
			SetNativeFocus(focusedElement.Visual.Handle);
			TrackFocusedElement(focusedElement);
		}

		Control.OnIsFocusableChangedCallback = UpdateIsFocusable;
	}

	private static Vector3 GetAbsoluteOffset(Visual visual)
	{
		var x = 0f;
		var y = 0f;
		var current = visual;
		while (current is not null)
		{
			var offset = current.GetTotalOffset();
			x += offset.X;
			y += offset.Y;
			current = current.Parent;
		}
		return new Vector3(x, y, 0);
	}

	/// <summary>
	/// The element a new accessibility element belongs under: elements hidden from accessibility (<see cref="AccessibilityView.Raw"/>) are never part of the
	/// native tree (the tree is built through them), so the nearest ancestor that is not hidden is the parent.
	/// </summary>
	private static UIElement ResolveAccessibilityParent(UIElement parent, ref int? index)
	{
		var resolved = parent;
		while (AutomationProperties.GetAccessibilityView(resolved) == AccessibilityView.Raw
			&& Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(resolved) is UIElement grandParent)
		{
			resolved = grandParent;
			// The position among the children of a hidden container means nothing among those of the ancestor.
			index = null;
		}

		return resolved;
	}

	protected override void OnChildAdded(UIElement parent, UIElement child, int? index)
	{
		if (_accessibilityTreeInitialized && !_isCreatingAOM)
		{
			if (!parent.IsActiveInVisualTree)
			{
				return;
			}

			parent = ResolveAccessibilityParent(parent, ref index);

			try
			{
				var accessibilityView = AutomationProperties.GetAccessibilityView(child);
				if (accessibilityView == AccessibilityView.Raw)
				{
					foreach (var childChild in child.GetChildren())
					{
						OnChildAdded(parent, childChild, null);
					}
					return;
				}

				AddAccessibilityElement(parent.Visual.Handle, child, index);
				TryRegisterModalDialog(child);
				QueueChildrenChanged();
				foreach (var childChild in child.GetChildren())
				{
					OnChildAdded(child, childChild, null);
				}
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"Failed to add accessibility element for {child}: {e.Message}");
				}
			}
		}
	}

	protected override void OnChildRemoved(UIElement parent, UIElement child)
	{
		if (_accessibilityTreeInitialized && !_isCreatingAOM)
		{
			int? index = null;
			parent = ResolveAccessibilityParent(parent, ref index);

			var accessibilityView = AutomationProperties.GetAccessibilityView(child);
			if (accessibilityView == AccessibilityView.Raw)
			{
				foreach (var childChild in child.GetChildren())
				{
					OnChildRemoved(parent, childChild);
				}
				return;
			}

			NativeUno.uno_accessibility_remove_element(_windowHandle, parent.Visual.Handle, child.Visual.Handle);
			QueueChildrenChanged();
		}
	}

	private bool _childrenChangedPostQueued;

	/// <summary>
	/// Coalesces a VoiceOver structural-refresh notification (NSAccessibilityCreatedNotification on
	/// the window, via <c>uno_accessibility_post_children_changed</c>) after direct tree mutations.
	/// <see cref="OnChildAdded"/>/<see cref="OnChildRemoved"/> recurse over subtrees, so many
	/// mutations collapse into a single post per UI tick, mirroring Win32's coalesced StructureChanged
	/// flush. Without this, VoiceOver never learns that a dynamically added/removed element entered or
	/// left the tree (MAC-03).
	/// </summary>
	private void QueueChildrenChanged()
	{
		if (_childrenChangedPostQueued || !IsAccessibilityEnabled)
		{
			return;
		}

		_childrenChangedPostQueued = true;
		NativeDispatcher.Main.Enqueue(() =>
		{
			_childrenChangedPostQueued = false;
			if (IsAccessibilityEnabled)
			{
				NativeUno.uno_accessibility_post_children_changed(_windowHandle);
			}
		}, NativeDispatcherPriority.Normal);
	}

	protected override void OnSizeOrOffsetChanged(Visual visual)
	{
		if (IsAccessibilityEnabled && _accessibilityTreeInitialized
			&& visual is ContainerVisual containerVisual
			&& containerVisual.Owner?.Target is UIElement owner
			&& owner.IsActiveInVisualTree)
		{
			if (!visual.IsVisible)
			{
				NativeUno.uno_accessibility_update_visibility(containerVisual.Handle, false);
			}
			else
			{
				var totalOffset = GetAbsoluteOffset(visual);
				NativeUno.uno_accessibility_update_frame(
					containerVisual.Handle,
					containerVisual.Size.X, containerVisual.Size.Y,
					totalOffset.X, totalOffset.Y);
				NativeUno.uno_accessibility_update_visibility(containerVisual.Handle, true);
			}
		}
	}

	private void UpdateIsFocusable(Control control, bool isFocusable)
	{
		if (!_accessibilityTreeInitialized)
		{
			return;
		}

		NativeUno.uno_accessibility_update_focusable(
			control.Visual.Handle,
			IsAccessibilityFocusable(control, isFocusable));
	}

	internal void CreateAOM(UIElement rootElement)
	{
		Debug.Assert(IsAccessibilityEnabled);

		var rootHandle = rootElement.Visual.Handle;
		var totalOffset = GetAbsoluteOffset(rootElement.Visual);
		var peer = rootElement.GetOrCreateAutomationPeer();
		var role = peer != null ? ResolveRole(peer, rootElement) : null;
		var label = peer != null ? ResolveLabel(peer) : null;

		NativeUno.uno_accessibility_add_element(
			_windowHandle,
			nint.Zero, rootHandle, -1,
			rootElement.Visual.Size.X, rootElement.Visual.Size.Y,
			totalOffset.X, totalOffset.Y,
			role, label,
			IsAccessibilityFocusable(rootElement, rootElement.IsFocusable),
			true);

		if (peer != null)
		{
			ApplyAttributes(rootHandle, peer, rootElement);
		}

		foreach (var child in rootElement.GetChildren())
		{
			BuildAccessibilityTreeRecursive(rootHandle, child);
		}
	}

	private void BuildAccessibilityTreeRecursive(nint parentHandle, UIElement child)
	{
		Debug.Assert(IsAccessibilityEnabled);

		var accessibilityView = AutomationProperties.GetAccessibilityView(child);
		if (accessibilityView == AccessibilityView.Raw)
		{
			foreach (var childChild in child.GetChildren())
			{
				BuildAccessibilityTreeRecursive(parentHandle, childChild);
			}
			return;
		}

		var handle = child.Visual.Handle;
		AddAccessibilityElement(parentHandle, child, null);
		TryRegisterModalDialog(child);
		foreach (var childChild in child.GetChildren())
		{
			BuildAccessibilityTreeRecursive(handle, childChild);
		}
	}

	private void AddAccessibilityElement(nint parentHandle, UIElement child, int? index)
	{
		var totalOffset = GetAbsoluteOffset(child.Visual);
		var peer = child.GetOrCreateAutomationPeer();
		var isFocusable = IsAccessibilityFocusable(child, child.IsFocusable);

		string? role = null;
		string? label = null;

		if (peer != null)
		{
			try
			{
				role = ResolveRole(peer, child);
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().Warn($"[A11y] Failed to resolve role for {child.GetType().Name} handle={child.Visual.Handle}: {e.Message}");
				}
			}

			if (role == null && this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[A11y] No role resolved for {child.GetType().Name} handle={child.Visual.Handle} peer={peer.GetType().Name} — will default to group in native layer");
			}

			try
			{
				label = ResolveLabel(peer);
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().Warn($"[A11y] Failed to resolve label for {child.GetType().Name} handle={child.Visual.Handle}: {e.Message}");
				}
			}
		}

		NativeUno.uno_accessibility_add_element(
			_windowHandle,
			parentHandle, child.Visual.Handle,
			index ?? -1,
			child.Visual.Size.X, child.Visual.Size.Y,
			totalOffset.X, totalOffset.Y,
			role, label,
			isFocusable,
			child.Visual.IsVisible);

		if (peer != null)
		{
			try
			{
				ApplyAttributes(child.Visual.Handle, peer, child);
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"Failed to apply accessibility attributes for {child}: {e.Message}");
				}
			}
		}

		if (child is Control control)
		{
			NativeUno.uno_accessibility_update_enabled(child.Visual.Handle, control.IsEnabled);
		}

		if (peer != null)
		{
			var liveSetting = AutomationProperties.GetLiveSetting(child);
			if (liveSetting != AutomationLiveSetting.Off)
			{
				NativeUno.uno_accessibility_post_live_region_created(child.Visual.Handle);
			}
		}
	}

	private static void ApplyAttributes(nint handle, AutomationPeer peer, UIElement? owner = null)
	{
		var attributes = AriaMapper.GetAriaAttributes(peer);

		var automationId = peer.GetAutomationId();
		// AutomationProperties.AutomationId → NSAccessibility accessibilityIdentifier, so
		// XCUITest / Appium can locate the element (parity with the WASM xamlautomationid).
		NativeUno.uno_accessibility_update_identifier(handle, string.IsNullOrEmpty(automationId) ? null : automationId);

		if (!string.IsNullOrEmpty(attributes.Description))
		{
			NativeUno.uno_accessibility_update_help(handle, attributes.Description);
		}

		if (peer is FrameworkElementAutomationPeer feap)
		{
			if (feap.Owner is TextBox tb && !string.IsNullOrEmpty(tb.Header?.ToString()) && !string.IsNullOrEmpty(tb.PlaceholderText))
			{
				NativeUno.uno_accessibility_update_description(handle, tb.PlaceholderText);
			}
			else if (feap.Owner is PasswordBox pb && !string.IsNullOrEmpty(pb.Header?.ToString()) && !string.IsNullOrEmpty(pb.PlaceholderText))
			{
				NativeUno.uno_accessibility_update_description(handle, pb.PlaceholderText);
			}
			else if (feap.Owner is RichEditBox reb && !string.IsNullOrEmpty(reb.Header?.ToString()) && !string.IsNullOrEmpty(reb.PlaceholderText))
			{
				NativeUno.uno_accessibility_update_description(handle, reb.PlaceholderText);
			}
		}

		if (!string.IsNullOrEmpty(attributes.RoleDescription))
		{
			NativeUno.uno_accessibility_update_role_description(handle, attributes.RoleDescription);
		}

		if (attributes.Level is > 0)
		{
			NativeUno.uno_accessibility_update_heading_level(handle, attributes.Level.Value);
		}

		if (peer.IsPassword())
		{
			NativeUno.uno_accessibility_update_is_password(handle, true);
		}

		if (owner is RichEditBox richEditBox)
		{
			NativeUno.uno_accessibility_update_value(handle, richEditBox.GetAccessibilityText());
			NativeUno.uno_accessibility_update_read_only(handle, richEditBox.IsReadOnly);
			richEditBox.GetAccessibilitySelection(
				out var selectionStart,
				out var selectionEnd,
				out var selectionIsBackward);
			NativeUno.uno_accessibility_update_selection(
				handle,
				selectionStart,
				selectionEnd - selectionStart,
				selectionIsBackward);
		}

		if (owner is ComboBox comboBox && peer.GetPattern(PatternInterface.Value) is not IValueProvider)
		{
			var selectedValue = FrameworkElement.GetStringFromObject(comboBox.SelectionBoxItem);
			if (!string.IsNullOrEmpty(selectedValue))
			{
				NativeUno.uno_accessibility_update_value(handle, selectedValue);
			}
		}

		if (peer.GetPattern(PatternInterface.Value) is IValueProvider vp)
		{
			NativeUno.uno_accessibility_update_read_only(handle, vp.IsReadOnly);
		}

		if (attributes.Required)
		{
			NativeUno.uno_accessibility_update_required(handle, true);
		}

		if (attributes.Checked != null)
		{
			NativeUno.uno_accessibility_update_value(handle, ConvertCheckedToNativeValue(attributes.Checked));
		}

		if (attributes.ValueNow != null)
		{
			NativeUno.uno_accessibility_update_has_range_value(handle, true);
			NativeUno.uno_accessibility_update_value(handle, attributes.ValueNow.Value.ToString("G", CultureInfo.InvariantCulture));
			if (attributes.ValueMin != null && attributes.ValueMax != null)
			{
				NativeUno.uno_accessibility_update_range_bounds(handle, attributes.ValueMin.Value, attributes.ValueMax.Value);
			}
		}

		if (attributes.ValueNow == null && attributes.Checked == null &&
			peer.GetPattern(PatternInterface.Value) is IValueProvider valueProvider &&
			valueProvider.Value != null)
		{
			NativeUno.uno_accessibility_update_value(handle, valueProvider.Value);
		}

		if (attributes.Expanded != null)
		{
			NativeUno.uno_accessibility_update_expand_collapse(handle, true, attributes.Expanded.Value);
		}

		if (attributes.Selected != null)
		{
			NativeUno.uno_accessibility_update_selected(handle, attributes.Selected.Value);
		}

		if (attributes.PositionInSet is > 0)
		{
			NativeUno.uno_accessibility_update_position_in_set(handle,
				attributes.PositionInSet.Value,
				attributes.SizeOfSet ?? 0);
		}

		if (!string.IsNullOrEmpty(attributes.LandmarkRole))
		{
			NativeUno.uno_accessibility_update_landmark(handle, attributes.LandmarkRole);
		}

		if (attributes.Disabled)
		{
			NativeUno.uno_accessibility_update_enabled(handle, false);
		}
	}

	private static string ConvertCheckedToNativeValue(string ariaChecked) => ariaChecked switch
	{
		"true" => "1",
		"false" => "0",
		"mixed" => "mixed",
		_ => "0",
	};

	protected override string? ResolveRole(AutomationPeer peer, UIElement owner)
	{
		var controlType = peer.GetAutomationControlType();

		if (owner is ContentDialog || peer.IsDialog())
		{
			return "dialog";
		}

		if (owner is ComboBoxItem or ListBoxItem or ListViewItem or GridViewItem)
		{
			return "option";
		}

		if (controlType == AutomationControlType.Button && owner is ToggleSwitch)
		{
			return "switch";
		}

		if (controlType == AutomationControlType.Text)
		{
			return "text";
		}

		if (controlType == AutomationControlType.Edit && owner is RichEditBox)
		{
			return "textarea";
		}

		if (controlType == AutomationControlType.Edit && owner is TextBox textBox && textBox.AcceptsReturn)
		{
			return "textarea";
		}

		return base.ResolveRole(peer, owner);
	}

	private new static string? ResolveLabel(AutomationPeer peer)
	{
		var label = AriaMapper.ResolveLabel(peer);
		if (!string.IsNullOrEmpty(label))
		{
			return label;
		}

		if (peer is FrameworkElementAutomationPeer frameworkPeer)
		{
			var owner = frameworkPeer.Owner;

			if (owner is TextBox textBox)
			{
				var header = textBox.Header?.ToString();
				if (!string.IsNullOrEmpty(header))
				{
					return header;
				}

				if (!string.IsNullOrEmpty(textBox.PlaceholderText))
				{
					return textBox.PlaceholderText;
				}
			}
			else if (owner is PasswordBox passwordBox)
			{
				var header = passwordBox.Header?.ToString();
				if (!string.IsNullOrEmpty(header))
				{
					return header;
				}

				if (!string.IsNullOrEmpty(passwordBox.PlaceholderText))
				{
					return passwordBox.PlaceholderText;
				}
			}
			else if (owner is ComboBox comboBox)
			{
				var header = comboBox.Header?.ToString();
				if (!string.IsNullOrEmpty(header))
				{
					return header;
				}
			}
		}

		return label;
	}

	// Platform-specific property update implementations (called from SkiaAccessibilityBase routing)

	protected override void UpdateName(nint handle, AutomationPeer peer, string? label)
		=> NativeUno.uno_accessibility_update_label(handle, label);

	protected override void UpdateToggleState(nint handle, AutomationPeer peer, ToggleState newState)
	{
		var ariaChecked = AriaMapper.ConvertToggleStateToAriaChecked(newState);
		NativeUno.uno_accessibility_update_value(handle, ConvertCheckedToNativeValue(ariaChecked));
	}

	protected override void UpdateRangeValue(nint handle, AutomationPeer peer, double value)
		=> NativeUno.uno_accessibility_update_value(handle, value.ToString("G", CultureInfo.InvariantCulture));

	protected override void UpdateRangeBounds(nint handle, double min, double max)
		=> NativeUno.uno_accessibility_update_range_bounds(handle, min, max);

	protected override void UpdateTextValue(nint handle, string? value)
		=> NativeUno.uno_accessibility_update_value(handle, value);

	protected override void UpdateExpandCollapseState(nint handle, bool isExpanded)
		=> NativeUno.uno_accessibility_update_expand_collapse(handle, true, isExpanded);

	protected override void UpdateEnabled(nint handle, bool enabled)
		=> NativeUno.uno_accessibility_update_enabled(handle, enabled);

	protected override void UpdateSelected(nint handle, bool selected)
		=> NativeUno.uno_accessibility_update_selected(handle, selected);

	protected override void UpdateHelpText(nint handle, string? helpText)
		=> NativeUno.uno_accessibility_update_help(handle, helpText);

	protected override void UpdateHeadingLevel(nint handle, int level)
		=> NativeUno.uno_accessibility_update_heading_level(handle, level);

	protected override void UpdateLandmark(nint handle, string? landmarkRole)
		=> NativeUno.uno_accessibility_update_landmark(handle, landmarkRole);

	protected override void UpdateRoleDescription(nint handle, string? roleDescription)
		=> NativeUno.uno_accessibility_update_role_description(handle, roleDescription);

	protected override void UpdateIsReadOnly(nint handle, bool isReadOnly)
		=> NativeUno.uno_accessibility_update_read_only(handle, isReadOnly);

	protected override void UpdateFocusable(nint handle, bool focusable)
		=> NativeUno.uno_accessibility_update_focusable(handle, focusable);

	protected override void UpdateIsOffscreen(nint handle, bool isOffscreen)
		=> NativeUno.uno_accessibility_update_visibility(handle, !isOffscreen);

	public override void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
	{
		if (!_accessibilityTreeInitialized)
		{
			return;
		}

		var sourcePeer = peer;
		peer = peer.ResolveProviderPeer(resolveEventsSource: true);

		base.NotifyAutomationEvent(sourcePeer, eventId);

		switch (eventId)
		{
			case AutomationEvents.InvokePatternOnInvoked when TryGetPeerOwner(peer, sourcePeer, out _):
			case AutomationEvents.SelectionItemPatternOnElementSelected when TryGetPeerOwner(peer, sourcePeer, out _):
			case AutomationEvents.SelectionPatternOnInvalidated:
				NativeUno.uno_accessibility_post_layout_changed(_windowHandle);
				break;

			case AutomationEvents.TextPatternOnTextSelectionChanged when TryGetPeerOwner(peer, sourcePeer, out var textElement):
				if (textElement is ITextBoxHost { Core: { } textBox })
				{
					NativeUno.uno_accessibility_update_selection(
						textElement.Visual.Handle,
						textBox.SelectionStart,
						textBox.SelectionLength,
						false);
				}
				else if (textElement is RichEditBox richEditBox)
				{
					richEditBox.GetAccessibilitySelection(
						out var selectionStart,
						out var selectionEnd,
						out var selectionIsBackward);
					NativeUno.uno_accessibility_update_selection(
						textElement.Visual.Handle,
						selectionStart,
						selectionEnd - selectionStart,
						selectionIsBackward);
				}
				break;

			case AutomationEvents.LiveRegionChanged when TryGetPeerOwner(peer, sourcePeer, out var liveElement):
				if (_activeModalHandle != nint.Zero && !IsDescendantOf(liveElement, _activeModalHandle))
				{
					break;
				}

				NativeUno.uno_accessibility_post_live_region_changed(liveElement.Visual.Handle);
				break;
		}
	}

	protected override void OnTextControlStateChanged(UIElement element)
	{
		if (element is not RichEditBox richEditBox || !_accessibilityTreeInitialized)
		{
			return;
		}

		NativeUno.uno_accessibility_update_value(element.Visual.Handle, richEditBox.GetAccessibilityText());
		NativeUno.uno_accessibility_update_read_only(element.Visual.Handle, richEditBox.IsReadOnly);
		richEditBox.GetAccessibilitySelection(
			out var selectionStart,
			out var selectionEnd,
			out var selectionIsBackward);
		NativeUno.uno_accessibility_update_selection(
			element.Visual.Handle,
			selectionStart,
			selectionEnd - selectionStart,
			selectionIsBackward);
	}

	protected override void SetNativeFocus(nint handle)
		=> NativeUno.uno_accessibility_set_focused(handle);

	protected override void OnAccessibilityViewChanged(
		UIElement element,
		AccessibilityView oldValue,
		AccessibilityView newValue)
	{
		if (!_accessibilityTreeInitialized ||
			_rootElement is null ||
			!_rootElement.TryGetTarget(out var rootElement))
		{
			return;
		}

		NativeUno.uno_accessibility_init_context(_windowHandle);
		InitializeAccessibilityTree(rootElement);
		NativeUno.uno_accessibility_post_children_changed(_windowHandle);
	}

	protected override void OnNativeStructureChanged()
		=> NativeUno.uno_accessibility_post_children_changed(_windowHandle);

	protected override void AnnounceOnPlatform(string text, bool assertive)
		=> NativeDispatcher.Main.Enqueue(() =>
		{
			if (!IsDisposed)
			{
				NativeUno.uno_accessibility_announce(_windowHandle, text, assertive);
			}
		});

	protected override void DisposeCore()
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"[A11y] Disposing MacOSAccessibility for window 0x{_windowHandle:X}");
		}

		// Destroy the native per-window context BEFORE MacOSWindowNative.Handle
		// is cleared to zero (order matters — research Decision 6). Pending
		// VoiceOver queries then observe a detached element rather than following
		// a stale context back-pointer.
		var windowHandle = _windowHandle;
		_byWindow.Remove(windowHandle);
		_windowHandle = nint.Zero;
		_accessibilityTreeInitialized = false;
		_rootElement = null;
		_activeModalHandle = nint.Zero;
		_modalTriggerHandle = nint.Zero;

		foreach (var (_, detach) in _trackedDialogs)
		{
			detach();
		}
		_trackedDialogs.Clear();

		if (windowHandle != nint.Zero)
		{
			try
			{
				NativeUno.uno_accessibility_destroy_context(windowHandle);
			}
			catch (Exception ex)
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"[A11y] uno_accessibility_destroy_context failed: {ex.Message}");
				}
			}
		}
	}

	// Modal dialog support: ContentDialog gets modal focus trapping for VoiceOver.

	private void TryRegisterModalDialog(UIElement element)
	{
		if (element is ContentDialog dialog && !_trackedDialogs.TryGetValue(dialog, out _))
		{
			void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
			{
				if (!IsAccessibilityEnabled)
				{
					return;
				}

				_modalTriggerHandle = TrackedFocusedElement?.Visual.Handle ?? nint.Zero;
				_activeModalHandle = dialog.Visual.Handle;

				NativeUno.uno_accessibility_update_role(dialog.Visual.Handle, "dialog");
				NativeUno.uno_accessibility_update_modal(dialog.Visual.Handle, true);

				var dialogPeer = dialog.GetOrCreateAutomationPeer();
				var dialogTitle = dialogPeer?.GetName();
				if (!string.IsNullOrEmpty(dialogTitle))
				{
					AnnounceAssertive(dialogTitle);
				}
			}

			void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
			{
				if (!IsAccessibilityEnabled)
				{
					return;
				}

				NativeUno.uno_accessibility_update_modal(dialog.Visual.Handle, false);

				if (_modalTriggerHandle != nint.Zero)
				{
					NativeUno.uno_accessibility_set_focused(_modalTriggerHandle);
				}
				else if (_rootElement is not null && _rootElement.TryGetTarget(out var rootElement))
				{
					var firstFocusable = FindFirstFocusableChild(rootElement);
					if (firstFocusable is not null)
					{
						NativeUno.uno_accessibility_set_focused(firstFocusable.Visual.Handle);
					}
				}

				_activeModalHandle = nint.Zero;
				_modalTriggerHandle = nint.Zero;

				ResetAnnouncementTracking();
			}

			dialog.Opened += OnOpened;
			dialog.Closed += OnClosed;
			_trackedDialogs.AddOrUpdate(dialog, () =>
			{
				dialog.Opened -= OnOpened;
				dialog.Closed -= OnClosed;
			});
		}
	}
}
