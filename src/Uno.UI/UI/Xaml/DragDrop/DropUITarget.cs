#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.DragDrop.Core;
using Windows.Foundation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Extensions;

namespace Microsoft.UI.Xaml
{
	internal class DropUITarget(XamlRoot xamlRoot) : ICoreDropOperationTarget
	{
		// As in WinUI, the drag goes to the element the ordinary hit test finds, AllowDrop or not, then bubbles to its AllowDrop
		// ancestors (DragDropProcessor::ProcessWinRtDragDrop): an element in front of a drop target hides it.
		private static GetHitTestability? _getDropHitTestability;
		private static GetHitTestability GetDropHitTestability => _getDropHitTestability ??= (elt =>
		{
			var testability = elt.GetHitTestVisibility();
			if (testability is not HitTestability.Collapsed)
			{
				testability = GetDragHitTestability(elt, testability);
			}

			return (testability, _getDropHitTestability!);
		});

		// The input layers a drag passes, by WinUI's source:
		// - a popup's light-dismiss layer and overlay (CPopupRoot::BoundsTestChildrenImpl, PointerInputProcessor::HitTestWithLightDismissAwareness;
		//   WinUI lets a drag from another app through only a flyout's layer, Uno lets every drag through every one);
		// - a non-sticky AppBar's overlay, which sits inside the bar (AppBar::SetupOverlayState): Uno's stand-in is the bar's PopupPanel;
		// - a SplitView's light-dismiss layer (SplitView::OnApplyTemplate sets AllowsDragAndDropPassThrough);
		// - a ToolTip, which can't be hit at all (ToolTip::HookupParentPopup).
		// A ContentDialog's smoke, the filled child of its own popup (ContentDialog::PrepareSmokeLayer), blocks it.
		private static HitTestability GetDragHitTestability(UIElement element, HitTestability testability)
			=> element switch
			{
				ToolTip => HitTestability.Collapsed,
				ContentDialogPopupPanel => testability,
				PopupPanel => HitTestability.Invisible,
				_ when SplitView.IsLightDismissLayer(element) => HitTestability.Invisible,
				_ => testability,
			};

		// The UI override and accepted operation of each drop target the drag has been over, until the drag ends.
		private readonly Dictionary<UIElement, (DragUIOverride uiOverride, DataPackageOperation acceptedOperation)> _pendingDropTargets
			= new Dictionary<UIElement, (DragUIOverride uiOverride, DataPackageOperation acceptedOperation)>();

		// The drop target the drag was last over. The UI override is reset when the drag reaches another one.
		private UIElement? _currentDropTarget;

		/// <inheritdoc />
		public IAsyncOperation<DataPackageOperation> EnterAsync(CoreDragInfo dragInfo, CoreDragUIOverride dragUIOverride)
			=> EnterOrOverAsync(dragInfo, dragUIOverride);

		/// <inheritdoc />
		public IAsyncOperation<DataPackageOperation> OverAsync(CoreDragInfo dragInfo, CoreDragUIOverride dragUIOverride)
			=> EnterOrOverAsync(dragInfo, dragUIOverride);

		private IAsyncOperation<DataPackageOperation> EnterOrOverAsync(CoreDragInfo dragInfo, CoreDragUIOverride dragUIOverride)
			=> AsyncOperation.FromTask(async ct =>
			{
				var target = await UpdateTarget(dragInfo, dragUIOverride, ct);
				if (!target.HasValue)
				{
					dragUIOverride.Clear(); // For safety only, this should have already de done in the 'UpdateTarget' if needed.
					return DataPackageOperation.None;
				}

				var (element, args) = target.Value;
				(args.OriginalSource as UIElement)!.RaiseDragEnterOrOver(args);

				if (args.Deferral is { } deferral)
				{
					await deferral.Completed(ct);
				}

				UpdateState(element, args);

				return args.AcceptedOperation;
			});

		/// <inheritdoc />
		public IAsyncAction LeaveAsync(CoreDragInfo dragInfo)
			=> AsyncAction.FromTask(ct =>
			{
				var leaveTasks = _pendingDropTargets.ToArray().Select(RaiseLeave);
				_pendingDropTargets.Clear();
				_currentDropTarget = null;
				Task.WhenAll(leaveTasks);
				return Task.CompletedTask;

				async Task RaiseLeave(KeyValuePair<UIElement, (DragUIOverride uiOverride, DataPackageOperation acceptedOperation)> target)
				{
					var args = new DragEventArgs(target.Key, dragInfo, target.Value.uiOverride);

					target.Key.RaiseDragLeave(args);

					if (args.Deferral is { } deferral)
					{
						await deferral.Completed(ct);
					}
				}
			});

