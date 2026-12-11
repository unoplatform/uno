using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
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

		// A child added again to the parent it already has is listed twice (WinUI throws); removals from that parent then
		// keep finding the first entry. Rare, so kept outside the element: null unless it ever happened.
		private static ConditionalWeakTable<UIElement, object> _parentsWithDuplicateChildren;
		private static readonly object _duplicateChildrenMarker = new();

		private bool MayHaveDuplicateChildren => _parentsWithDuplicateChildren?.TryGetValue(this, out _) == true;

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
