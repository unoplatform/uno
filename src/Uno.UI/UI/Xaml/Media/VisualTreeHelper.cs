#nullable disable // Not supported by WinUI yet
//#define TRACE_HIT_TESTING

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Uno.Collections;

using Uno.UI;
using Uno.UI.Extensions;
using Uno.UI.Xaml.Core;
using Windows.Foundation;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using WinUICoreServices = Uno.UI.Xaml.Core.CoreServices;
using static Uno.Extensions.Matrix3x2Extensions;
using static Uno.Extensions.EnumerableExtensions;

#if TRACE_HIT_TESTING
using System.Runtime.CompilerServices;
using System.Text;
using Uno.Disposables;
#endif

using _View = Microsoft.UI.Xaml.UIElement;
using _ViewGroup = Microsoft.UI.Xaml.UIElement;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Shapes;
using System.Runtime.InteropServices;

namespace Microsoft.UI.Xaml.Media
{
	public partial class VisualTreeHelper
	{
		internal VisualTreeHelper()
		{
		}

		[Uno.NotImplemented]
		public static void DisconnectChildrenRecursive(UIElement element)
		{
			throw new NotSupportedException();
		}

		public static IEnumerable<UIElement> FindElementsInHostCoordinates(Point intersectingPoint, UIElement/* ? */ subtree)
			=> FindElementsInHostCoordinates(intersectingPoint, subtree, false);

		[Uno.NotImplemented]
		public static IEnumerable<UIElement> FindElementsInHostCoordinates(Rect intersectingRect, UIElement/* ? */ subtree)
		{
			throw new NotSupportedException();
		}

		public static IEnumerable<UIElement> FindElementsInHostCoordinates(Point intersectingPoint, UIElement/* ? */ subtree, bool includeAllElements)
		{
			if (subtree != null)
			{
				if (IsElementIntersecting(intersectingPoint, subtree))
				{
					yield return subtree;
				}

				foreach (var child in subtree.GetChildren())
				{
					var uiElement = child;
					var canTest = includeAllElements
						|| (uiElement.IsHitTestVisible && uiElement.IsViewHit());

					if (canTest)
					{
						if (IsElementIntersecting(intersectingPoint, uiElement))
						{
							yield return uiElement;
						}

						foreach (var subChild in FindElementsInHostCoordinates(intersectingPoint, uiElement, includeAllElements))
						{
							yield return subChild;
						}
					}
				}
			}
		}

		private static bool IsElementIntersecting(Point intersectingPoint, UIElement uiElement)
		{
			// offset from GetLayoutSlot is dropped, since it is already included in TransformToVisual
			var transform = uiElement.TransformToVisual(null);
			var rect = LayoutInformation.GetLayoutSlot(uiElement) with { Location = default };
			var absRect = transform.TransformBounds(rect);
			var result = absRect.Contains(intersectingPoint);

			return result;
		}

		[Uno.NotImplemented]
		public static IEnumerable<UIElement> FindElementsInHostCoordinates(Rect intersectingRect, UIElement/* ? */ subtree, bool includeAllElements)
		{
			throw new NotSupportedException();
		}

		// Both accessors below walk the children by index rather than through LINQ. Enumerating a
		// MaterializableList goes through its Materialized copy -- a fresh List<T> whenever the collection
		// has been touched -- and LINQ additionally boxes the enumerator. These two run for every element
		// on every measure (FrameworkElement.HasTemplateChild) and for every node of every tree walk.
		public static DependencyObject/* ? */ GetChild(DependencyObject reference, int childIndex)
		{
			// Matches ElementAtOrDefault: any out-of-range index yields null. Negative indices are rejected
			// up front so they stay O(1), as they were with ElementAtOrDefault's own short-circuit.
			if (childIndex < 0 || reference is not UIElement element)
			{
				return null;
			}

			var children = element.GetChildren();
			if (element._elementStubChildrenCount == 0)
			{
				return childIndex < children.Count ? children[childIndex] : null;
			}

			for (var i = 0; i < children.Count; i++)
			{
				var child = children[i];
				if (child is ElementStub)
				{
					continue;
				}

				if (childIndex == 0)
				{
					return child;
				}

				childIndex--;
			}

			return null;
		}

