#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Extensions;
using Uno.UI.NativeElementHosting;
using Uno.UI.Xaml.Core;
using Uno.UI.Xaml.Input;

namespace Uno.UI.Runtime;

// The place of hosted native elements in the XAML tab order while accessibility is off. Those with a focusable ancestor
// come right after it; the others, called loose here, between the XAML tab stops around them.
internal partial class BrowserNativeElementHostingExtension
{
	/// <param name="Before">The XAML tab stop before the element; where Tab cycles, that of the first element is the last one.</param>
	/// <param name="IsFirst">Whether no XAML tab stop comes before the element in its scope.</param>
	private readonly record struct LoosePosition(DependencyObject? Before, DependencyObject? After, bool IsFirst);

	/// <summary>
	/// Moves browser focus to the first (or last) tab stop in the native elements whose nearest focusable ancestor is
	/// <paramref name="owner"/>.
	/// </summary>
	/// <returns>Whether a native element took the focus.</returns>
	internal static bool TryFocusNativeElement(DependencyObject? owner, bool last)
		=> owner is not null && TryFocusAny(GetAttachedHosts(owner), last);

	/// <summary>
	/// Moves browser focus into the native elements that Tab reaches from a XAML tab stop, or from outside the app when it is
	/// null, before the next XAML one.
	/// </summary>
	internal static bool TryFocusNativeElementNextTo(FocusManager focusManager, DependencyObject? from, bool forward)
	{
		if (_hosts.Count == 0)
		{
			return false;
		}

		if (from is null)
		{
			if (WebAssemblyWindowWrapper.Instance.Window?.RootElement is not { } window || VisualTree.GetForElement(window)?.ActiveRootVisual is not { } root)
			{
				return false;
			}

			var edge = forward ? focusManager.GetFirstFocusableElement(root) : focusManager.GetLastFocusableElement(root);
			return TryFocusNativeElementAtEdge(focusManager, popup: null, edge, first: forward);
		}

		if (forward)
		{
			return TryFocusNativeElement(from, last: false)
				|| TryFocusAny(GetLooseHosts(focusManager, from, focusManager.GetNextTabStop(from), GetCycleScope(from)), last: false);
		}

		var before = focusManager.GetPreviousTabStop(from);
		return TryFocusAny(GetLooseHosts(focusManager, before, from, GetCycleScope(from)), last: true)
			// The only tab stop where Tab cycles: going back from it reaches it again from behind.
			|| (ReferenceEquals(before, from) && TryFocusNativeElement(from, last: true));
	}

	/// <summary>
	/// Moves browser focus into the loose native elements before the first XAML tab stop of a popup, or of the page when it is
	/// null, or after the last one.
	/// </summary>
	internal static bool TryFocusNativeElementAtEdge(FocusManager focusManager, UIElement? popup, DependencyObject? edge, bool first)
		=> TryFocusAny(GetLooseHosts(focusManager, first ? null : edge, first ? edge : null, popup), last: !first);

	/// <summary>
	/// Moves browser focus from a native element to the one next to it in the tab order.
	/// </summary>
	/// <param name="target">Where XAML focus goes on when there is none: the element's focusable ancestor, or the next XAML
	/// tab stop, or null past the end of the app's tab order.</param>
	internal static bool TryFocusNextNativeElement(FocusManager focusManager, ContentPresenter presenter, bool forward, out DependencyObject? target)
	{
		target = presenter.FindNativeElementFocusTarget();
		if (target is not null)
		{
			return TryFocusAny(GetAttachedHosts(target), last: !forward, after: presenter)
				|| (forward && TryFocusAny(GetLooseHosts(focusManager, target, focusManager.GetNextTabStop(target), GetCycleScope(target)), last: false));
		}

		var position = GetLoosePosition(focusManager, presenter);
		target = forward ? position.After : position.Before;
		var hosts = GetLooseHosts(focusManager, position.Before, position.After, GetCycleScope(presenter));
		return TryFocusAny(hosts, last: !forward, after: presenter)
			// A popup with no XAML tab stop keeps Tab too.
			|| (target is null && presenter.GetRootOfPopupSubTree() is not null && TryFocusAny(hosts, last: !forward));
	}

