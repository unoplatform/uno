// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference IterableCollectionView_Partial.cpp, commit 502893e0a

#nullable enable

using System.Collections;
using DirectUI;

namespace Microsoft.UI.Xaml.Data;

partial class IterableCollectionView
{
	internal static ICollectionView CreateInstance(IEnumerable pSource)
	{
		ReadOnlyTrackerCollection<object?> spVector = new();
		spVector.InitializeFromIterable(pSource);

		// Now that we have the vector we can just use the derived implementation
		// to work over it
		IterableCollectionView spCV = new();
		spCV.SetSource(spVector);

		// Return the new instance to the caller
		return spCV;
	}
}
