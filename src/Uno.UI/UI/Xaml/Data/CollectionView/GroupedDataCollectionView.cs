// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference GroupedDataCollectionView_Partial.h, commit 502893e0a

#nullable enable

using DirectUI;

namespace Microsoft.UI.Xaml.Data;

/// <summary>
/// The definition of GroupedDataCollectionView that allows grouped data to be consumed by DXaml.
/// </summary>
// This class will not do any kind of virtualization of the
// collection group data
internal partial class GroupedDataCollectionView : ReadOnlyCollectionView, IPropertyPathListenerHost
{
}
