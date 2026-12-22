#if WINAPPSDK
using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;

namespace Uno.UI.Samples.Tests;

// TEMPORARY diagnostics for https://github.com/unoplatform/uno/issues/27020, revert before merging.
// UITEST_FOCUS_TRACE=1 logs every focus change and window content swap.
partial class UnitTestsControl
{
	private static readonly bool _focusTrace = Environment.GetEnvironmentVariable("UITEST_FOCUS_TRACE") == "1";
	private static string _traceTest = "";

	private static void InitializeFocusTrace()
	{
		if (_focusTrace)
		{
			FocusManager.GotFocus += (_, e) => TraceFocus("got " + Describe(e.NewFocusedElement));
			FocusManager.LostFocus += (_, e) => TraceFocus("lost " + Describe(e.OldFocusedElement));
		}
	}

	private static void TraceFocusTest(string test) => _traceTest = test;

	private static void TraceFocusMarker(string marker)
	{
		if (_focusTrace)
		{
			var focused = TestServices.WindowHelper.XamlRoot is { } xamlRoot ? FocusManager.GetFocusedElement(xamlRoot) : null;
			TraceFocus($"{marker}, focused: {Describe(focused)}");
		}
	}

	private static void TraceFocus(string message) => Console.WriteLine($"[FOCUS-TRACE] {message} ({_traceTest})");

	private static string Describe(object element)
	{
		if (element is not FrameworkElement fe)
		{
			return element?.GetType().Name ?? "null";
		}

		DependencyObject top = fe;
		while (VisualTreeHelper.GetParent(top) is { } parent)
		{
			top = parent;
		}

		var inTree = TestServices.WindowHelper.XamlRoot?.Content is { } content && IsAncestor(content, fe);
		return $"{fe.GetType().Name} '{fe.Name}' loaded={fe.IsLoaded} inTree={inTree} top={top.GetType().Name}";
	}

	private static bool IsAncestor(DependencyObject ancestor, DependencyObject element)
	{
		for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
		{
			if (current == ancestor)
			{
				return true;
			}
		}

		return false;
	}
}
#endif