		public static int GetChildrenCount(DependencyObject reference)
		{
			if (reference is not UIElement element)
			{
				return 0;
			}

			var children = element.GetChildren();
			if (element._elementStubChildrenCount == 0)
			{
				return children.Count;
			}

			var count = 0;
			for (var i = 0; i < children.Count; i++)
			{
				if (children[i] is not ElementStub)
				{
					count++;
				}
			}

			return count;
		}

		internal static int GetViewGroupChildrenCount(_ViewGroup reference)
			=> reference.GetChildren().Count;

		internal static void AddView(_ViewGroup parent, _View child, int index)
		{
#if __CROSSRUNTIME__
			parent.AddChild(child, index);
#else
			throw new NotSupportedException("AddView not implemented on this platform.");
#endif
		}

		internal static void AddView(_ViewGroup parent, _View child)
		{
			parent.AddChild(child);
		}

		internal static void RemoveView(_ViewGroup parent, _View child)
		{
#if __CROSSRUNTIME__
			parent.RemoveChild(child);
#else
			throw new NotSupportedException("RemoveView not implemented on this platform.");
#endif
		}

		public static IReadOnlyList<Popup> GetOpenPopups(Window window)
		{
			if (window.RootElement?.XamlRoot?.VisualTree is { } visualTree)
			{
				return GetOpenPopups(visualTree);
			}

			return Array.Empty<Popup>();
		}

		private static IReadOnlyList<Popup> GetOpenFlyoutPopups(XamlRoot xamlRoot)
		{
			if (xamlRoot is null)
			{
				throw new ArgumentNullException(nameof(xamlRoot));
			}

			return GetOpenPopups(xamlRoot.VisualTree)
				.Where(p => p.IsForFlyout)
				.ToList()
				.AsReadOnly();
		}

		public static IReadOnlyList<Popup> GetOpenPopupsForXamlRoot(XamlRoot xamlRoot)
		{
			if (xamlRoot is null)
			{
				throw new ArgumentNullException(nameof(xamlRoot));
			}

			return GetOpenPopups(xamlRoot.VisualTree);
		}

		private static IReadOnlyList<Popup> GetOpenPopups(VisualTree visualTree)
		{
			if (visualTree?.PopupRoot is not { } popupRoot)
			{
				return Array.Empty<Popup>();
			}

			return popupRoot.GetOpenPopups();
		}

		public static DependencyObject/* ? */ GetParent(DependencyObject reference)
		{
			if (reference is TextElement textElement)
			{
				var host = textElement.GetContainingFrameworkElement();

				if (host is not { IsInLiveTree: true })
				{
					return null;
				}

				if (reference is Hyperlink)
				{
					return host;
				}

				throw UnexpectedParentException();
			}

			if (reference is not UIElement)
			{
				if (reference is null)
				{
					throw UnexpectedParentException();
				}

				// WinUI checks the live tree before the type: a non-live DependencyObject returns null,
				// and only a live object that isn't a UIElement reaches the throw below.
				if (!reference.IsActive)
				{
					return null;
				}

				throw UnexpectedParentException();
			}

			var realParent = GetParentCore(reference);

			// WinUI's GetRelative keeps walking while the parent is not a UIElement,
			// so the result is always a UIElement (or null).
			while (realParent is not null and not UIElement)
			{
				realParent = realParent.GetParent() as DependencyObject;
			}

			return realParent;
		}

		private static COMException UnexpectedParentException()
			=> new COMException("Catastrophic failure", unchecked((int)0x8000FFFF));

		/// <summary>
		/// The lenient parent lookup used internally (logical parent, visual parent fallback, popup panel skip),
		/// which is also used by <c>DependencyObjectExtensions.GetParentInternal</c>.
		/// </summary>
		internal static DependencyObject/* ? */ GetParentCore(DependencyObject reference)
		{
			DependencyObject realParent = null;

			realParent ??= reference.GetParent() as DependencyObject;

			if (realParent is null && reference is _ViewGroup uiElement)
			{
				return uiElement.GetVisualTreeParent() as DependencyObject;
			}

			if (realParent is PopupPanel)
			{
				// Skip the popup panel and go to PopupRoot instead.
				realParent = GetParentCore(realParent);
			}

			return realParent;
		}

