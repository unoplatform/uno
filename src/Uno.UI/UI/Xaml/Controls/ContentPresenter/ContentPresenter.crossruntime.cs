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
	// It was left without its Content element while hidden: it let go of it (TryReleaseContent), or another element held it. It takes
	// the element when it is shown, if that is free by then. Only read while it has no root.
	private bool _takesContentWhenShown;

	partial void RegisterContentTemplateRoot() => AddTemplateChild(ContentTemplateRoot);

	partial void UnregisterContentTemplateRoot() => RemoveTemplateChild();

	// MUX Reference ContentPresenter.cpp, CContentPresenter::PerformEmergencyInvalidation: outside the live tree, the presenter
	// lets go of the element it presents, so that a content property can take it. Content keeps naming it.
	// Uno specific: so does a hidden one that never measured it (WinUI's wouldn't have taken it yet), or when another presenter is
	// about to show it (toPresenter; WinUI's layout fails there).
	internal bool TryReleaseContent(UIElement element, bool toPresenter = false)
	{
		if (!ReferenceEquals(Content, element)
			|| !ReferenceEquals(ContentTemplateRoot, element)
			|| (IsActiveInVisualTree && !((toPresenter || !element.IsFirstMeasureDone) && IsHidden(this))))
		{
			return false;
		}

		ContentTemplateRoot = null;
		_dataTemplateUsedLastUpdate = null;

		_takesContentWhenShown = IsActiveInVisualTree;

		return true;
	}

	// The Content element, or null (logged) when another element lists it: CContentPresenter::ApplyTemplate fails with E_INVALIDARG.
	// Uno specific: in the live tree, it takes the element from a presenter that lets go of it (TryReleaseContent). A hidden
	// presenter doesn't log: WinUI never measures it, so two holders of one Content are fine while only one of them is visible.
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

			_takesContentWhenShown = IsHidden(this);
			if (!_takesContentWhenShown && this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().LogError($"{this.GetDebugName()} can't present its Content: it is already the child of another element.");
			}

			return null;
		}

		return element;
	}

	// Uno specific: tries again to take an element that a hidden presenter, or one out of the live tree, holds, or that this one was
	// left without while hidden: if another element still has that one, it is logged now.
	private void RetryPresentingContent()
	{
		if (ContentTemplateRoot is null
			&& Content is UIElement content
			&& (_takesContentWhenShown
				|| (content.GetParentElement() is ContentPresenter holder && (!holder.IsActiveInVisualTree || IsHidden(holder)))))
		{
			SetUpdateTemplate();
		}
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
