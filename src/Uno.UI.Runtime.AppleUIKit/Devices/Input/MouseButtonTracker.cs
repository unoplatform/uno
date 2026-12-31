#nullable enable

using System.Collections.Generic;
using Microsoft.UI.Input;

namespace Uno.UI.Runtime.AppleUIKit;

internal enum MouseButtonAction
{
	Move,
	Press,
	Release,
}

/// <param name="Buttons">The buttons still pressed after the change, as a UIEventButtonMask.</param>
internal readonly record struct MouseButtonChange(MouseButtonAction Action, ulong Buttons, PointerUpdateKind UpdateKind);

/// <summary>
/// Turns the button mask of UIKit's mouse touches into WinUI pointer events: a press for the first button, a release for
/// the last one, and a move for any button change in between.
/// </summary>
internal sealed class MouseButtonTracker
{
	// UIEventButtonMask has one bit per button, in this order.
	private static readonly (PointerUpdateKind Pressed, PointerUpdateKind Released)[] _buttons =
	[
		(PointerUpdateKind.LeftButtonPressed, PointerUpdateKind.LeftButtonReleased),
		(PointerUpdateKind.RightButtonPressed, PointerUpdateKind.RightButtonReleased),
		(PointerUpdateKind.MiddleButtonPressed, PointerUpdateKind.MiddleButtonReleased),
		(PointerUpdateKind.XButton1Pressed, PointerUpdateKind.XButton1Released),
		(PointerUpdateKind.XButton2Pressed, PointerUpdateKind.XButton2Released),
	];

	private const ulong PrimaryButton = 1;
	private const ulong KnownButtons = (1 << 5) - 1;

	public ulong Buttons { get; private set; }

	public bool IsInContact => Buttons != 0;

	/// <summary>
	/// Handles a began or moved touch.
	/// </summary>
	public IReadOnlyList<MouseButtonChange> OnContact(ulong mask)
	{
		if (mask == 0)
		{
			// A touch is in contact by definition, so an empty mask only means that the buttons are not known.
			mask = IsInContact ? Buttons : PrimaryButton;
		}

		var changes = new List<MouseButtonChange>(1);
		Update(mask & KnownButtons, changes);

		if (changes.Count == 0 && IsInContact)
		{
			changes.Add(new(MouseButtonAction.Move, Buttons, PointerUpdateKind.Other));
		}

		return changes;
	}

	/// <summary>
	/// Handles an ended touch, which releases all the buttons.
	/// </summary>
	/// <param name="lastMask">The mask of the ended touch. UIKit still includes the button being released.</param>
	public IReadOnlyList<MouseButtonChange> OnContactEnded(ulong lastMask)
	{
		var changes = new List<MouseButtonChange>(1);

		if (IsInContact)
		{
			if ((lastMask & KnownButtons) is not 0 and var last)
			{
				Update(last, changes);
			}

			Update(0, changes);
		}

		return changes;
	}

	public void Reset() => Buttons = 0;

	private void Update(ulong target, List<MouseButtonChange> changes)
	{
		// Presses first, so the contact is not interrupted when one button replaces another.
		for (var i = 0; i < _buttons.Length; i++)
		{
			var button = 1ul << i;
			if ((target & ~Buttons & button) != 0)
			{
				var action = IsInContact ? MouseButtonAction.Move : MouseButtonAction.Press;
				Buttons |= button;
				changes.Add(new(action, Buttons, _buttons[i].Pressed));
			}
		}

		for (var i = 0; i < _buttons.Length; i++)
		{
			var button = 1ul << i;
			if ((Buttons & ~target & button) != 0)
			{
				Buttons &= ~button;
				changes.Add(new(IsInContact ? MouseButtonAction.Move : MouseButtonAction.Release, Buttons, _buttons[i].Released));
			}
		}
	}
}
