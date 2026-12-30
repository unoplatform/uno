using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;

namespace Microsoft.UI.Composition
{
	public partial class VisualCollection : CompositionObject, IEnumerable<Visual>
	{
		private readonly ContainerVisual _owner;

		private readonly List<Visual> _visuals = new();

		internal VisualCollection(Compositor compositor, ContainerVisual owner) : base(compositor)
		{
			_owner = owner;
		}

		internal event NotifyCollectionChangedEventHandler CollectionChanged;

		public int Count => _visuals.Count;

		internal List<Visual> InnerList => _visuals;

		public void InsertAbove(Visual newChild, Visual sibling)
		{
			EnsureNoParent(newChild);
			var index = IndexOfSibling(sibling);
			// "Above" means later in the list (rendered after the sibling).
			_visuals.Insert(index + 1, newChild);
			newChild.Parent = _owner;
			InsertAbovePartial(newChild, sibling);

			CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, newChild));
		}

		partial void InsertAbovePartial(Visual newChild, Visual sibling);

		public void InsertAtBottom(Visual newChild)
		{
			EnsureNoParent(newChild);
			_visuals.Insert(0, newChild);
			newChild.Parent = _owner;
			InsertAtBottomPartial(newChild);

			CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, newChild));
		}
		partial void InsertAtBottomPartial(Visual newChild);

		public void InsertAtTop(Visual newChild)
		{
			EnsureNoParent(newChild);
			_visuals.Insert(_visuals.Count, newChild);
			newChild.Parent = _owner;
			InsertAtTopPartial(newChild);

			CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, newChild));
		}
		partial void InsertAtTopPartial(Visual newChild);

		public void InsertBelow(Visual newChild, Visual sibling)
		{
			EnsureNoParent(newChild);
			var index = IndexOfSibling(sibling);
			// "Below" means earlier in the list (rendered before the sibling).
			_visuals.Insert(index, newChild);
			newChild.Parent = _owner;
			InsertBelowPartial(newChild, sibling);

			CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, newChild));
		}
		partial void InsertBelowPartial(Visual newChild, Visual sibling);

		/// <summary>
		/// Moves a child of this collection directly below <paramref name="sibling"/>, or to the top when it is null.
		/// Unlike a remove and an insert, the child stays attached, so its animations keep running.
		/// </summary>
		internal void Move(Visual child, Visual sibling)
		{
			if (ReferenceEquals(child, sibling))
			{
				return;
			}

			var oldIndex = _visuals.IndexOf(child);
			if (oldIndex < 0)
			{
				throw new ArgumentException("The child is not in this collection.", nameof(child));
			}

			var newIndex = sibling is null ? _visuals.Count - 1 : IndexOfSibling(sibling);
			if (newIndex > oldIndex && sibling is not null)
			{
				// The sibling moves down one place when the child leaves from below it.
				newIndex--;
			}

			_visuals.RemoveAt(oldIndex);
			_visuals.Insert(newIndex, child);

			if (newIndex != oldIndex)
			{
				CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Move, child, newIndex, oldIndex));
			}
		}

		private int IndexOfSibling(Visual sibling)
		{
			var index = _visuals.IndexOf(sibling);
			if (index < 0)
			{
				throw new ArgumentException("The sibling is not in this collection.", nameof(sibling));
			}

			return index;
		}

		// As on WinUI, a visual is in one collection at most, once: it has to be removed before it is inserted again.
		private static void EnsureNoParent(Visual newChild)
		{
			if (newChild.Parent is not null)
			{
				throw new ArgumentException("The visual already has a parent.", nameof(newChild));
			}
		}

		public void Remove(Visual child)
		{
			var index = _visuals.IndexOf(child);
			if (index >= 0)
			{
				RemoveAt(index, child);
			}
		}

		/// <summary>
		/// Removes <paramref name="child"/> if it is at <paramref name="index"/>, without searching for it.
		/// </summary>
		internal bool RemoveIfAt(Visual child, int index)
		{
			if ((uint)index >= (uint)_visuals.Count || !ReferenceEquals(_visuals[index], child))
			{
				return false;
			}

			RemoveAt(index, child);
			return true;
		}

		private void RemoveAt(int index, Visual child)
		{
			_visuals.RemoveAt(index);
			child.Parent = null;
			RemovePartial(child);

			CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Remove, child));
		}
		partial void RemovePartial(Visual child);

		public void RemoveAll()
		{
			// Snapshot the removed items so subscribers (e.g. ContainerVisual.skia.cs) that need
			// to react to detach can still see them. NotifyCollectionChangedAction.Reset must not
			// carry changedItems per BCL contract, so we report each removal individually.
			Visual[] removed = null;
			if (CollectionChanged is not null && _visuals.Count > 0)
			{
				removed = _visuals.ToArray();
			}

			foreach (var child in _visuals)
			{
				child.Parent = null;
			}
			_visuals.Clear();
			RemoveAllPartial();

			if (CollectionChanged is { } handler)
			{
				if (removed is not null)
				{
					foreach (var item in removed)
					{
						handler(this, new(NotifyCollectionChangedAction.Remove, (object)item));
					}
				}

				handler(this, new(NotifyCollectionChangedAction.Reset));
			}
		}
		partial void RemoveAllPartial();

		public IEnumerator<Visual> GetEnumerator() => _visuals.GetEnumerator();

		IEnumerator IEnumerable.GetEnumerator() => _visuals.GetEnumerator();
	}
}
