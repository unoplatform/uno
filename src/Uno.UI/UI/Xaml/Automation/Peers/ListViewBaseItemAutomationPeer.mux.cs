// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

// MUX Reference ListViewBaseItemAutomationPeer_Partial.cpp

using System.ComponentModel;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Microsoft.UI.Xaml.Automation.Peers;

// UNO ONLY: public because ListViewItemAutomationPeer and GridViewItemAutomationPeer are public; WinUI hides it from IDL.
// All members of this class MUST be internal, private protected, overrides or explicit interface implementations.
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract partial class ListViewBaseItemAutomationPeer : FrameworkElementAutomationPeer, IDragProvider
{
	private protected ListViewBaseItemAutomationPeer(ListViewBaseItem owner) : base(owner)
	{
	}

	protected override AutomationControlType GetAutomationControlTypeCore()
		=> AutomationControlType.ListItem;

	protected override object GetPatternCore(PatternInterface patternInterface)
	{
		if (patternInterface == PatternInterface.Drag)
		{
			return (Owner as ListViewBaseItem)?.GetParentListView() is { CanDragItems: true } ? this : null;
		}
		else if (patternInterface == PatternInterface.Invoke)
		{
			if (ShouldSupportInvokePattern(Owner as ListViewBaseItem))
			{
				// Create adapter to perfom Invoke action, if needed
				return _invokeAdapter ??= new ItemInvokeAdapter(this);
			}

			return null;
		}

		return base.GetPatternCore(patternInterface);
	}

	// IDragProvider -----------------------------------------------------------------------------------------------------------------
	bool IDragProvider.IsGrabbed
		=> Owner is ListViewBaseItem owner && owner.GetDragIsGrabbed();

	// In the future the effect text should be updated based on what is possible to do with this item.
	string IDragProvider.DropEffect
		=> DirectUI.DXamlCore.GetCurrentNoCreate().GetLocalizedResourceString("UIA_DRAG_MOVE");

	// In the future the list of effect should be updated based on what is possible to do with this item.
	string[] IDragProvider.DropEffects
		=> new[] { DirectUI.DXamlCore.GetCurrentNoCreate().GetLocalizedResourceString("UIA_DRAG_MOVE") };

	IRawElementProviderSimple[] IDragProvider.GetGrabbedItems()
		=> (Owner as ListViewBaseItem)?.GetParentListView()?.GetDragGrabbedItems() ?? global::System.Array.Empty<IRawElementProviderSimple>();

	private static bool ShouldSupportInvokePattern(ListViewBaseItem listViewbaseItem)
	{
		// TODO Uno: WinUI also supports Invoke in a SemanticZoom's zoomed-out view, to switch to the zoomed-in view.
		return listViewbaseItem?.GetParentListView() is { IsItemClickEnabled: true };
	}

	// Uno: WinUI reports the position and size of set through the ItemsControl peer.
	protected override int GetPositionInSetCore()
	{
		var returnValue = base.GetPositionInSetCore();
		if (returnValue == -1)
		{
			returnValue = GetPositionOrSizeOfSetHelper(isSetCount: false);
		}
		return returnValue;
	}

	protected override int GetSizeOfSetCore()
	{
		var returnValue = base.GetSizeOfSetCore();
		if (returnValue == -1)
		{
			returnValue = GetPositionOrSizeOfSetHelper(isSetCount: true);
		}
		return returnValue;
	}

	private int GetPositionOrSizeOfSetHelper(bool isSetCount)
	{
		if (Owner is not ListViewBaseItem owner
			|| (ItemsControl.ItemsControlFromItemContainer(owner) as ListViewBase)?.GetOrCreateAutomationPeer() is not ItemsControlAutomationPeer itemsControlAutomationPeer)
		{
			return -1;
		}

		return isSetCount
			? itemsControlAutomationPeer.GetSizeOfSetHelper(owner)
			: itemsControlAutomationPeer.GetPositionInSetHelper(owner);
	}
}