		internal static void CloseAllPopups(XamlRoot xamlRoot)
		{
			if (xamlRoot is null)
			{
				throw new ArgumentNullException(nameof(xamlRoot));
			}

			foreach (var popup in GetOpenPopups(xamlRoot.VisualTree))
			{
				popup.IsOpen = false;
			}
		}

		internal static void CloseLightDismissPopups(XamlRoot xamlRoot)
		{
			if (xamlRoot is null)
			{
				throw new ArgumentNullException(nameof(xamlRoot));
			}

			foreach (var popup in GetOpenPopups(xamlRoot.VisualTree).Where(p => p.IsLightDismissEnabled))
			{
				popup.IsOpen = false;
			}
		}

		internal static void CloseAllFlyouts(XamlRoot xamlRoot)
		{
			foreach (var popup in GetOpenFlyoutPopups(xamlRoot))
			{
				popup.IsOpen = false;
			}
		}

#nullable enable
		internal static IEnumerable<T> GetChildren<T>(DependencyObject view)
			=> (view as _ViewGroup)
				?.GetChildren()
				.OfType<T>()
				?? Enumerable.Empty<T>();

#if __CROSSRUNTIME__
		// This overload is more performant than GetChildren(DependecnyObject) below.
		// As the parameter type is more specific, the compiler will prefer it when the argument is UIElement.
		internal static MaterializableList<UIElement> GetChildren(UIElement element)
			=> element._children;
#endif

		internal static IEnumerable<DependencyObject> GetChildren(DependencyObject view)
			=> GetChildren<DependencyObject>(view);

		internal static void AddChild(UIElement view, UIElement child)
		{
#if __CROSSRUNTIME__
			view.AddChild(child);
#else
			throw new NotImplementedException("AddChild not implemented on this platform.");
#endif
		}

		internal static void RemoveChild(UIElement view, UIElement child)
		{
#if __CROSSRUNTIME__
			view.RemoveChild(child);
#else
			throw new NotImplementedException("AddChild not implemented on this platform.");
#endif
		}

		internal static UIElement ReplaceChild(UIElement view, int index, UIElement child)
		{
			throw new NotImplementedException("ReplaceChild not implemented on this platform.");
		}

		internal static void ClearChildren(UIElement view)
		{
#if __CROSSRUNTIME__
			view.ClearChildren();
#else
			throw new NotImplementedException("ClearChildren not implemented on this platform.");
#endif
		}

		internal static readonly GetHitTestability DefaultGetTestability = elt => (elt.GetHitTestVisibility(), DefaultGetTestability!);

		internal static (UIElement? element, Branch? stale) HitTest(
			Point position,
			UIElement? root,
			GetHitTestability? getTestability,
			StalePredicate? isStale,
			string tracingEntryPoint,
			int tracingEntryLine,
			string? tracingReason)
		{
#if TRACE_HIT_TESTING
			using var _ = BEGIN_TRACE();
			TRACE($"HIT_TEST [{tracingEntryPoint!.ToUpperInvariant()}@{tracingEntryLine}{(tracingReason is null ? "" : "--" + tracingReason)}] @{position.ToDebugString()}");
#endif

			if (root is not null)
			{
				return SearchDownForTopMostElementAt(root, position, root, getTestability ?? DefaultGetTestability, isStale);
			}

			return default;
		}

		internal static (UIElement? element, Branch? stale) HitTest(
			Point position,
			UIElement? root,
			GetHitTestability? getTestability = null,
			StalePredicate? isStale = null
#if TRACE_HIT_TESTING
			, [CallerMemberName] string caller = "")
		{
			using var _ = BEGIN_TRACE();
			TRACE($"HIT_TEST [{caller!.ToUpperInvariant()}] @{position.ToDebugString()}");
#else
			)
		{
#endif
			if (root is not null)
			{
				return SearchDownForTopMostElementAt(root, position, root, getTestability ?? DefaultGetTestability, isStale);
			}

			return default;
		}

