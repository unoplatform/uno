// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference CollectionView_Partial.h, commit 502893e0a

#nullable enable

using System;
using System.ComponentModel;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Data;

partial class CollectionView
{
	public event VectorChangedEventHandler<object?>? VectorChanged;

	private object? m_tpCurrentItem;
	private int m_currentPosition;
	private bool m_isCurrentAfterLast;
	private bool m_isCurrentBeforeFirst;

	public event EventHandler<object?>? CurrentChanged;
	public event CurrentChangingEventHandler? CurrentChanging;
	public event PropertyChangedEventHandler? PropertyChanged;
}
