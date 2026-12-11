using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.Collections;
using Uno.Extensions;
using Uno.Foundation;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.Extensions;
using Uno.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using System.Reflection;

using Uno.Core.Comparison;

namespace Microsoft.UI.Xaml
{
	public partial class UIElement : DependencyObject
	{
		internal bool IsActiveInVisualTree { get; private set; }

		private Microsoft.UI.Composition.Compositor _elementVisualCompositor;
		private protected Microsoft.UI.Composition.Compositor ElementVisualCompositor
			=> _elementVisualCompositor ?? Microsoft.UI.Composition.Compositor.GetSharedCompositor();

		private static protected readonly Logger _log = typeof(UIElement).Log();
		private static protected readonly Logger _logDebug = _log.IsEnabled(LogLevel.Debug) ? _log : null;
		private static protected readonly Logger _logTrace = _log.IsEnabled(LogLevel.Trace) ? _log : null;

		private readonly bool _isFrameworkElement;
		internal readonly MaterializableList<UIElement> _children = new MaterializableList<UIElement>();

		// Lets VisualTreeHelper index _children directly while no x:Load placeholder is in it (nearly always).
		internal int _elementStubChildrenCount;

		/// <summary>
		/// The element that lists this one among its children, if any. Within Uno, only <see cref="AddChild"/> parents an
		/// element's visual to another element's visual (and <see cref="RemoveChild"/> or <see cref="ClearChildren"/> takes it
		/// out), so a null visual parent, the common case, answers with one field read.
		/// </summary>
		/// <remarks>
		/// A parent that was garbage-collected without removing its children no longer holds anything: its visual, which
		/// this one still references, is let go here (as WinUI's collection destructor clears its children's association).
		/// </remarks>
		internal UIElement GetParentElement()
		{
			if (_visual?.Parent is not { } parentVisual)
			{
				return null;
			}

			if (parentVisual.Owner is { } owner)
			{
				if (owner.Target is UIElement parent)
				{
					return parent;
				}

				if (!owner.IsAlive)
				{
					parentVisual.Children.Remove(_visual);
				}
			}

			return null;
		}

		/// <summary>
		/// Whether an element lists this one among its children (see <see cref="GetParentElement"/>).
		/// </summary>
		internal bool IsChildOfElement => GetParentElement() is not null;

		/// <summary>
		/// Removes this element from the element that lists it among its children, if any: the first step of moving it
		/// to another parent.
		/// </summary>
		internal void RemoveFromParentElement() => GetParentElement()?.RemoveChild(this);

		/// <summary>
		/// Makes sure <paramref name="child"/> can be given a parent, as WinUI checks an element's association before a
		/// collection (CDOCollection::PreAddToCollection) or a content property (CDependencyObject::VerifyCanAssociate)
		/// accepts it. An element that another element still lists among its children is rejected, before anything changes;
		/// a caller moving it removes it from its parent first. Every rejection goes through here.
		/// </summary>
		/// <param name="isContentProperty">Whether a content property (rather than a collection) takes the element: WinUI
		/// reports E_INVALIDARG then, and E_NER_INVALID_OPERATION otherwise.</param>
		internal static void EnsureCanBeChild(UIElement child, bool isContentProperty)
		{
			if (child?._visual?.Parent is null || child.GetParentElement() is not { } parent)
			{
				return;
			}

			// A parent outside the live tree lets go of the element, so the answer doesn't depend on whether a garbage collection
			// ran: on WinUI a view of a dropped page is rejected until its old parent is collected, and accepted after
			// (measured). Uno accepts it either way, unless an ItemsControl still lists it: that list is alive, as WinUI
			// rejects then, and would claim the element back when it regenerates its containers.
			if (!parent.IsActiveInVisualTree && !IsListedByItemsControl(child, parent))
			{
				// WinUI CContentPresenter::PerformEmergencyInvalidation: a presenter outside the live tree gives up the content
				// it presents. (Uno's presenter shows its content as soon as Content is set, where WinUI's waits for the tree,
				// so this also covers a presenter that was never shown.)
				if (parent is not ContentPresenter presenter || !presenter.TryReleaseContentElement(child))
				{
					parent.RemoveChild(child);
				}

				return;
			}

			if (!FeatureConfiguration.UIElement.ThrowWhenElementAlreadyHasParent)
			{
				MoveFromParentElement(child, parent);
				return;
			}

			Exception error = isContentProperty
				? new ArgumentException("Element is already the child of another element.", "value")
				: new COMException("Element is already the child of another element.", unchecked((int)0x800F1000));
			error.Data[AlreadyChildErrorKey] = true;
			throw error;
		}

