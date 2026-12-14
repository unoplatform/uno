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
			_visuals.Insert(0, newChild);
			newChild.Parent = _owner;
			InsertAtBottomPartial(newChild);

			CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, newChild));
		}
		partial void InsertAtBottomPartial(Visual newChild);

		public void InsertAtTop(Visual newChild)
		{
			_visuals.Insert(_visuals.Count, newChild);
			newChild.Parent = _owner;
			InsertAtTopPartial(newChild);

			CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, newChild));
		}
		partial void InsertAtTopPartial(Visual newChild);

		public void InsertBelow(Visual newChild, Visual sibling)
		{
			var index = IndexOfSibling(sibling);
			// "Below" means earlier in the list (rendered before the sibling).
			_visuals.Insert(index, newChild);
			newChild.Parent = _owner;
			InsertBelowPartial(newChild, sibling);

			CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, newChild));
		}
		partial void InsertBelowPartial(Visual newChild, Visual sibling);

		/// <summary>
		/// Moves a child that is already in this collection so it is rendered just above <paramref name="sibling"/>.
		/// Unlike removing and inserting it again, the child stays attached (its animations keep running).
		/// </summary>
		internal void MoveAbove(Visual child, Visual sibling) => Move(child, sibling, above: true);

		/// <summary>
		/// Moves a child that is already in this collection so it is rendered just below <paramref name="sibling"/>.
		/// Unlike removing and inserting it again, the child stays attached (its animations keep running).
		/// </summary>
		internal void MoveBelow(Visual child, Visual sibling) => Move(child, sibling, above: false);

		private void Move(Visual child, Visual sibling, bool above)
		{
			var oldIndex = _visuals.IndexOf(child);
			if (oldIndex < 0 || ReferenceEquals(child, sibling) || !_visuals.Contains(sibling))
			{
				return;
			}

			_visuals.RemoveAt(oldIndex);
			var newIndex = _visuals.IndexOf(sibling) + (above ? 1 : 0);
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

		public void Remove(Visual child)
		{
			if (_visuals.Remove(child))
			{
				child.Parent = null;
				RemovePartial(child);

				CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Remove, child));
			}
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
