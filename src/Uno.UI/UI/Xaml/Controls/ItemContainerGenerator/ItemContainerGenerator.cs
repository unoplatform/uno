// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemContainerGenerator_Partial.h, commit 502893e0a

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Provides mappings between the items of an ItemsControl and their container elements.
/// </summary>
// Internally implement IItemContainerMapping. Not public API because of method name collisions in the IDL
public partial class ItemContainerGenerator : IItemContainerMapping
{
}
