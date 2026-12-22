// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference VectorViewCollectionView_Partial.cpp, commit 502893e0a

#nullable enable

using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Data;

partial class VectorViewCollectionView
{
	private protected override object? GetAt(int index) => m_tpSource[index];

	public override int Count => m_tpSource.Count;

	public override int IndexOf(object? value)
	{
		// IReadOnlyList<T> has no IndexOf, unlike IVectorView<T>.
		for (var i = 0; i < m_tpSource.Count; i++)
		{
			if (Equals(m_tpSource[i], value))
			{
				return i;
			}
		}

		return -1;
	}

	// IIterable<IInspectable *>
	public override IEnumerator<object?> GetEnumerator() => m_tpSource.GetEnumerator();

	// Initialization of the collection view
	private void SetSource(IReadOnlyList<object?> pSource) => m_tpSource = pSource;

	// Factory method
	internal static ICollectionView CreateInstance(IReadOnlyList<object?> pSource)
	{
		VectorViewCollectionView spCV = new();
		spCV.SetSource(pSource);

		return spCV;
	}
}
