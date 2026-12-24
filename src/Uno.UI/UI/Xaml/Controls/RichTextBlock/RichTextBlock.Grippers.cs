#nullable enable

using System;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Internal;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

partial class RichTextBlock
{
	private GripperHost? _gripperHost;

	// Test hook: the pair of selection grippers when they are currently showing, otherwise null.
	internal (CaretWithStemAndThumb start, CaretWithStemAndThumb end)? SelectionGrippersForTesting
		=> _gripperHost?.VisibleGrippersForTesting;

	/// <summary>
	/// Drives the touch selection grippers of a RichTextBlock and its overflow pages: the selection is the manager's, in
	/// text container offsets, and a gripper stands on whichever element draws its end.
	/// </summary>
	private sealed class GripperHost : ITextSelectionGripperHost, IGripperTextSurface
	{
		private readonly RichTextBlock _master;
		private TextSelectionGripperPresenter? _presenter;
		private bool _shown;

		public GripperHost(RichTextBlock master) => _master = master;

		public (CaretWithStemAndThumb start, CaretWithStemAndThumb end)? VisibleGrippersForTesting => _presenter?.VisibleGrippersForTesting;

		public bool IsManipulated => _presenter?.IsManipulated ?? false;

		public void Show()
		{
			if (!_master.IsTextSelectionEnabled)
			{
				return;
			}

			_presenter ??= new TextSelectionGripperPresenter(this);
			_shown = true;
			_presenter.Update();
		}

		public void Hide()
		{
			_shown = false;
			_presenter?.Hide();
		}

		public void Update() => _presenter?.Update();

		private void GetSelection(out uint start, out uint end)
		{
			(start, end) = (0, 0);
			if (_master._pSelectionManager?.GetTextSelection() is { } selection)
			{
				selection.GetStartTextPosition(out var startPosition);
				selection.GetEndTextPosition(out var endPosition);
				startPosition.GetOffset(out start);
				endPosition.GetOffset(out end);
			}
		}

		#region ITextSelectionGripperHost

		IGripperTextSurface ITextSelectionGripperHost.GripperTextSurface => this;

		// Ancestor-clipped, as a TextBlock's: each page is culled against its own visible region.
		Rect ITextSelectionGripperHost.GetClipBounds(UIElement element) => element.GetGlobalBoundsWithOptions(
			ignoreClipping: false,
			ignoreClippingOnScrollContentPresenters: false,
			useTargetInformation: false);

		GripperMode ITextSelectionGripperHost.GripperMode => _shown ? GripperMode.Both : GripperMode.Hidden;

		int ITextSelectionGripperHost.SelectionLowerIndex
		{
			get
			{
				GetSelection(out var start, out _);
				return (int)start;
			}
		}

		int ITextSelectionGripperHost.SelectionUpperIndex
		{
			get
			{
				GetSelection(out _, out var end);
				return (int)end;
			}
		}

		void ITextSelectionGripperHost.SetGripperSelection(int start, int end)
		{
			if (_master._pSelectionManager is { } manager && start != end)
			{
				manager.SelectFromGripper((uint)Math.Min(start, end), (uint)Math.Max(start, end));
			}
		}

		// A RichTextBlock only shows Both-mode grippers over a selection: there's no caret to move.
		void ITextSelectionGripperHost.MoveGripperCaret(int index) { }

		void ITextSelectionGripperHost.ScrollForGripper(bool isEndGripper) { }

		void ITextSelectionGripperHost.OnGripperPressed(PointerRoutedEventArgs args) => TextControlFlyoutHelper.CloseIfOpen(_master.SelectionFlyout);

		void ITextSelectionGripperHost.OnGripperPointerLost() { }

		// As a held selection: the manager hides the grippers and shows them again when the menu closes.
		void ITextSelectionGripperHost.RequestGripperContextMenu(PointerRoutedEventArgs args)
			=> _master._pSelectionManager?.ShowContextMenu(args.GetCurrentPoint(null).Position, isSelectionEmpty: false, showGrippersOnDismiss: true);

		void ITextSelectionGripperHost.QueueGripperSelectionFlyout(PointerRoutedEventArgs args, bool allowEmptySelection)
		{
			// The only flyout update that no press on the text precedes: a record left by an earlier press isn't this tap's.
			_master._selectionAtFlyoutClosingPress = null;
			_master.QueueUpdateSelectionFlyoutVisibility(args.Pointer.PointerDeviceType, args.GetCurrentPoint(_master).Position);
		}

		// Both grippers sit on the selection's ends: a tap on either keeps the selection.
		bool ITextSelectionGripperHost.OnGripperTapped(PointerPoint press, int anchorIndex)
		{
			Show();
			return true;
		}

