#nullable enable

using System;
using System.Runtime.InteropServices.JavaScript;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Uno.Foundation.Logging;

namespace Uno.UI.Runtime;

/// <summary>
/// Bidirectional bridge between XAML FocusManager and browser document.activeElement.
/// Prevents infinite loops with IsSyncing guard and implements roving tabindex.
/// Resolves focus requests to the nearest semantic DOM element before calling into JS.
/// </summary>
internal sealed partial class FocusSynchronizer
{
	private readonly WebAssemblyAccessibility _accessibility;
	private IntPtr _currentFocusedHandle;
	private IntPtr _previousFocusedHandle;
	private bool _isSyncing;
	private WeakReference<UIElement>? _mirroredFocusElement;

	/// <summary>
	/// Gets whether a focus synchronization operation is in progress.
	/// Used to prevent infinite XAML-browser focus loops.
	/// </summary>
	internal bool IsSyncing => _isSyncing;

	/// <summary>
	/// Gets the handle of the currently focused semantic element.
	/// </summary>
	internal IntPtr CurrentFocusedHandle => _currentFocusedHandle;

	/// <summary>
	/// Initializes a new FocusSynchronizer with a reference to the accessibility system
	/// for semantic tree resolution.
	/// </summary>
	internal FocusSynchronizer(WebAssemblyAccessibility accessibility)
	{
		_accessibility = accessibility;
	}

