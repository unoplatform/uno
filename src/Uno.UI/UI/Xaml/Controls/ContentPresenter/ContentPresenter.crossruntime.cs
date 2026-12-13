#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Uno.Foundation.Logging;
using Uno.UI.Extensions;
using Uno.UI.Xaml.Controls;

namespace Microsoft.UI.Xaml.Controls;

partial class ContentPresenter
{
	partial void RegisterContentTemplateRoot() => AddTemplateChild(ContentTemplateRoot);

	partial void UnregisterContentTemplateRoot() => RemoveTemplateChild();

	// MUX Reference ContentPresenter.cpp, CContentPresenter::PerformEmergencyInvalidation: outside the live tree, the presenter
	// lets go of the element it presents as its Content (Invalidate(true)), so that a content property can take it. Content
	// keeps naming the element; back in the tree while the element is elsewhere, the presenter shows nothing (GetPresentableContent).
	internal bool TryReleaseContent(UIElement element)
	{
		if (IsActiveInVisualTree || !ReferenceEquals(Content, element) || !ReferenceEquals(ContentTemplateRoot, element))
		{
			return false;
		}

		ContentTemplateRoot = null;
		_dataTemplateUsedLastUpdate = null;
		InvalidateMeasure();
		return true;
	}

	// The Content element, unless another element lists it (the presenter let go of it outside the live tree, TryReleaseContent).
	// WinUI's CContentPresenter::ApplyTemplate fails with E_INVALIDARG there, raised from layout; Uno logs it and presents nothing.
	private UIElement? GetPresentableContent()
	{
		if (Content is not UIElement element)
		{
			return null;
		}

		if (element.GetParentElement() is { } parent && !ReferenceEquals(parent, this))
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().LogError($"{this.GetDebugName()} can't present its Content: it is already the child of another element.");
			}

			return null;
		}

		return element;
	}

	// MUX Reference ContentPresenter.cpp, tag winui3/release/2.5.1
	// Uno-specific: WinUI returns the first child; Uno returns the template root so subclasses can keep extra children before it.
	private protected virtual UIElement? GetTemplateChildNoRef() => ContentTemplateRoot;

	private protected virtual void AddTemplateChild(UIElement child) => AddChild(child);

	// Uno-specific: WinUI clears all children (ContentPresenter.cpp:1141), Uno removes only the template root so chrome children survive.
	// TODO Uno: FxCallbacks::ContentPresenter_OnChildrenCleared is not ported.
	private protected virtual void RemoveTemplateChild()
	{
		if (ContentTemplateRoot is { } root)
		{
			RemoveChild(root);
		}
	}
}