		#endregion

		#region IGripperTextSurface

		XamlRoot IGripperTextSurface.XamlRoot => _master.XamlRoot!;

		// The pages paint in bands and replay recordings, so no single paint call marks a redraw; the presenter's
		// per-frame pass keeps the handles on the selection while they show.
		event EventHandler IGripperTextSurface.Redrawn
		{
			add { }
			remove { }
		}

		bool IGripperTextSurface.TryGetCaretRect(int index, bool isEnd, out Rect rect, out UIElement element)
		{
			// The gravity WinUI places a gripper with (TextSelectionManager::NotifyGripperPositionChanged): a selection's start
			// on its first character, its end after its last, so each stays on its own page at a break.
			var gravity = isEnd ? TextGravity.LineBackwardCharacterBackward : TextGravity.LineForwardCharacterForward;
			(FrameworkElement Owner, RichTextBlockView View)? last = null;
			for (var (owner, view, next) = First(); owner is not null; (owner, view, next) = Next(next))
			{
				if (view is null)
				{
					continue;
				}

				if (view.ContainsPosition((uint)index, gravity))
				{
					return TryGetCaretRect(owner, view, (uint)index, gravity, out rect, out element);
				}

				if (view.GetContentLength() > 0)
				{
					last = (owner, view);
				}
			}

			// A selection that takes in a paragraph's end reaches past the last character drawn: the handle stands after it.
			if (last is { } page && page.View.GetContentStartPosition() + page.View.GetContentLength() is var end && (uint)index > end)
			{
				return TryGetCaretRect(page.Owner, page.View, end, TextGravity.LineBackwardCharacterBackward, out rect, out element);
			}

			(rect, element) = (default, _master);
			return false;
		}

		private static bool TryGetCaretRect(FrameworkElement owner, RichTextBlockView view, uint position, TextGravity gravity, out Rect rect, out UIElement element)
		{
			// A position with no line of its own (an empty paragraph) borrows the nearest drawn one on the page:
			// an end handle the one before it, a start handle the one after it.
			var backward = gravity == TextGravity.LineBackwardCharacterBackward;
			var first = view.GetContentStartPosition();
			var last = first + view.GetContentLength();
			element = owner;
			for (var p = position; p >= first && p <= last; p = backward ? p - 1 : p + 1)
			{
				view.TextPositionToPixelPosition(p, gravity, out var x, out _, out _, out var lineTop, out var lineHeight, out _, out _);
				if (lineHeight > 0)
				{
					rect = new Rect(x, lineTop, 0, lineHeight);
					return true;
				}

				if (p == (backward ? first : last))
				{
					break;
				}
			}

			rect = default;
			return false;
		}

		int IGripperTextSurface.GetIndexAt(Point rootPoint)
		{
			// The page under the point, else the nearest one: a finger past a page's edge keeps selecting on it.
			FrameworkElement? best = null;
			RichTextBlockView? bestView = null;
			var bestDistance = double.MaxValue;
			for (var (owner, view, next) = First(); owner is not null; (owner, view, next) = Next(next))
			{
				if (view is null || view.GetContentLength() == 0 || !owner.IsLoaded)
				{
					continue;
				}

				var bounds = owner.TransformToVisual(null).TransformBounds(new Rect(default, owner.RenderSize));
				var dx = Math.Max(0, Math.Max(bounds.Left - rootPoint.X, rootPoint.X - bounds.Right));
				var dy = Math.Max(0, Math.Max(bounds.Top - rootPoint.Y, rootPoint.Y - bounds.Bottom));
				var distance = dx * dx + dy * dy;
				if (distance < bestDistance)
				{
					(best, bestView, bestDistance) = (owner, view, distance);
				}
			}

			if (best is null || bestView is null || best.TransformToVisual(null).Inverse is not { } toLocal)
			{
				return -1;
			}

			var point = toLocal.TransformPoint(rootPoint);
			point.Y = Math.Clamp(point.Y, 0, Math.Max(0, best.RenderSize.Height - 1));
			return (int)bestView.PixelPositionToTextPosition(point, false, out _);
		}

		private (FrameworkElement? Owner, RichTextBlockView? View, RichTextBlockOverflow? Next) First()
			=> (_master, _master.GetSingleElementTextView(), _master.GetNext());

		private static (FrameworkElement? Owner, RichTextBlockView? View, RichTextBlockOverflow? Next) Next(RichTextBlockOverflow? overflow)
			=> (overflow, overflow?.GetSingleElementTextView(), overflow?.GetNext());

		#endregion
	}
}