		/// <inheritdoc />
		public IAsyncOperation<DataPackageOperation> DropAsync(CoreDragInfo dragInfo)
			=> AsyncOperation.FromTask(async ct =>
			{
				var target = await UpdateTarget(dragInfo, null, ct);
				if (!target.HasValue)
				{
					return DataPackageOperation.None;
				}

				(_, var args) = target.Value;
				(args.OriginalSource as UIElement)!.RaiseDrop(args);

				if (args.Deferral is { } deferral)
				{
					await deferral.Completed(ct);
				}

				return args.AcceptedOperation;
			});

		private async Task<(UIElement dropTarget, DragEventArgs args)?> UpdateTarget(
			CoreDragInfo dragInfo,
			CoreDragUIOverride? dragUIOverride,
			CancellationToken ct)
		{
			var target = VisualTreeHelper.HitTest(
				dragInfo.Position,
				xamlRoot?.VisualTree.RootElement,
				getTestability: GetDropHitTestability,
				isStale: new StalePredicate(elt => elt.IsDragOver(dragInfo.SourceId), "IsDragOver"));

			// First raise the drag leave event on stale branch if any.
			if (target.stale is { } staleBranch)
			{
				// We need to find the actual leaf drop target to fulfill the leaveArgs
				var leafTarget = staleBranch
					.EnumerateLeafToRoot()
					.Select(elt => (isDragOver: _pendingDropTargets.TryGetValue(staleBranch.Leaf, out var dragState), elt, dragState))
					.FirstOrDefault(t => t.isDragOver);

				var leaveArgs = leafTarget.elt is null // Might happen if the element has been unloaded
					? new DragEventArgs(staleBranch.Leaf, dragInfo, new DragUIOverride(new CoreDragUIOverride()))
					: new DragEventArgs(leafTarget.elt, dragInfo, leafTarget.dragState.uiOverride);

				// We raise the event only up to the stale branch root.
				// This is important for ListView reordering where a Leave would cancel the reordering.
				staleBranch.Leaf.RaiseDragLeave(leaveArgs, upTo: staleBranch.Root);

				if (leaveArgs.Deferral is { } deferral)
				{
					await deferral.Completed(ct);
				}

				// As in WinUI (DropOperationTarget::CheckIfAcceptedOperationShouldBeReset), a target the drag left forgets its accepted
				// operation: coming back to it starts afresh.
				foreach (var leftTarget in _pendingDropTargets.Keys.Where(elt => !elt.IsDragOver(dragInfo.SourceId)).ToArray())
				{
					_pendingDropTargets.Remove(leftTarget);
				}

				// Note: We don't clear the 'dragUIOverride' here as even if we are leaving some UI elements,
				//		 the 'dropTarget' (computed below) might still be the same.
			}

			if (target.element is null)
			{
				// When we don't find any target, we should make sure to reset the uiOverride data
				// as it's the same instance which is re-used by the DragOperation (like UWP).
				_currentDropTarget = null;
				dragUIOverride?.Clear();

				return null;
			}

			// We search here for the real drop target in order to properly associate the 'state' to the element that effectively allows the drop,
			// so we won't reset 'state' and clear 'dragUiOverride' when we are only moving from a nested element to another of the same 'dropTarget'.
			// (like from a LVItem to another one from the same LV).
			var dropTarget = target.element.FindFirstParent<UIElement>(elt => elt.AllowDrop, includeCurrent: true);
			if (dropTarget is null)
			{
				// Neither the element under the pointer nor its ancestors accept drops: nobody gets the drag.
				dragUIOverride?.Clear();

				return null;
			}

			DragEventArgs args;
			if (dropTarget == _currentDropTarget && _pendingDropTargets.TryGetValue(dropTarget, out var state))
			{
				args = new DragEventArgs(target.element!, dragInfo, state.uiOverride)
				{
					AcceptedOperation = state.acceptedOperation
				};
			}
			else
			{
				// When we reach another drop target, even one that the drag was over before, we should make sure to reset the uiOverride data
				// as it's the same instance which is re-used by the DragOperation (like UWP).
				// WinUI clears it once the drag leaves the element that set it (DragDrop::CheckIfCustomVisualShouldBeCleared).
				// It's the responsibility to the new 'target.element', to configure the whole UI override.
				dragUIOverride?.Clear();

				args = new DragEventArgs(target.element!, dragInfo, new DragUIOverride(dragUIOverride ?? new CoreDragUIOverride()));
			}
			_currentDropTarget = dropTarget;

			return (dropTarget, args);
		}

		private void UpdateState(UIElement dropTarget, DragEventArgs args)
		{
			_pendingDropTargets[dropTarget] = (args.DragUIOverride, args.AcceptedOperation);
		}
	}
}