		// Whether the ItemsControl whose items host holds the element (as its own container, or within one) lists it.
		private static bool IsListedByItemsControl(UIElement child, UIElement parent)
		{
			for (var current = parent; current is not null; current = current.GetParentElement())
			{
				if (current is Panel { IsItemsHost: true } host)
				{
					return host.ItemsOwner is { } owner && owner.IndexFromItem(child) >= 0;
				}
			}

			return false;
		}

		private static HashSet<Type> _typesMovedFromParent;

		// FeatureConfiguration.UIElement.ThrowWhenElementAlreadyHasParent off: the element moves, as before Uno threw.
		private static void MoveFromParentElement(UIElement child, UIElement parent)
		{
			if ((_typesMovedFromParent ??= new()).Add(child.GetType()) && _log.IsEnabled(LogLevel.Warning))
			{
				_log.LogWarning(
					$"A {child.GetType()} that already has a parent ({parent.GetType()}) was added to another element: it was moved, because " +
					"FeatureConfiguration.UIElement.ThrowWhenElementAlreadyHasParent is false. WinUI throws here; remove the element from its " +
					"parent first. This is logged once per element type.");
			}

			parent.RemoveChild(child);
		}

		private const string AlreadyChildErrorKey = "Uno.UI.ElementAlreadyChild";

		/// <summary>
		/// Whether <paramref name="error"/> is a rejection from <see cref="EnsureCanBeChild"/>.
		/// </summary>
		internal static bool IsAlreadyChildError(Exception error) => error.Data.Contains(AlreadyChildErrorKey);

		/// <summary>
		/// The coercion of a content property: rejects an element that already has a parent (<see cref="EnsureCanBeChild"/>),
		/// so the property keeps its value when it throws.
		/// </summary>
		/// <remarks>
		/// Coercion runs at every precedence, so an element set below a value that wins (a Style value under a local one)
		/// is checked too, and rejected if it has a parent, though it would not be shown.
		/// </remarks>
		internal static object CoerceContentElement(DependencyObject owner, object baseValue, DependencyPropertyValuePrecedences precedence)
		{
			// Uno specific: a ComboBox's selection box borrows the selected element from its item, which keeps it as its
			// content (the item's template presenter shows it again once the box gives it back).
			if (baseValue is UIElement element
				&& element.GetParentElement() is ContentPresenter selectionBox
				&& selectionBox.GetTemplatedParent() is ComboBox comboBox
				&& comboBox.IsSelectionBox(selectionBox)
				&& (owner is ComboBoxItem || owner is ContentPresenter presenter && presenter.GetTemplatedParent() is ComboBoxItem))
			{
				return baseValue;
			}

			EnsureCanBeChild(baseValue as UIElement, isContentProperty: true);
			return baseValue;
		}

		// Even if this a concept of FrameworkElement, the loaded state is handled by the UIElement in order to avoid
		// to cast to FrameworkElement each time a child is added or removed.
		internal bool IsLoaded { get; set; }

		/// <summary>
		/// This flag is transiently set while element is 'loading' but not yet 'loaded'.
		/// </summary>
		internal bool IsLoading { get; private protected set; }

		/// <summary>
		/// Gets the element depth in the visual tree.
		/// ** WARNING** This is set before the FrameworkElement loading event and cleared on unload.
		/// </summary>
		internal int Depth { get; private set; } = int.MinValue;

