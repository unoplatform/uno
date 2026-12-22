// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference IterableCollectionView_Partial.h, commit 502893e0a

#nullable enable

namespace Microsoft.UI.Xaml.Data;

/// <summary>
/// A collection view implementation over an IEnumerable.
/// </summary>
// TODO Uno: ReadOnlyCollectionView is not applied: the wrapped ReadOnlyTrackerCollection rejects writes the same way.
internal partial class IterableCollectionView : VectorCollectionView
{
}
