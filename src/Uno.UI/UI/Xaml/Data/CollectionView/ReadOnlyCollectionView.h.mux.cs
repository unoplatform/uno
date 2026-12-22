// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ReadOnlyCollectionView.h, commit 502893e0a

#nullable enable

using System;

namespace Microsoft.UI.Xaml.Data;

//  Abstract:
//      A mixin that overrides the writting IVector methods
//      to be not implemented
// TODO Uno: a C++ mixin over any CollectionView; every view it is applied to derives from CollectionView or VectorCollectionView
// and C# can't inherit from a type parameter, so this one covers the CollectionView based ones.
internal abstract class ReadOnlyCollectionView : CollectionView
{
	// Override the "writting" methods to treat this
	// as a read only array
	public override object? this[int index]
	{
		get => GetAt(index);
		set => throw new NotImplementedException();
	}

	private protected abstract object? GetAt(int index);

	public override void Insert(int index, object? item) => throw new NotImplementedException();

	public override void RemoveAt(int index) => throw new NotImplementedException();

	public override void Add(object? item) => throw new NotImplementedException();

	public override void Clear() => throw new NotImplementedException();
}
