#nullable enable

using System;

namespace Uno.UI.Runtime.X11;

/// <summary>
/// An AT-SPI action, backed by the automation pattern that performs it.
/// </summary>
internal enum AtspiAction
{
	Click,          // IInvokeProvider
	Toggle,         // IToggleProvider
	ExpandCollapse, // IExpandCollapseProvider
	Select,         // ISelectionItemProvider
}

/// <summary>
/// Derives the AT-SPI action list from the automation patterns a peer implements, so every
/// pattern a UIA client could call is reachable through <c>org.a11y.atspi.Action</c>.
/// </summary>
internal static class AtspiActionMap
{
	// Index 0 is the default action: the first of Invoke, Toggle, ExpandCollapse and SelectionItem.
	private static readonly AtspiAction[][] _actionSets = CreateActionSets();

	public static AtspiAction[] GetActions(bool invoke, bool toggle, bool expandCollapse, bool select)
		=> _actionSets[(invoke ? 1 : 0) | (toggle ? 2 : 0) | (expandCollapse ? 4 : 0) | (select ? 8 : 0)];

	public static string GetName(AtspiAction action) => action switch
	{
		AtspiAction.Click => "click",
		AtspiAction.Toggle => "toggle",
		AtspiAction.ExpandCollapse => "expand or collapse",
		AtspiAction.Select => "select",
		_ => throw new ArgumentOutOfRangeException(nameof(action)),
	};

	private static AtspiAction[][] CreateActionSets()
	{
		var sets = new AtspiAction[16][];
		for (var mask = 0; mask < sets.Length; mask++)
		{
			var actions = new AtspiAction[System.Numerics.BitOperations.PopCount((uint)mask)];
			var count = 0;
			for (var bit = 0; bit < 4; bit++)
			{
				if ((mask & (1 << bit)) != 0)
				{
					actions[count++] = (AtspiAction)bit;
				}
			}
			sets[mask] = actions;
		}
		return sets;
	}
}
