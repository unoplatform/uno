// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference GridViewHeaderItem_Partial.cpp

#nullable enable

using Microsoft.UI.Xaml.Automation.Peers;

namespace Microsoft.UI.Xaml.Controls;

partial class GridViewHeaderItem
{
	// Create GridViewHeaderItemAutomationPeer to represent the GridViewHeaderItem.
	protected override AutomationPeer OnCreateAutomationPeer() => new GridViewHeaderItemAutomationPeer(this);
}
