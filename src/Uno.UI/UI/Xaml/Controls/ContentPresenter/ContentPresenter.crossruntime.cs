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
	// lets go of the element it presents, so that a content property can take it. Content keeps naming it.
	// Uno specific: so does a hidden one that hasn't been measured with it (WinUI's wouldn't have taken it yet), or when another
	// presenter is about to show it (toPresenter; WinUI's layout fails there).
	internal bool TryReleaseContent(UIElement element, bool toPresenter = false)
	{
		if (!ReferenceEquals(Content, element)
			|| !ReferenceEquals(ContentTemplateRoot, element)
			|| (IsActiveInVisualTree && !((toPresenter || IsMeasureDirty) && IsHidden(this))))
		{
			return false;
		}

		ContentTemplateRoot = null;
		_dataTemplateUsedLastUpdate = null;

		if (IsActiveInVisualTree)
		{
			// Hidden: measured when it is shown again (as if just added), not by a layout pass before that.
			ResetLayoutFlags();
		}
		else
		{
			InvalidateMeasure();
		}

		return true;
	}

	// The Content element, or null (logged) when another element lists it: CContentPresenter::ApplyTemplate fails with E_INVALIDARG.
	// Uno specific: in the live tree, it takes the element from a presenter that lets go of it (TryReleaseContent).
	private UIElement? GetPresentableContent()
	{
		if (Content is not UIElement element)
		{
			return null;
		}

		if (element.GetParentElement() is { } parent && !ReferenceEquals(parent, this)
			&& !(IsActiveInVisualTree && parent is ContentPresenter presenter && presenter.TryReleaseContent(element, toPresenter: true)))
		{
			if (parent is ContentPresenter holder)
			{
				holder._refusedPresenter = new(this);
			}

			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().LogError($"{this.GetDebugName()} can't present its Content: it is already the child of another element.");
			}

			return null;
		}

		return element;
	}

	// The last presenter that couldn't take the element this one shows: it tries again (at measure) when this one is collapsed.
	private WeakReference<ContentPresenter>? _refusedPresenter;

	private void RetryRefusedPresenter()
	{
		if (_refusedPresenter is { } reference)
		{
			_refusedPresenter = null;
			if (reference.TryGetTarget(out var presenter))
			{
				presenter.InvalidateMeasure();
			}
		}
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