		/// <param name="root">
		/// Root element for coordinate transforms. All <see cref="UIElement.GetTransform"/>
		/// calls use this as the target so that <paramref name="position"/> is correctly
		/// interpreted in the root's coordinate space. When equal to the visual tree root,
		/// hit-testing works in window-absolute coordinates (standard path). When set to a
		/// subtree element, hit-testing is scoped to that subtree with coordinates relative
		/// to it (used by the scoped <see cref="Windows.UI.Input.Preview.Injection.InputInjector"/>
		/// to bypass design-time overlays — spec 045).
		/// </param>
		/// <param name="position">
		/// On skia: The position relative to <paramref name="root"/>.
		/// Everywhere else: The position relative to the parent (i.e. the position in parent coordinates).
		/// </param>
		internal static (UIElement? element, Branch? stale) SearchDownForTopMostElementAt(
			UIElement root,
			Point position,
			UIElement element,
			GetHitTestability getVisibility,
			StalePredicate? isStale)
		{
			var stale = default(Branch?);
			(var elementHitTestVisibility, getVisibility) = getVisibility(element);

#if TRACE_HIT_TESTING
			using var _ = SET_TRACE_SUBJECT(element);
			TRACE($"- hit test visibility: {elementHitTestVisibility}");
#endif

			// If the element is not hit testable, do not even try to validate it nor its children.
			if (elementHitTestVisibility == HitTestability.Collapsed)
			{
				// Even if collapsed, if the element is stale, we search down for the real stale leaf
				if (isStale?.Method.Invoke(element) ?? false)
				{
					stale = SearchDownForStaleBranch(element, isStale.Value);
				}

				TRACE($"> NOT FOUND (Element is HitTestability.Collapsed) | stale branch: {stale?.ToString() ?? "-- none --"}");
				return (default, stale);
			}

			// LayoutSlotWithMarginsAndAlignments is the region where the element was arranged by its parent.
			// This is expressed in parent coordinate space
			TRACE($"- layoutSlot (rel to parent): {element.LayoutSlotWithMarginsAndAlignments.ToDebugString()}");
			if (element.IsScrollPort)
				TRACE($"- scroller: {element.ScrollOffsets.ToDebugString()}");
			if (element is ScrollViewer sv)
				TRACE($"- scroll viewer: zoom={sv.ZoomFactor:F2}");
			if (element.RenderTransform is { } tr)
				TRACE($"- renderTransform: {tr.ToMatrix(element.RenderTransformOrigin, element.ActualSize.ToSize())}");

#if __SKIA__
			var elementToRoot = UIElement.GetTransform(element, root);

			// The maximum region where the current element and its children might draw themselves
			// This is expressed in the window (absolute) coordinate space.
			var clippingBounds = element.Visual.GetArrangeClipPathInElementCoordinateSpace() is { } clipping
				? elementToRoot.Transform(clipping)
				: Rect.Infinite;
			if (element.Visual.Clip?.GetBounds(element.Visual) is { } clip)
			{
				clippingBounds = clippingBounds.IntersectWith(elementToRoot.Transform(clip)) ?? default;
			}

			// Clip target to the implicit transition clip (uielement.cpp BoundsTestInternalImpl)
			if (element.TransitionTarget is { HasClipAnimation: true } transitionTarget)
			{
				var transitionClip = new Rect(0, 0, element.Visual.Size.X, element.Visual.Size.Y);
				transitionTarget.TransformBounds(ref transitionClip);
				clippingBounds = clippingBounds.IntersectWith(elementToRoot.Transform(transitionClip)) ?? default;
			}

			TRACE($"- clipping (absolute): {clippingBounds.ToDebugString()}");

			// The region where the current element draws itself.
			// Be aware that children might be out of this rendering bounds if no clipping defined.
			// This is expressed in the window (absolute) coordinate space.
			var renderingBounds = elementToRoot.Transform(new Rect(new Point(), element.LayoutSlotWithMarginsAndAlignments.Size)).IntersectWith(clippingBounds) ?? Rect.Empty;
			TRACE($"- rendering (absolute): {renderingBounds.ToDebugString()}");
#else
			// First compute the transformation between the element and its parent coordinate space
			var matrix = Matrix3x2.Identity;
			element.ApplyRenderTransform(ref matrix);
			element.ApplyLayoutTransform(ref matrix);
			element.ApplyElementCustomTransform(ref matrix);
			element.ApplyFlowDirectionTransform(ref matrix);

			TRACE($"- transform to parent: [{matrix.M11:F2},{matrix.M12:F2} / {matrix.M21:F2},{matrix.M22:F2} / {matrix.M31:F2},{matrix.M32:F2}]");

			// Build 'position' in the current element coordinate space
			var posRelToElement = matrix.Inverse().Transform(position);
			TRACE($"- position relative to element: {posRelToElement.ToDebugString()} | relative to parent: {position.ToDebugString()}");

			// Second compute the transformations applied locally.
			// This is somehow the difference between the "XAML coordinate space" and the effective coordinate space.
			matrix = Matrix3x2.Identity;
			element.ApplyRenderTransform(ref matrix, ignoreOrigin: true);
			matrix.Translation = default; //
			element.ApplyElementCustomTransform(ref matrix);
			element.ApplyFlowDirectionTransform(ref matrix);
			matrix = matrix.Inverse();

			// The maximum region where the current element and its children might draw themselves
			// This is expressed in element coordinate space.
			var clippingBounds = element.Viewport is { IsInfinite: false } clipping ? matrix.Transform(clipping) : Rect.Infinite;
			TRACE($"- clipping (rel to element): {clippingBounds.ToDebugString()}");

			// The region where the current element draws itself.
			// Be aware that children might be out of this rendering bounds if no clipping defined.
			// This is expressed in element coordinate space.
			var renderingBounds = matrix.Transform(new Rect(new Point(), element.LayoutSlotWithMarginsAndAlignments.Size));
			renderingBounds = renderingBounds.IntersectWith(clippingBounds) ?? Rect.Empty;
			TRACE($"- rendering (rel to element): {renderingBounds.ToDebugString()}");
#endif

#if __SKIA__
			var testPosition = position;
#else
			var testPosition = posRelToElement;
#endif
			// Validate that the pointer is in the bounds of the element
			if (!clippingBounds.Contains(testPosition))
			{
				// Even if out of bounds, if the element is stale, we search down for the real stale leaf
				if (isStale is { } stalePredicate)
				{
					if (stalePredicate.Method(element))
					{
						TRACE($"- Is {stalePredicate.Name}");

						stale = SearchDownForStaleBranch(element, stalePredicate);
					}
					else
					{
						TRACE($"- Is NOT {stalePredicate.Name}");
					}
				}

				TRACE($"> NOT FOUND (Out of the **clipped** bounds) | stale branch: {stale?.ToString() ?? "-- none --"}");
				return (default, stale);
			}

			// Validate if any child is an acceptable target
			var children = GetManagedVisualChildren(element);
			var isChildStale = isStale;

			// We only take ZIndex into account on skia, which supports Canvas.Zindex for non-canvas panels.
			// Once Canvas.ZIndex renders correctly elsewhere, remove the conditional OrderBy
			// https://github.com/unoplatform/uno/issues/325
			using var child = children
#if __SKIA__
				// On Skia and Wasm, we can get concrete data structure (MaterializableList in this case) instead of IEnumerable<T>.
				// It has an efficient "ReverseEnumerator". This will also avoid the boxing allocations of the enumerator when it's a struct.
				.GetReverseSortedEnumerator(UIElementToCanvasZIndex);
#else
				.Reverse()
				.GetEnumerator();
#endif

			while (child.MoveNext())
			{
				var childResult = SearchDownForTopMostElementAt(root, testPosition, child.Current!, getVisibility, isChildStale);

				// If we found a stale element in child sub-tree, keep it and stop looking for stale elements
				if (childResult.stale is not null)
				{
					stale = childResult.stale;
					isChildStale = null;
				}

				// If we found an acceptable element in the child's sub-tree, job is done!
				if (childResult.element is not null)
				{
					if (isChildStale is { } childStalePredicate) // Also indicates that stale is null
					{
						// If we didn't find any stale root in previous children or in the child's sub tree,
						// we continue to enumerate sibling children to detect a potential stale root.

						TRACE($"+ Searching for stale {childStalePredicate.Name} branch.");

						while (child.MoveNext())
						{
#if TRACE_HIT_TESTING
							using var __ = SET_TRACE_SUBJECT(child.Current);
#endif

							if (childStalePredicate.Method(child.Current))
							{
								TRACE($"- Is {childStalePredicate.Name}");

								stale = SearchDownForStaleBranch(child.Current!, childStalePredicate);

#if TRACE_HIT_TESTING
								while (child.MoveNext())
								{
									using var ___ = SET_TRACE_SUBJECT(child.Current);
									if (childStalePredicate.Method(child.Current))
									{
										//Debug.Assert(false);
										TRACE($"- Is {childStalePredicate.Name} ***** INVALID: Only one branch can be considered as stale at once! ****");
									}
									TRACE($"> Ignored since leaf and stale branch has already been found.");
								}
#endif

								break;
							}
							else
							{
								TRACE($"- Is NOT {childStalePredicate.Name}");
							}
						}
					}
#if TRACE_HIT_TESTING
					else
					{
						while (child.MoveNext())
						{
							using var __ = SET_TRACE_SUBJECT(child.Current);
							TRACE($"> Ignored since leaf has already been found and no stale branch to find.");
						}
					}
#endif

					TRACE($"> found child: {childResult.element.GetDebugName()} | stale branch: {stale?.ToString() ?? "-- none --"}");
					return (childResult.element, stale);
				}
			}

			// We didn't find any child at the given position, validate that element can be touched,
			// and the position is in actual bounds(which might be different than the clipping bounds)
			if (elementHitTestVisibility == HitTestability.Visible
				&& renderingBounds.Contains(testPosition)
				// TODO: Those HitTest should be provided by the `getVisibility`. SearchDownForTopMostElementAt is NOT about hit-testing (even if derived from and used by)
#if __SKIA__
				&& element.HitTest(elementToRoot.Inverse().Transform(testPosition))
#endif
				)
			{
				TRACE($"> LEAF! ({element.GetDebugName()} is the OriginalSource) | stale branch: {stale?.ToString() ?? "-- none --"}");
				return (element, stale);
			}
			else
			{
				// If no stale element found yet, validate if the current is stale.
				// Note: no needs to search down for stale child, we already did it!
				if (isStale?.Method.Invoke(element) ?? false)
				{
					stale = new Branch(element, stale?.Leaf ?? element);
				}

				TRACE($"> NOT FOUND (HitTestability.Invisible or out of the **render** bounds) | stale branch: {stale?.ToString() ?? "-- none --"}");
				return (default, stale);
			}
		}

