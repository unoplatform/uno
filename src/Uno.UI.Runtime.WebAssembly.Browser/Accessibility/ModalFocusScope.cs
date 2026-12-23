#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using Microsoft.UI.Xaml;
using Uno.Foundation.Logging;

namespace Uno.UI.Runtime;

/// <summary>
/// Represents a focus trap boundary for a modal dialog (ContentDialog).
/// Manages aria-hidden on background elements, keeps Tab inside the modal,
/// nested modal support via ParentScope linked list, and focus restoration on close.
/// </summary>
internal sealed partial class ModalFocusScope
{
	private readonly IntPtr _modalHandle;
	private readonly IntPtr _elementHandle;
	private readonly IntPtr _triggerHandle;
	private readonly List<IntPtr> _focusableChildren;
	private ModalFocusScope? _parentScope;
	private bool _isActive;

	/// <summary>
	/// Initializes a new modal focus scope for a dialog.
	/// </summary>
	/// <param name="modalHandle">Handle of the modal dialog visual.</param>
	/// <param name="elementHandle">Handle of the visual whose semantic element exposes the dialog.</param>
	/// <param name="triggerHandle">Handle of the element that had focus before the dialog opened.</param>
	/// <param name="focusableChildren">Handles of focusable elements within the dialog.</param>
	internal ModalFocusScope(IntPtr modalHandle, IntPtr elementHandle, IntPtr triggerHandle, List<IntPtr> focusableChildren)
	{
		_modalHandle = modalHandle;
		_elementHandle = elementHandle;
		_triggerHandle = triggerHandle;
		_focusableChildren = focusableChildren;
	}

	/// <summary>Gets the handle of the modal dialog visual.</summary>
	internal IntPtr ModalHandle => _modalHandle;
	/// <summary>Gets the handle of the visual whose semantic element exposes the dialog.</summary>
	internal IntPtr ElementHandle => _elementHandle;
	/// <summary>Gets the handle of the element that triggered the dialog.</summary>
	internal IntPtr TriggerHandle => _triggerHandle;
	/// <summary>Gets the parent scope for nested modal support.</summary>
	internal ModalFocusScope? ParentScope => _parentScope;
	/// <summary>Gets whether this focus trap is currently active.</summary>
	internal bool IsActive => _isActive;

	/// <summary>
	/// Activates this focus trap. Sets aria-hidden on background and keeps Tab inside the modal.
	/// </summary>
	internal void Activate(ModalFocusScope? parentScope)
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"Activate modal={_modalHandle} trigger={_triggerHandle} focusableChildren={_focusableChildren.Count} hasParent={parentScope is not null}");
		}
		_parentScope = parentScope;
		_isActive = true;

		var handles = new int[_focusableChildren.Count];
		for (int i = 0; i < _focusableChildren.Count; i++)
		{
			handles[i] = _focusableChildren[i].ToInt32();
		}

		NativeMethods.ActivateFocusTrap(_modalHandle, _triggerHandle, handles, _elementHandle);
	}

	/// <summary>
	/// Links this scope to a new parent when its parent closes before it.
	/// </summary>
	internal void ReplaceParentScope(ModalFocusScope? parentScope) => _parentScope = parentScope;

	/// <summary>
	/// Deactivates this focus trap. Restores aria-hidden and focus to trigger element.
	/// </summary>
	internal void Deactivate()
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"Deactivate modal={_modalHandle} trigger={_triggerHandle}");
		}
		_isActive = false;
		NativeMethods.DeactivateFocusTrap(_modalHandle);
	}

	/// <summary>
	/// Updates focusable children (e.g., when buttons are enabled/disabled within the modal).
	/// </summary>
	internal void UpdateChildren(List<IntPtr> focusableChildren)
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"UpdateChildren modal={_modalHandle} count={focusableChildren.Count}");
		}
		_focusableChildren.Clear();
		_focusableChildren.AddRange(focusableChildren);

		var handles = new int[_focusableChildren.Count];
		for (int i = 0; i < _focusableChildren.Count; i++)
		{
			handles[i] = _focusableChildren[i].ToInt32();
		}

		NativeMethods.UpdateFocusTrapChildren(_modalHandle, handles);
	}

	/// <summary>
	/// Hides a semantic element added while modals are open, as if it had been there when they opened; popup content
	/// (<paramref name="inHiddenOnly"/>) only when it lies in a hidden subtree.
	/// </summary>
	internal static void HideBehindModals(IntPtr handle, bool inHiddenOnly) => NativeMethods.HideBehindModals(handle, inHiddenOnly);

	/// <summary>
	/// Exposes a popup that lies over the active modal, which the modals made modal when accessibility was enabled hid.
	/// </summary>
	internal static void ExposeAboveModals(IntPtr handle) => NativeMethods.ExposeAboveModals(handle);

	private static partial class NativeMethods
	{
		[JSImport("globalThis.Uno.UI.Runtime.FocusTrap.hideBehindModals")]
		internal static partial void HideBehindModals(IntPtr handle, bool inHiddenOnly);

		[JSImport("globalThis.Uno.UI.Runtime.FocusTrap.exposeAboveModals")]
		internal static partial void ExposeAboveModals(IntPtr handle);

		[JSImport("globalThis.Uno.UI.Runtime.FocusTrap.activateFocusTrap")]
		internal static partial void ActivateFocusTrap(IntPtr modalHandle, IntPtr triggerHandle, [JSMarshalAs<JSType.Array<JSType.Number>>] int[] focusableHandles, IntPtr elementHandle);

		[JSImport("globalThis.Uno.UI.Runtime.FocusTrap.deactivateFocusTrap")]
		internal static partial void DeactivateFocusTrap(IntPtr modalHandle);

		[JSImport("globalThis.Uno.UI.Runtime.FocusTrap.updateFocusTrapChildren")]
		internal static partial void UpdateFocusTrapChildren(IntPtr modalHandle, [JSMarshalAs<JSType.Array<JSType.Number>>] int[] focusableHandles);
	}
}
