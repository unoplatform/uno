// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference OrientedVirtualizingPanel_Partial.h, commit 502893e0a

using DirectUI;

namespace Microsoft.UI.Xaml.Controls.Primitives;

/// <summary>
/// Adds infrastructure support for orientation of virtualizing panels.
/// </summary>
// TODO Uno: IScrollInfo/IScrollOwner and IManipulationDataProvider have no Uno equivalent, so the panel is never the scrolling panel (IsScrolling is false).
public partial class OrientedVirtualizingPanel : VirtualizingPanel, IOrientedPanel, IItemLookupPanel, IPaginatedPanel, IScrollSnapPointsInfo, IInsertionPanel
{
}