		private static Branch SearchDownForStaleBranch(UIElement staleRoot, StalePredicate isStale)
			=> new(staleRoot, SearchDownForLeafCore(staleRoot, isStale));

		internal static UIElement SearchDownForLeaf(UIElement root, StalePredicate predicate)
		{
#if TRACE_HIT_TESTING
			using var trace = ENSURE_TRACE();
#endif
			return SearchDownForLeafCore(root, predicate);
		}

		private static UIElement SearchDownForLeafCore(UIElement root, StalePredicate predicate)
		{
			// We only take ZIndex into account on skia, which supports Canvas.Zindex for non-canvas panels.
			// Once Canvas.ZIndex renders correctly elsewhere, remove the conditional OrderBy
			// https://github.com/unoplatform/uno/issues/325
			using var enumerator = GetManagedVisualChildren(root)
#if __SKIA__
				// On Skia and Wasm, we can get concrete data structure (MaterializableList in this case) instead of IEnumerable<T>.
				// It has an efficient "ReverseEnumerator". This will also avoid the boxing allocations of the enumerator when it's a struct.
				.GetReverseSortedEnumerator(UIElementToCanvasZIndex);
#else
				.Reverse()
				.GetEnumerator();
#endif

			while (enumerator.MoveNext())
			{
				var child = enumerator.Current;
#if TRACE_HIT_TESTING
				SET_TRACE_SUBJECT(child);
#endif

				if (predicate.Method(child))
				{
					TRACE($"- Is {predicate.Name}");
					return SearchDownForLeafCore(child, predicate);
				}
				else
				{
					TRACE($"- Is NOT {predicate.Name}");
				}
			}

			return root;
		}

#if __SKIA__
		// This is used with MaterializableList.GetReverseSortedEnumerator
		private static int UIElementToCanvasZIndex(UIElement element)
			=> element.Visual.ZIndex; // Equivalent to GetValue(Canvas.ZIndexProperty) on skia
#endif

