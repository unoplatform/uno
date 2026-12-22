// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference VectorViewCollectionView_Partial.h, commit 502893e0a

#nullable enable

namespace Microsoft.UI.Xaml.Data;

/// <summary>
/// A collection view implementation over an IReadOnlyList&lt;object&gt;.
/// </summary>
internal partial class VectorViewCollectionView : ReadOnlyCollectionView
{
	private global::System.Collections.Generic.IReadOnlyList<object?> m_tpSource = null!; // set by SetSource
}