	/// <summary>
	/// Initializes the focus synchronizer by subscribing to FocusManager events.
	/// </summary>
	internal void Initialize()
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug("[A11y] FocusSynchronizer.Initialize: subscribing to FocusManager.GotFocus and LostFocus");
		}
		FocusManager.GotFocus += OnXamlGotFocus;
		FocusManager.LostFocus += OnXamlLostFocus;

		// GotFocus won't fire for an element that is already focused when accessibility is
		// enabled. Perform an initial sync so the semantic element receives DOM focus and
		// any active native overlay (e.g. the hidden <input> used by TextBox) is detached.
		SyncInitialFocus();
	}

	/// <summary>
	/// Undoes <see cref="Initialize"/> when accessibility is disabled.
	/// </summary>
	internal void Uninitialize()
	{
		FocusManager.GotFocus -= OnXamlGotFocus;
		FocusManager.LostFocus -= OnXamlLostFocus;
		UntrackFocusedElement();
		_currentFocusedHandle = IntPtr.Zero;
		_previousFocusedHandle = IntPtr.Zero;
		_isSyncing = false;
		_mirroredFocusElement = null;
	}

	/// <summary>
	/// Records whether the latest XAML focus change was mirrored to browser focus as it happened
	/// (AutomationFocusChanged is raised synchronously), or null when it was not.
	/// </summary>
	internal void OnFocusChangeMirrored(UIElement? element)
		=> _mirroredFocusElement = element is null ? null : new WeakReference<UIElement>(element);

	/// <summary>
	/// Syncs the currently-focused XAML element to the semantic DOM on first initialization.
	/// This handles the case where a control (e.g. TextBox) was focused before accessibility
	/// was enabled, so the GotFocus subscription above won't fire retroactively.
	/// </summary>
	private void SyncInitialFocus()
	{
		try
		{
			var xamlRoot = WebAssemblyWindowWrapper.Instance?.XamlRoot;
			if (xamlRoot is null)
			{
				return;
			}

			if (FocusManager.GetFocusedElement(xamlRoot) is not UIElement focusedElement)
			{
				return;
			}

			if (Uno.UI.Xaml.Core.VisualTree.GetFocusManagerForElement(focusedElement)?.IsNativeElementFocusOwner(focusedElement) == true)
			{
				// A hosted native element inside it holds browser focus: don't pull focus back to the semantic DOM.
				TrackFocusedElement(focusedElement);
				return;
			}

			var semanticHandle = _accessibility.ResolveToSemanticHandle(focusedElement);
			if (semanticHandle == IntPtr.Zero)
			{
				return;
			}

			// If a TextBox was focused before accessibility was enabled the hidden native
			// <input> overlay is still active. Detach it so the semantic <input> owns input.
			if (focusedElement is ITextBoxHost)
			{
				BrowserInvisibleTextBoxViewExtension.DetachNativeInputPreservingFocus();
			}

			NativeMethods.FocusSemanticElement(semanticHandle);
			_currentFocusedHandle = semanticHandle;
			TrackFocusedElement(focusedElement);
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"[A11y] FocusSynchronizer.SyncInitialFocus failed: {ex.Message}");
			}
		}
	}

	/// <summary>
	/// Handles XAML->Browser focus direction.
	/// Called when FocusManager.GotFocus fires.
	/// Resolves the focused element to its nearest semantic ancestor before syncing to the browser.
	/// </summary>
	private void OnXamlGotFocus(object? sender, FocusManagerGotFocusEventArgs args)
	{
		if (_isSyncing)
		{
			return;
		}

		if (args.NewFocusedElement is not UIElement element)
		{
			return;
		}

		var handle = element.Visual.Handle;
		if (handle == IntPtr.Zero)
		{
			return;
		}

		// GotFocus is raised asynchronously: when focus has moved on since, the GotFocus of the later change
		// is still queued, and syncing this stale one would pull browser focus to an element that lost it.
		if (element.XamlRoot is { } xamlRoot && FocusManager.GetFocusedElement(xamlRoot) != element)
		{
			return;
		}

		if (Uno.UI.Xaml.Core.VisualTree.GetFocusManagerForElement(element)?.IsNativeElementFocusOwner(element) == true)
		{
			// A hosted native element inside it holds browser focus: don't pull focus back to the semantic DOM.
			TrackFocusedElement(element);
			return;
		}

		try
		{
			// Resolve to the nearest element that exists in the semantic DOM tree.
			// Many UIElements (Grid, Border, SplitView, etc.) are pruned from the
			// semantic tree and don't have corresponding DOM nodes.
			var semanticHandle = _accessibility.TryActivateDropDownItem(element, out var comboBoxHandle)
				? comboBoxHandle
				: _accessibility.ResolveToSemanticHandle(element);
			if (semanticHandle == IntPtr.Zero)
			{
				// No semantic element found — still track the focused element
				// for recovery purposes, but skip the native DOM focus sync.
				// Attempting to focus a raw visual handle can cause the browser
				// to redirect focus to a different DOM element, which feeds back
				// through OnBrowserFocus and changes XAML focus unexpectedly.
				TrackFocusedElement(element);
				return;
			}

			_isSyncing = true;
			try
			{
				_previousFocusedHandle = _currentFocusedHandle;
				_currentFocusedHandle = semanticHandle;

				// A change already mirrored as it happened must not be re-applied: browser focus may have
				// moved since, e.g. to HTML outside the app.
				var alreadyMirrored = _mirroredFocusElement is { } mirrored
					&& mirrored.TryGetTarget(out var mirroredElement)
					&& mirroredElement == element;
				if (!alreadyMirrored)
				{
					NativeMethods.FocusSemanticElement(semanticHandle);
				}

				// Drive the roving tabindex from focus movement, not only selection, so the
				// single tab stop within a composite follows the focused element. groupHandle
				// is Zero — JS infers the owning composite from the active element.
				NativeMethods.UpdateRovingTabindex(IntPtr.Zero, semanticHandle);

				// Track for focus recovery
				TrackFocusedElement(element);
			}
			finally
			{
				_isSyncing = false;
			}
		}
		catch (Exception ex)
		{
			_isSyncing = false;
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"[A11y] FocusSynchronizer.OnXamlGotFocus failed for {element.GetType().Name}: {ex.Message}", ex);
			}
		}
	}

	private void OnXamlLostFocus(object? sender, FocusManagerLostFocusEventArgs args)
	{
		if (_isSyncing)
		{
			return;
		}

		// Focus is leaving, but new target will be handled by GotFocus.
		// Only need to blur if no new target is coming (e.g., focus leaving app).
	}

	/// <summary>
	/// Handles Browser->XAML focus direction.
	/// Called from the existing OnFocus JSExport when a semantic element receives browser focus.
	/// </summary>
	internal void OnBrowserFocus(IntPtr handle, UIElement? owner)
	{
		if (_isSyncing)
		{
			return;
		}

		if (owner is not Control control || !control.IsFocusable)
		{
			return;
		}

		// The head keeps DOM focus for its open dropdown: XAML focus is already where it belongs,
		// on the item. Moving it to the ComboBox would stop Enter from committing that item.
		if (WebAssemblyAccessibility.IsDropDownItemFocused(owner))
		{
			return;
		}

		// Focus reaching the semantic node mirrored for the element that already has XAML focus (its own, or its
		// nearest semantic ancestor's when it has none) is the echo of mirroring XAML focus into the DOM
		// (FocusSemanticElement, or a text control moving its native input onto its semantic node). Focusing
		// again would re-apply it as Keyboard over the FocusState XAML gave it, or pull focus onto the ancestor.
		var focused = control.XamlRoot is { } xamlRoot ? FocusManager.GetFocusedElement(xamlRoot) as UIElement : null;
		var isEcho = focused is not null
			&& (ReferenceEquals(focused, control) || _accessibility.ResolveToSemanticHandle(focused) == handle);

		_isSyncing = true;
		try
		{
			if (_currentFocusedHandle != handle)
			{
				_previousFocusedHandle = _currentFocusedHandle;
				_currentFocusedHandle = handle;
			}

			if (!isEcho)
			{
				control.Focus(FocusState.Keyboard);
			}

			// Drive the roving tabindex from focus movement, not only selection, so the
			// single tab stop within a composite follows the focused element. groupHandle
			// is Zero — JS infers the owning composite from the active element.
			NativeMethods.UpdateRovingTabindex(IntPtr.Zero, handle);

			// Track for focus recovery. An echo leaves XAML focus where it is, which may be a descendant of the control.
			TrackFocusedElement(isEcho ? focused! : control);
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"[A11y] FocusSynchronizer.OnBrowserFocus failed for handle={handle}: {ex.Message}", ex);
			}
		}
		finally
		{
			_isSyncing = false;
		}
	}

	/// <summary>
	/// Subscribes to IsEnabled changes and Unloaded events on the currently focused element.
	/// When the focused element becomes disabled or is removed, triggers focus recovery.
	/// </summary>
	internal void TrackFocusedElement(UIElement element)
	{
		// Unsubscribe from previous element
		UntrackFocusedElement();

		_trackedElement = new WeakReference<UIElement>(element);

		// Track IsEnabled changes
		if (element is Control control)
		{
			control.IsEnabledChanged += OnTrackedElementIsEnabledChanged;
		}

		// Track removal from visual tree
		if (element is FrameworkElement fe)
		{
			fe.Unloaded += OnTrackedElementUnloaded;
		}
	}

	private void UntrackFocusedElement()
	{
		if (_trackedElement is not { } reference)
		{
			return;
		}

		_trackedElement = null;
		if (!reference.TryGetTarget(out var element))
		{
			return;
		}

		if (element is Control control)
		{
			control.IsEnabledChanged -= OnTrackedElementIsEnabledChanged;
		}

		if (element is FrameworkElement fe)
		{
			fe.Unloaded -= OnTrackedElementUnloaded;
		}
	}

	private WeakReference<UIElement>? _trackedElement;

	private void OnTrackedElementIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
	{
		if (e.NewValue is false && sender is UIElement element)
		{
			// Do NOT call RecoverFocus when an element becomes disabled.
			// WinUI retains focus on disabled controls; the framework's own
			// focus management (not the accessibility layer) is responsible for
			// focus recovery. Proactively moving focus here interferes with
			// transient disable/re-enable cycles such as ButtonBase command
			// execution toggling ICommand.CanExecute.
			if (!IsElementCurrentlyFocused(element))
			{
				UntrackFocusedElement();
			}
		}
	}

	private void OnTrackedElementUnloaded(object sender, RoutedEventArgs e)
	{
		if (sender is UIElement element)
		{
			// Only recover focus if the element is still the focused element.
			// During navigation, the framework handles focus transfer itself.
			if (IsElementCurrentlyFocused(element))
			{
				RecoverFocus(element);
			}
			else
			{
				UntrackFocusedElement();
			}
		}
	}

	private static bool IsElementCurrentlyFocused(UIElement element)
	{
		if (element.XamlRoot is null)
		{
			return false;
		}

		var focusedElement = FocusManager.GetFocusedElement(element.XamlRoot);
		return ReferenceEquals(focusedElement, element);
	}

	/// <summary>
	/// Finds the next valid focus target when the currently focused element becomes
	/// disabled or is removed from the visual tree.
	/// Strategy: (1) next focusable sibling in tab order, (2) nearest focusable ancestor, (3) body.
	/// </summary>
	private void RecoverFocus(UIElement lostElement)
	{
		UntrackFocusedElement();

		try
		{
			// Try next focusable sibling
			var parent = lostElement.GetParent() as UIElement;
			if (parent is not null)
			{
				var children = parent.GetChildren();
				bool foundLost = false;

				// Look for the next focusable sibling after the lost element
				foreach (var child in children)
				{
					if (child == lostElement)
					{
						foundLost = true;
						continue;
					}

					if (foundLost && child is Control nextControl && nextControl.IsFocusable && nextControl.IsEnabled)
					{
						nextControl.Focus(FocusState.Keyboard);
						return;
					}
				}

				// Try siblings before the lost element
				foreach (var child in children)
				{
					if (child == lostElement)
					{
						break;
					}

					if (child is Control prevControl && prevControl.IsFocusable && prevControl.IsEnabled)
					{
						prevControl.Focus(FocusState.Keyboard);
						return;
					}
				}
			}

			// Try nearest focusable ancestor
			var ancestor = parent;
			while (ancestor is not null)
			{
				if (ancestor is Control ancestorControl && ancestorControl.IsFocusable && ancestorControl.IsEnabled)
				{
					ancestorControl.Focus(FocusState.Keyboard);
					return;
				}

				ancestor = ancestor.GetParent() as UIElement;
			}

			// Fallback: blur the current focus (focus moves to body)
			_currentFocusedHandle = IntPtr.Zero;
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"[A11y] FocusSynchronizer.RecoverFocus failed: {ex.Message}", ex);
			}
			_currentFocusedHandle = IntPtr.Zero;
		}
	}

	private static partial class NativeMethods
	{
		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.focusSemanticElement")]
		internal static partial void FocusSemanticElement(IntPtr handle);

		[JSImport("globalThis.Uno.UI.Runtime.Accessibility.updateRovingTabindex")]
		internal static partial void UpdateRovingTabindex(IntPtr groupHandle, IntPtr activeHandle);
	}
}
