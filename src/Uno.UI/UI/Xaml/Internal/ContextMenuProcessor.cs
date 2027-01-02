// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference: ContextMenuProcessor.h, ContextMenuProcessor.cpp

#nullable enable

using System;
using Windows.Foundation;
using Windows.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Xaml.Core;

namespace Uno.UI.Xaml.Internal;

/// <summary>
/// Handles raising ContextRequested and ContextCanceled events.
/// </summary>
/// <remarks>
/// Ported from WinUI ContextMenuProcessor.cpp.
/// </remarks>
internal partial class ContextMenuProcessor
{
	private const int ContextRequestOnHoldDelayMs = 500;

	// Fields (WinUI order from ContextMenuProcessor.h)
	private readonly ContentRoot _contentRoot;
	private bool _isContextMenuOnHolding;
	private DispatcherTimer? _contextMenuTimer;
	private Point _contextMenuOnHoldingTouchPoint = new(-1, -1);

	public ContextMenuProcessor(ContentRoot contentRoot)
	{
		_contentRoot = contentRoot ?? throw new ArgumentNullException(nameof(contentRoot));
	}

	/// <summary>
	/// Process keyboard input for context menu triggers (Shift+F10, Application key, GamepadMenu).
	/// </summary>
	/// <param name="source">The source element.</param>
	/// <param name="virtualKey">The virtual key pressed.</param>
	/// <param name="modifierKeys">The modifier keys.</param>
	/// <remarks>
	/// Ported from WinUI ContextMenuProcessor.cpp:28-44
	/// </remarks>
	/// <returns>Whether the key raised a ContextRequested that was handled (a context menu opened, for instance).</returns>
	public bool ProcessContextRequestOnKeyboardInput(
		DependencyObject source,
		VirtualKey virtualKey,
		VirtualKeyModifiers modifierKeys)
	{
		if ((virtualKey == VirtualKey.F10 && modifierKeys.HasFlag(VirtualKeyModifiers.Shift)) ||
			virtualKey == VirtualKey.Application ||
			virtualKey == VirtualKey.GamepadMenu)
		{
			return RaiseContextRequestedEvent(source, new Point(-1, -1), isTouchInput: false);
		}

		return false;
	}

	/// <summary>
	/// Raise the ContextRequested event on the specified source element.
	/// </summary>
	/// <param name="source">The source element.</param>
	/// <param name="point">The global point, or (-1, -1) for keyboard invocation.</param>
	/// <param name="isTouchInput">Whether the input is from touch.</param>
	/// <remarks>
	/// Ported from WinUI ContextMenuProcessor.cpp:46-76.
	///
	/// In WinUI, the class handler (which shows ContextFlyout) is invoked at each element
	/// during event bubbling via the CControl::Delegates table mechanism. This is now
	/// handled by UIElement.InvokeClassHandler called from RaiseEvent, so we just need
	/// to raise the event here.
	/// </remarks>
	public bool RaiseContextRequestedEvent(
		DependencyObject source,
		Point point,
		bool isTouchInput)
	{
		var args = new ContextRequestedEventArgs();
		args.SetGlobalPoint(point);
		args.IsTouchInput = isTouchInput;

		if (source is UIElement uiElement)
		{
			args.OriginalSource = source;

			// Raise the event - class handlers (OnContextRequestedImpl/OnContextRequestedCore)
			// will be invoked at each element during bubbling via UIElement.InvokeClassHandler.
			// This is a synchronous callout to application code that allows
			// the application to re-enter XAML. The application could
			// change state and release objects, so protect against
			// reentrancy by ensuring that objects are alive and state is
			// re-validated after return.
			uiElement.RaiseEvent(UIElement.ContextRequestedEvent, args);
		}

		// PreventContextMenuOnHolding: a handler marked the event Handled without showing a menu (e.g. the Skia
		// TextBox mobile touch conventions), so don't treat the hold as menu-showing.
		if (args.Handled && isTouchInput && !args.PreventContextMenuOnHolding)
		{
			_isContextMenuOnHolding = true;
		}

		return args.Handled;
	}