		/// <summary>
		/// Enumerates the ancestors of <paramref name="o"/>, following <see cref="FrameworkElement.Parent"/>.
		/// </summary>
		internal static IEnumerable<DependencyObject> EnumerateLogicalAncestors(DependencyObject o)
		{
			while ((o as FrameworkElement)?.Parent is { } parent)
			{
				yield return parent;
				o = parent;
			}
		}

		/// <summary>
		/// Enumerates the ancestors of <paramref name="o"/>, following <see cref="GetParent"/>.
		/// </summary>
		internal static IEnumerable<DependencyObject> EnumerateVisualTreeAncestors(DependencyObject o)
		{
			if (o is null)
			{
				yield break;
			}

			while (GetParent(o) is { } parent)
			{
				yield return o = parent;
			}
		}

		/// <summary>
		/// Enumerates the ancestors of <paramref name="view"/>, following <see cref="FrameworkElement.VisualParent"/>.
		/// </summary>
		internal static IEnumerable<UIElement> EnumerateVisualParents(UIElement view)
		{
			var ancestor = view.GetVisualTreeParent();
			while (ancestor != null)
			{
				yield return ancestor;
				ancestor = ancestor.GetVisualTreeParent();
			}
		}

		/// <summary>
		/// Enumerates the direct children of <paramref name="o"/>, using <see cref="GetChildrenCount"/> and <see cref="GetChild"/>.
		/// </summary>
		internal static IEnumerable<DependencyObject> EnumerateChildren(DependencyObject o)
		{
			var count = GetChildrenCount(o);
			for (var i = 0; i < count; i++)
			{
				yield return GetChild(o, i);
			}
		}

