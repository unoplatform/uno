// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX reference GridViewAutomationPeer_Partial.cpp

using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Xaml.Automation.Peers;

/// <summary>
/// Exposes GridView types to Microsoft UI Automation.
/// </summary>
public partial class GridViewAutomationPeer : ListViewBaseAutomationPeer
{
	public GridViewAutomationPeer(GridView owner) : base(owner)
	{

	}

	protected override string GetClassNameCore()
		=> nameof(GridView);

	protected override AutomationControlType GetAutomationControlTypeCore()
		=> AutomationControlType.List;

	protected override ItemAutomationPeer OnCreateItemAutomationPeer(object item)
		=> new GridViewItemDataAutomationPeer(item, this);
}
