#nullable enable

using System.Collections;
using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Data;

// The IList<object> surface that WinUI's IVector<IInspectable*> projects to.
partial class CollectionView
{
	public abstract object? this[int index] { get; set; }

	public abstract int Count { get; }

	public abstract int IndexOf(object? value);

	public abstract void Insert(int index, object? item);

	public abstract void RemoveAt(int index);

	public abstract void Add(object? item);

	public abstract void Clear();

	public abstract IEnumerator<object?> GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	public bool IsReadOnly => false;

	public bool Contains(object? item) => IndexOf(item) >= 0;

	public void CopyTo(object?[] array, int arrayIndex)
	{
		foreach (var item in this)
		{
			array[arrayIndex++] = item;
		}
	}

	public bool Remove(object? item)
	{
		var index = IndexOf(item);
		if (index < 0)
		{
			return false;
		}

		RemoveAt(index);
		return true;
	}
}