	private static bool TryFocusAny(IEnumerable<BrowserNativeElementHostingExtension> hosts, bool last, ContentPresenter? after = null)
	{
		var ordered = last ? hosts.Reverse() : hosts;
		if (after is not null)
		{
			ordered = ordered.SkipWhile(host => host._presenter != after).Skip(1);
		}

		var focused = ordered.FirstOrDefault(host => NativeMethods.FocusTabStop(((BrowserHtmlElement)host._presenter.Content).ElementId, last));
		// No control takes the XAML focus for a loose element, which would scroll it into view.
		focused?._presenter.StartBringIntoView();
		return focused is not null;
	}

	// The z-index is the render order, which follows the tree as the XAML tab order does.
	private static List<BrowserNativeElementHostingExtension> GetAttachedHosts(DependencyObject? owner)
		=> _hosts.Values
			.Select(host => host.TryGetTarget(out var extension) ? extension : null)
			.OfType<BrowserNativeElementHostingExtension>()
			.Where(host => host._presenter is { IsNativeElementAttached: true, Content: BrowserHtmlElement } presenter
				&& ReferenceEquals(presenter.FindNativeElementFocusTarget(), owner))
			.OrderBy(host => host._zIndex)
			.ToList();

	/// <summary>
	/// Gets the loose native elements between two neighbouring XAML tab stops, where null is the edge of the page or popup.
	/// </summary>
	/// <param name="scope">The element that Tab can't leave, if any.</param>
	private static List<BrowserNativeElementHostingExtension> GetLooseHosts(FocusManager focusManager, DependencyObject? before, DependencyObject? after, UIElement? scope)
	{
		var found = new List<(BrowserNativeElementHostingExtension Host, bool IsFirst)>();
		foreach (var host in GetAttachedHosts(owner: null))
		{
			if (scope is not null && !scope.IsAncestorOf(host._presenter))
			{
				continue;
			}

			var position = GetLoosePosition(focusManager, host._presenter);
			var isBetween = position.IsFirst
				? ReferenceEquals(position.After, after)
					// Without any XAML tab stop, tell the page from a popup over it.
					&& (after is not null || (before is null && (scope is not null || host._presenter.GetRootOfPopupSubTree() is null)))
				: ReferenceEquals(position.Before, before);
			if (isBetween)
			{
				found.Add((host, position.IsFirst));
			}
		}

		// Where Tab cycles, those after the last tab stop come before those ahead of the first one.
		return found.OrderBy(entry => entry.IsFirst).Select(entry => entry.Host).ToList();
	}

	private static LoosePosition GetLoosePosition(FocusManager focusManager, ContentPresenter presenter)
	{
		var scope = GetCycleScope(presenter);
		var first = scope is null ? null : focusManager.GetFirstFocusableElement(scope);
		if (scope is not null && first is null)
		{
			return new(null, null, IsFirst: true);
		}

		var before = focusManager.GetPreviousTabStop(presenter);
		return new(before, focusManager.GetNextTabStop(presenter), before is null || (first is not null && ComesBefore(presenter, first)));
	}

	/// <summary>
	/// Gets the nearest ancestor that Tab can't leave: one that cycles, or the root of a popup.
	/// </summary>
	private static UIElement? GetCycleScope(DependencyObject? element)
	{
		for (; element is not null; element = VisualTreeHelper.GetParent(element))
		{
			if (element is UIElement { TabFocusNavigation: KeyboardNavigationMode.Cycle } || VisualTreeHelper.GetParent(element) is PopupRoot)
			{
				return element as UIElement;
			}
		}

		return null;
	}

	private static bool ComesBefore(DependencyObject element, DependencyObject other)
	{
		var path = new List<DependencyObject>();
		for (var ancestor = element; ancestor is not null; ancestor = VisualTreeHelper.GetParent(ancestor))
		{
			path.Add(ancestor);
		}

		for (var child = other; VisualTreeHelper.GetParent(child) is { } parent; child = parent)
		{
			if (path.IndexOf(parent) is var index and > 0)
			{
				var branch = path[index - 1];
				return FocusProperties.GetFocusChildrenInTabOrder(parent).FirstOrDefault(sibling => sibling == branch || sibling == child) == branch;
			}
		}

		return false;
	}
}
