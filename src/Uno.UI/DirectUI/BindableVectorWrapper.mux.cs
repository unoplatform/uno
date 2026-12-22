// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference BindableVectorWrapper.h, BindableVectorWrapper.cpp, commit 502893e0a

#nullable enable

using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace DirectUI;

//  Abstract:
//
//      Implements a wrapper arround an IBindableVector to make it
//      look like a simple IVector<IInspectable *>.
//
//  Note:
//      This version of the wrapper does not listen for changes
//      on the source.
internal class BindableVectorWrapper : IVector<object?>
{
	private IList m_tpSource = null!; // set by SetVector

	private protected BindableVectorWrapper()
	{
	}

	// IVector
	public object? this[int index]
	{
		get => m_tpSource[index];
		set => m_tpSource[index] = value;
	}

	public int Count => m_tpSource.Count;

	public bool IsReadOnly => m_tpSource.IsReadOnly;

	public int IndexOf(object? value) => m_tpSource.IndexOf(value);

	public void Insert(int index, object? item) => m_tpSource.Insert(index, item);

	public void RemoveAt(int index) => m_tpSource.RemoveAt(index);

	public void Add(object? item) => m_tpSource.Add(item);

	public void Clear() => m_tpSource.Clear();

	public bool Contains(object? item) => m_tpSource.Contains(item);

	public void CopyTo(object?[] array, int arrayIndex)
	{
		foreach (var item in m_tpSource)
		{
			array[arrayIndex++] = item;
		}
	}

	public bool Remove(object? item)
	{
		var index = m_tpSource.IndexOf(item);
		if (index < 0)
		{
			return false;
		}

		m_tpSource.RemoveAt(index);
		return true;
	}

	// IIterable
	public IEnumerator<object?> GetEnumerator() => m_tpSource.Cast<object?>().GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => m_tpSource.GetEnumerator();

	private protected void SetVector(IList pVector) => m_tpSource = pVector;

	internal static IVector<object?> CreateInstance(IList pVector)
	{
		BindableVectorWrapper pResult = new();
		pResult.SetVector(pVector);
		return pResult;
	}
}
