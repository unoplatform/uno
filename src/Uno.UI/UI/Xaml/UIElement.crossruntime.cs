using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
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

		// The element that lists this one as a child: only AddChild parents an element's visual to another's, so a null
		// visual parent answers with one read. A collected parent's visual lets go of this one (as WinUI's collection
		// destructor clears its children's association).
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

		internal void RemoveFromParentElement() => GetParentElement()?.RemoveChild(this);

		// Collapsed, or in something collapsed: layout doesn't reach it.
		internal static bool IsHidden(UIElement element)
		{
			for (var current = element; current is not null; current = current.GetParentElement())
			{
				if (current.Visibility == Visibility.Collapsed)
				{
					return true;
				}
			}

			return false;
		}

		// Throws as WinUI's CDOCollection::PreAddToCollection does when another element lists the child, whether or not that
		// element is in the live tree; WinUI's indexer reaches it too, as its SetAt inserts the new element before it removes the
		// old one. (WinUI's OnAssociationFailure first frees an element that is only kept for an unload transition or a hide
		// animation; Uno has neither and unparents a removed element at once.)
		// WinUI reports this as a COMException with HRESULT 0x800F1000; Uno throws InvalidOperationException with it.
		internal static void EnsureCanBeChild(UIElement child)
		{
			if (child?._visual?.Parent is null || child.GetParentElement() is null)
			{
				return;
			}

			throw new InvalidOperationException(AlreadyChildMessage) { HResult = unchecked((int)0x800F1000) };
		}

		// The same rule for a content property (CDependencyObject::VerifyCanAssociate), which WinUI reports as E_INVALIDARG.
		internal static void EnsureCanBeContent(UIElement child, DependencyObject owner, DependencyProperty property = null)
		{
			if (child?._visual?.Parent is null || child.GetParentElement() is not { } parent || ReferenceEquals(parent, owner))
			{
				return;
			}

			// Uno specific: a presenter that is hidden or stands by holds the value without taking the element, as a WinUI presenter
			// that is never measured does. So does a hidden ContentControl while the parent hasn't been measured with the element.
			if (owner is ContentPresenter { IsStandingBy: true }
				|| ((owner is ContentPresenter || (owner is ContentControl && parent.IsMeasureDirty)) && IsHidden((UIElement)owner)))
			{
				return;
			}

			// WinUI asks the old parent to let go first (PerformEmergencyInvalidation), which only a ContentPresenter does.
			if (parent is ContentPresenter presenter && presenter.TryReleaseContent(child))
			{
				// ContentControl, Popup and Viewbox then take the element as their logical child (CFrameworkElement::AddLogicalChild),
				// which fails while the ContentControl whose presenter let go still holds it (measured: the presenter stays empty).
				if (GetLogicalChildOwner(owner, property) is { } newOwner
					&& GetLogicalContentHolder(presenter, child) is { } holder
					&& !ReferenceEquals(holder, newOwner))
				{
					throw new InvalidOperationException(AlreadyChildMessage)
					{
						HResult = unchecked((int)0x800F1000),
						Data = { [AlreadyChildKey] = true },
					};
				}

				return;
			}

			// Uno specific: what a control's dropped template still shows goes to its new holder, so a control templated again keeps
			// its content. WinUI's result depends on whether the old template is freed by then (measured).
			if (IsInDroppedTemplate(parent, owner))
			{
				child.RemoveFromParentElement();
				return;
			}

			throw new ArgumentException(AlreadyChildMessage, "value") { Data = { [AlreadyChildKey] = true } };
		}

		// The old parent's topmost ancestor is a template root that Control.OnTemplateChanged took out (a subtree the app detached
		// never is), and the new owner isn't in that dropped template.
		private static bool IsInDroppedTemplate(UIElement parent, DependencyObject owner)
		{
			var root = parent;
			while (GetTemplateParent(root) is { } next)
			{
				root = next;
			}

			return Control.IsDroppedTemplateRoot(root) && !(owner is UIElement ownerElement && IsUnder(ownerElement, root));

			// A closed popup's child counts as under its Popup, which is part of the template.
			static UIElement GetTemplateParent(UIElement element)
				=> element.GetParentElement() ?? (element as Controls.Primitives.PopupPanel)?.Popup;

			static bool IsUnder(UIElement element, UIElement root)
			{
				for (var current = element; current is not null; current = GetTemplateParent(current))
				{
					if (ReferenceEquals(current, root))
					{
						return true;
					}
				}

				return false;
			}
		}

		// The control that would take the element as its logical child; a set that comes from a template binding doesn't
		// (AddLogicalChild lets a template-bound content property through). Uno's Viewbox keeps its Child in a Border, whose
		// Child can't be template-bound (Viewbox.Child isn't a dependency property), so it never takes that exemption.
		private static DependencyObject GetLogicalChildOwner(DependencyObject owner, DependencyProperty property)
		{
			var newOwner = owner switch
			{
				ContentControl contentControl when IsContentLogical(contentControl) => owner,
				Controls.Primitives.Popup => owner,
				Border border when border.GetParentElement() is Viewbox viewbox => viewbox,
				_ => null,
			};

			return newOwner is not null && property is not null && owner.GetTemplatedParent() is not null
				&& (owner.IsPropertyTemplateBound(property) || Data.BindingExpression.IsApplyingTemplateBinding(owner, property))
				? null
				: newOwner;
		}

		// WinUI's logical parent of an element a ContentPresenter shows: the ContentControl whose Content it is. A control whose
		// Content is template-bound leaves that to its templated parent, if that one holds the element as its own Content.
		internal static ContentControl GetLogicalContentHolder(ContentPresenter presenter, UIElement child)
		{
			var holder = presenter.GetTemplatedParent() as ContentControl;
			while (holder is not null && ReferenceEquals(holder.Content, child) && IsContentLogical(holder))
			{
				if (!holder.IsPropertyTemplateBound(ContentControl.ContentProperty))
				{
					return IsInRecycledContainer(holder) ? null : holder;
				}

				holder = holder.GetTemplatedParent() as ContentControl;
			}

			return null;

			// An item container its items control has recycled (out of its panel, waiting to be reused): the item template it
			// shows no longer holds the item's element, so the container that shows the item now can take it (as on WinUI, measured).
			static bool IsInRecycledContainer(UIElement element)
			{
				for (var current = element.GetParentElement(); current is not null; current = current.GetParentElement())
				{
					if (current.IsGeneratedContainer)
					{
						return !current.IsActiveInVisualTree && current.GetParentElement() is null;
					}
				}

				return false;
			}
		}

		// WinUI's ItemsControl makes the content of the containers it generates not logical (SetContentIsNotLogical).
		private static bool IsContentLogical(ContentControl contentControl)
			=> !contentControl.IsGeneratedContainer
				&& (contentControl.IsOwnContainer || contentControl.GetValue(ItemsControl.ItemsControlForItemContainerProperty) is not WeakReference<ItemsControl>);

		internal static bool IsAlreadyChildError(Exception error) => error is ArgumentException or InvalidOperationException && error.Data.Contains(AlreadyChildKey);

		// For a control that hands content to a part of its template while the template is applied. An element that another
		// element lists moves to the part when the control takes it (as WinUI's ScrollViewer and AppBarButton do, measured);
		// otherwise it stays where it is and the error is logged, as a template binding applied with the template does.
		internal static void SetTemplatePartValue(DependencyObject part, DependencyProperty property, object value, bool takesElement = false)
		{
			if (takesElement && value is UIElement element && element.GetParentElement() is { } parent && !ReferenceEquals(parent, part))
			{
				element.RemoveFromParentElement();
			}

			try
			{
				part.SetValue(property, value);
			}
			catch (Exception error) when (IsAlreadyChildError(error))
			{
				if (_log.IsEnabled(LogLevel.Error))
				{
					_log.Error($"Failed to set [{property.Name}] on [{part.GetType()}] while its template is applied ({error.Message})", error);
				}
			}
		}

		private const string AlreadyChildMessage = "Element is already the child of another element.";

		// Marks the exception, so that bindings tell it from other errors.
		private static readonly object AlreadyChildKey = new();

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