		/// <summary>
		/// Enumerates the descendants of <paramref name="o"/> in depth-first order, using <see cref="GetChildrenCount"/> and <see cref="GetChild"/>.
		/// </summary>
		internal static IEnumerable<DependencyObject> EnumerateDescendants(DependencyObject o)
		{
			foreach (var child in EnumerateChildren(o))
			{
				yield return child;

				foreach (var descendant in EnumerateDescendants(child))
				{
					yield return descendant;
				}
			}
		}

		/// <summary>
		/// Enumerates the descendants of <paramref name="view"/> in depth-first order, walking the raw child list,
		/// so the x:Load placeholders (<see cref="ElementStub"/>) that <see cref="GetChild"/> skips are included.
		/// </summary>
		/// <param name="maxDepth">0 for the direct children only, n for n + 1 levels; null for no limit.</param>
		internal static IEnumerable<UIElement> EnumerateRawDescendants(UIElement view, int? maxDepth = null)
		{
			foreach (var child in view.GetChildren())
			{
				yield return child;

				if (maxDepth is null or > 0)
				{
					foreach (var descendant in EnumerateRawDescendants(child, maxDepth - 1))
					{
						yield return descendant;
					}
				}
			}
		}

		#region Helpers
		internal static Func<IEnumerable<UIElement>, IEnumerable<UIElement>> Except(UIElement element)
			=> children => children.Except(element);

		internal static Func<IEnumerable<UIElement>, IEnumerable<UIElement>> SkipUntil(UIElement element)
			=> children => SkipUntilCore(element, children);

