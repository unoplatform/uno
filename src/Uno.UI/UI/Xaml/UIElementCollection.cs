using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;

namespace Microsoft.UI.Xaml.Controls
{
	public partial class UIElementCollection : ICollection<UIElement>, IEnumerable<UIElement>, IList<UIElement>, INotifyCollectionChanged
	{
		/// <summary>
		/// The owner of this collection.
		/// This is intended to be used to redispatch to a specific instance in ** static ** CollectionChanged handlers.
		/// </summary>
		internal DependencyObject Owner => _owner;

		#region IList implementation

		public int IndexOf(UIElement item)
		{
			return IndexOfCore(item);
		}

		public void Insert(int index, UIElement item)
		{
			item.SetParent(_owner);

			InsertCore(index, item);
			OnChildEntered(item);
			OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, index));
		}

		public void RemoveAt(int index)
		{
			var item = GetAtIndexCore(index);
			if (!UnloadElement(item))
			{
				RemoveAtCore(index);
				item.SetParent(null);
			}

			OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, item, index));
		}

		public UIElement this[int index]
		{
			get { return GetAtIndexCore(index); }
			set
			{
				// TODO Uno: WinUI throws for the element that's already the child at this index too; it's kept a no-op
				// here, as re-parenting it would detach it.
				if (ReferenceEquals(GetAtIndexCore(index), value))
				{
					return;
				}

				ThrowIfAlreadyChild(value);

				value.SetParent(_owner);

				var previousItem = SetAtIndexCore(index, value);
				previousItem.SetParent(null);

				OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, value, previousItem, index));
			}
		}

		#endregion

		// WinUI throws E_NER_INVALID_OPERATION here; setting it anyway would leave the element in two places.
		private void ThrowIfAlreadyChild(UIElement value)
		{
			if (IndexOfCore(value) >= 0)
			{
				throw new InvalidOperationException("Element is already the child of another element.");
			}
		}

		#region ICollection implementation

		public void Add(UIElement item)
		{
#if !__CROSSRUNTIME__ // SetParent is already called in AddCore and calling it here messes up the check inside AddCore for a preexisting parent. VerifyNavigationViewItemToolTipPaneDisplayMode (in DEBUG) fails otherwise because Enter is called multiple times on the same element
			item.SetParent(_owner);
#endif

			AddCore(item);
			OnChildEntered(item);
			OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item));
		}

		public void Clear()
		{
			RemoveAllUnloadingChildren();

			var items = ClearCore();

			var hasItems = false;
			foreach (var item in items)
			{
				hasItems = true;

				if (item is DependencyObject provider)
				{
					item.SetParent(null);
				}
			}

			if (!hasItems)
			{
				return;
			}

			if (_owner is FrameworkElement fe)
			{
				fe.InvalidateMeasure();
			}

			if (!hasItems)
			{
				return;
			}

			OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, items.ToList()));
		}

		public bool Contains(UIElement item)
		{
			return ContainsCore(item);
		}

		public void CopyTo(UIElement[] array, int arrayIndex)
		{
			CopyToCore(array, arrayIndex);
		}

		public bool Remove(UIElement item)
		{
			if (item != null)
			{
				if (item.m_pLayoutTransitionStorage is not null && ContainsCore(item) && UnloadElement(item))
				{
					OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, item));
					return true;
				}

				item.SetParent(null);

				var removed = RemoveCore(item);
				OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, item));
				return removed;
			}
			else
			{
				return false;
			}
		}

		public int Count
		{
			get
			{
				return CountCore();
			}
		}

		public bool IsReadOnly
		{
			get
			{
				return false;
			}
		}

		#endregion

		#region IEnumerable implementation

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

		#endregion

		/// <summary>
		/// Moves the item at the specified index to a new location in the collection.
		/// </summary>
		/// <param name="oldIndex">The zero-based index specifying the location of the item to be moved.</param>
		/// <param name="newIndex">The zero-based index specifying the new location of the item.</param>
		public void Move(uint oldIndex, uint newIndex)
		{
			if (oldIndex >= Count)
			{
				throw new ArgumentOutOfRangeException(nameof(oldIndex));
			}

			if (newIndex >= Count)
			{
				throw new ArgumentOutOfRangeException(nameof(newIndex));
			}

			if (oldIndex == newIndex)
			{
				return;
			}

			MoveCore(oldIndex, newIndex);
			OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, this[(int)newIndex], (int)newIndex, (int)oldIndex));
		}

		public event NotifyCollectionChangedEventHandler CollectionChanged;

		private void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
		{
			CollectionChanged?.Invoke(this, e);
		}
	}
}