		internal void RaiseLoaded()
		{
			if (IsLoaded)
			{
				return;
			}

			IsLoading = false;
			IsLoaded = true;

			// Propagate VisualTree to ContextFlyout (matches WinUI UIElement::EnterImpl
			// which calls Enter on the ContextFlyout when entering the tree).
			if (ContextFlyout is { } contextFlyout && this.GetVisualTree() is { } visualTree)
			{
				contextFlyout.SetVisualTree(visualTree);
			}

			// Re-propagate DataContext to mentored children (e.g., ContextFlyout).
			// Their DataContext may have been cleared during a previous unload cycle.
			((DependencyObject)this).RepropagateMentoredChildrenDataContext();

			OnFwEltLoaded();
			UpdateHitTest();
		}

		// Overloads for the FrameworkElement to raise the events
		// (Load/Unload is actually a concept of the FwElement, but it's easier to handle it directly from the UIElement)
		private protected virtual void OnFwEltLoaded() { }
		private protected virtual void OnFwEltUnloaded() { }

		internal void OnElementUnloaded()
		{
			IsLoaded = false;

			// Clear inherited DataContext on mentored children (e.g., ContextFlyout)
			// to break the reference chain FlyoutBase → DataContext → ViewModel.
			// This prevents memory leaks when shared flyouts outlive their placement targets.
			((DependencyObject)this).ClearMentoredChildrenDataContext();

			OnFwEltUnloaded();
			UpdateHitTest();
		}

#if __SKIA__
		private void OnChildAdded(UIElement child)
		{
			if (!child._isFrameworkElement)
			{
				return;
			}

			if (child.IsLoaded)
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"{this.GetDebugName()}: Inconsistent state: child {child} is already loaded (OnChildAdded). Common cause for this is an exception during Unloaded handling.");
				}
			}
			else if (child.IsActiveInVisualTree)
			{
				var context = this.GetContext();
				var eventManager = context.EventManager;
				eventManager.RequestRaiseLoadedEventOnNextTick();
			}
		}

		private void OnChildRemoved(UIElement child)
		{
			child.Shutdown();
			(child as DependencyObject)?.ClearInheritedDataContext();

			var leaveParams = new LeaveParams(IsActiveInVisualTree);
			child.Leave(leaveParams);
		}
#endif

		internal Point GetPosition(Point position, UIElement relativeTo)
			=> TransformToVisual(relativeTo).TransformPoint(position);

		private void ChildEnter(UIElement child, EnterParams @params)
		{
			// Uno TODO: WinUI has much more complex logic than this.
			// WinUI's CDOCollection::ChildEnter always calls child->Enter() (the outer Enter),
			// which calls SetVisualTree. We call EnterImpl directly for live children here,
			// so we must call SetVisualTree explicitly to match WinUI behavior.
			if (@params.IsLive)
			{
				if (@params.VisualTree is not null)
				{
					child.SetVisualTree(@params.VisualTree);
				}

				child.EnterImpl(@params, this.Depth + 1);
			}
			else if (@params.IsForKeyboardAccelerator)
			{
				// Dead enter to propagate keyboard accelerator registration through the subtree.
				child.Enter(@params, int.MinValue);
			}
		}

#if DEBUG

		/// <summary>
		/// Convenience method to find all views with the given name.
		/// </summary>
		public FrameworkElement[] FindViewsByName(string name) => FindViewsByName(name, searchDescendantsOnly: false);


		/// <summary>
		/// Convenience method to find all views with the given name.
		/// </summary>
		/// <param name="searchDescendantsOnly">If true, only look in descendants of the current view; otherwise search the entire visual tree.</param>
		public FrameworkElement[] FindViewsByName(string name, bool searchDescendantsOnly)
		{

			FrameworkElement topLevel = this as FrameworkElement;

			if (!searchDescendantsOnly)
			{
				while (topLevel?.Parent is FrameworkElement newTopLevel)
				{
					topLevel = newTopLevel;
				}
			}

			return GetMatchesInChildren(topLevel).ToArray();

			IEnumerable<FrameworkElement> GetMatchesInChildren(FrameworkElement parent)
			{
				if (parent == null)
				{
					yield break;
				}

				foreach (var subview in parent._children)
				{
					if (subview is FrameworkElement fe && fe.Name == name)
					{
						yield return fe;
					}

					foreach (var match in GetMatchesInChildren(subview as FrameworkElement))
					{
						yield return match;
					}
				}
			}
		}
#endif
	}
}