		private static IEnumerable<UIElement> SkipUntilCore(UIElement element, IEnumerable<UIElement> children)
		{
			using var enumerator = children.GetEnumerator();
			while (enumerator.MoveNext() && enumerator.Current != element)
			{
			}

			if (!enumerator.MoveNext())
			{
				yield break;
			}

			while (enumerator.MoveNext())
			{
				yield return enumerator.Current;
			}
		}

		internal static IEnumerable<UIElement> GetManagedVisualChildren(object view)
			=> view is _ViewGroup elt
				? GetManagedVisualChildren(elt)
				: Enumerable.Empty<UIElement>();

		internal static MaterializableList<UIElement> GetManagedVisualChildren(_View view)
			=> view._children;

		internal static MaterializableList<UIElement>.ReverseEnumerator GetManagedVisualChildrenReversedEnumerator(_View view)
			=> view._children.GetReverseEnumerator();

		internal static MaterializableList<UIElement>.ReverseReduceEnumerator GetManagedVisualChildrenReversedEnumerator(_View view, Predicate<UIElement> predicate)
			=> view._children.GetReverseEnumerator(predicate);
		#endregion

		#region HitTest tracing
#if TRACE_HIT_TESTING
		[ThreadStatic]
		private static StringBuilder? _trace;

		[ThreadStatic]
		private static UIElement? _traceSubject;

		private static IDisposable BEGIN_TRACE()
		{
			_trace = new StringBuilder();

			return Disposable.Create(() =>
			{
				Debug.WriteLine(_trace.ToString());
				_trace = null;
			});
		}

		private static IDisposable ENSURE_TRACE()
			=> _trace is null ? BEGIN_TRACE() : Disposable.Empty;

		private static IDisposable SET_TRACE_SUBJECT(UIElement element)
		{
			if (_trace is { })
			{
				var previous = _traceSubject;
				_traceSubject = element;

				_trace.AppendLine(_traceSubject.GetDebugIdentifier());

				return Disposable.Create(() => _traceSubject = previous);
			}
			else
			{
				return Disposable.Empty;
			}
		}
#endif

		[Conditional("TRACE_HIT_TESTING")]
		private static void TRACE(FormattableString msg)
		{
#if TRACE_HIT_TESTING
			if (_trace is { })
			{
				_trace.Append(_traceSubject.GetDebugIndent(subLine: true));
				_trace.Append(' ');
				_trace.Append(Uno.Extensions.FormattableExtensions.ToStringInvariant(msg));
				_trace.Append("\r\n");
			}
#endif
		}
		#endregion

		internal struct Branch
		{
			public static Branch ToPublicRoot(UIElement leaf)
				=> new Branch(
					leaf.XamlRoot?.VisualTree?.RootElement ?? throw new InvalidOperationException("Element must be part of a visual tree"),
					leaf);

			public Branch(UIElement root, UIElement leaf)
			{
				Root = root;
				Leaf = leaf;
			}

			public readonly UIElement Root;
			public readonly UIElement Leaf;

			public void Deconstruct(out UIElement root, out UIElement leaf)
			{
				root = Root;
				leaf = Leaf;
			}

			/// <summary>
			///
			/// </summary>
			/// <remarks>This method will pass through native element but will enumerate only UIElements</remarks>
			/// <returns></returns>
			public IEnumerable<UIElement> EnumerateLeafToRoot()
			{
				var current = Leaf;

				yield return Leaf;

				while (current != Root)
				{
					var parentDo = GetParent(current);
					while ((current = parentDo as UIElement) is null)
					{
						parentDo = GetParent(parentDo!);
					}

					yield return current;
				}
			}

			public bool Contains(UIElement element)
			{
				var current = Leaf;
				if (current == element)
				{
					return true;
				}

				while (current != Root)
				{
					var parentDo = GetParent(current);
					while ((current = parentDo as UIElement) is null)
					{
						parentDo = GetParent(parentDo!);
					}

					if (current == element)
					{
						return true;
					}
				}

				return false;
			}

			public override string ToString() => $"Root={Root.GetDebugName()} | Leaf={Leaf.GetDebugName()}";
		}
	}
}
