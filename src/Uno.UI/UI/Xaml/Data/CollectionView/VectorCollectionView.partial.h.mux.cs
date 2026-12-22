// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference VectorCollectionView_Partial.h, commit 502893e0a

#nullable enable

using System.Collections.Generic;
using Uno.Disposables;

namespace Microsoft.UI.Xaml.Data;

partial class VectorCollectionView
{
	private IList<object?> m_tpSource = null!; // set by SetSource
	private ISupportIncrementalLoading? m_tpSupportIncrementalLoading;
	private readonly SerialDisposable m_epVectorChangedHandler = new();
}
