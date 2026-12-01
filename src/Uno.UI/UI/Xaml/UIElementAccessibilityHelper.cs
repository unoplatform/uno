#nullable enable

using System;
using Microsoft.UI.Xaml;

namespace Uno.Helpers;

internal static class UIElementAccessibilityHelper
{
	internal static Action<UIElement, UIElement, int?>? ExternalOnChildAdded { get; set; }
	internal static Action<UIElement, UIElement>? ExternalOnChildRemoved { get; set; }
	internal static Action<UIElement>? ExternalOnTextControlStateChanged { get; set; }
	internal static Action<UIElement>? ExternalOnItemContainerPrepared { get; set; }

	internal static void NotifyTextControlStateChanged(UIElement element)
		=> ExternalOnTextControlStateChanged?.Invoke(element);

	// A recycled container is re-prepared in place: no child is added or removed, but it now represents another item.
	internal static void NotifyItemContainerPrepared(UIElement container)
		=> ExternalOnItemContainerPrepared?.Invoke(container);
}