	/// <summary>
	/// Handle holding gesture for touch input. If element is draggable/pannable,
	/// delay context menu by 500ms to allow pan gestures.
	/// </summary>
	/// <param name="element">The element that received the holding gesture.</param>
	/// <remarks>
	/// Ported from WinUI ContextMenuProcessor.cpp:78-113
	/// </remarks>
	public void ProcessContextRequestOnHoldingGesture(UIElement element)
	{
		bool isDraggableOrPannable = UIElement.IsDraggableOrPannable(element);

		// Uno: a new hold supersedes a pending delayed one (they share the touch point and the timer). With two fingers pressed
		// less than 500 ms apart, the second press comes before the first hold starts the timer: only the second hold drops it.
		StopContextMenuTimer();

		if (isDraggableOrPannable)
		{
			// Create and start the contextmenu timer, and attach the timeout handler to fire ShowContextMenu
			_contextMenuTimer = new DispatcherTimer();
			_contextMenuTimer.Interval = TimeSpan.FromMilliseconds(ContextRequestOnHoldDelayMs);
			_contextMenuTimer.Tick += OnContextRequestOnHoldingTimeout;
			_contextMenuTimer.TargetObject = element;
			_contextMenuTimer.Start();
		}
		else
		{
			RaiseContextRequestedEvent(element, _contextMenuOnHoldingTouchPoint, isTouchInput: true);
		}
	}

	/// <summary>
	/// Timer callback for delayed context menu on draggable elements.
	/// </summary>
	/// <remarks>
	/// Ported from WinUI ContextMenuProcessor.cpp:115-135
	/// </remarks>
	private static void OnContextRequestOnHoldingTimeout(object? sender, object e)
	{
		if (sender is DispatcherTimer timer)
		{
			timer.Stop();
			timer.Tick -= OnContextRequestOnHoldingTimeout;

			var source = timer.TargetObject;
			if (source != null)
			{
				var contextMenuProcessor = VisualTree.GetContentRootForElement(source)?.InputManager?.ContextMenuProcessor;
				contextMenuProcessor?.RaiseContextRequestedEvent(source, contextMenuProcessor._contextMenuOnHoldingTouchPoint, isTouchInput: true);
			}
		}
	}

	/// <summary>
	/// Gets a value indicating whether a context menu is currently being shown via holding gesture.
	/// </summary>
	public bool IsContextMenuOnHolding => _isContextMenuOnHolding;

	/// <summary>
	/// Sets the context menu on holding state.
	/// </summary>
	public void SetIsContextMenuOnHolding(bool value) => _isContextMenuOnHolding = value;

	/// <summary>
	/// Gets the context menu timer.
	/// </summary>
	public DispatcherTimer? GetContextMenuTimer() => _contextMenuTimer;

	/// <summary>
	/// Stops the delayed context menu of a touch hold on a draggable/pannable element, when a second pointer is pressed,
	/// the pointer is released or cancelled (including by a DirectManipulation taking over), or a drag starts, before the
	/// delay elapsed.
	/// </summary>
	/// <remarks>
	/// WinUI stops it in PointerInputProcessor.cpp on XCP_POINTERDOWN, XCP_POINTERUP, a cancelled pointer,
	/// XCP_POINTERCAPTURECHANGED and XCP_POINTERSUSPENDED; Uno has no window-level capture change, so the drag start stands
	/// in for it.
	/// </remarks>
	public void StopContextMenuTimer()
	{
		if (_contextMenuTimer is { } timer)
		{
			timer.Stop();
			timer.Tick -= OnContextRequestOnHoldingTimeout;
			_contextMenuTimer = null;
		}
	}

	/// <summary>
	/// Sets the touch point for context menu on holding gesture.
	/// </summary>
	public void SetContextMenuOnHoldingTouchPoint(Point point) => _contextMenuOnHoldingTouchPoint = point;
}
