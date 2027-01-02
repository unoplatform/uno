#nullable enable

using System.Diagnostics.CodeAnalysis;
using DirectUI;

namespace Microsoft.UI.Xaml.Controls;

partial class SemanticZoom
{
	// Uno specific: equivalent of the internal DirectUI::VisualStateManager::TryGetState, which looks a VisualState up
	// by name in the VisualStateGroups of the control's template root.
	private static bool TryGetState(
		Control pControl,
		string stateName,
		[NotNullWhen(true)] out VisualStateGroup? ppGroup,
		[NotNullWhen(true)] out VisualState? ppState)
	{
		ppGroup = null;
		ppState = null;

		if (pControl.GetTemplateRoot() is { } templateRoot &&
			VisualStateManager.GetVisualStateGroups(templateRoot) is { } groups)
		{
			foreach (var group in groups)
			{
				foreach (var state in group.States)
				{
					if (state.Name == stateName)
					{
						ppGroup = group;
						ppState = state;
						return true;
					}
				}
			}
		}

		return false;
	}

	// Uno specific: Uno's ScrollViewer cannot realize the geometry that SemanticZoom relies on: the ScrollContentPresenter
	// does not consume ScrollViewer.SetLayoutSize, so the extent is not stretched to six times the monitor size and the
	// offsets that SemanticZoom scrolls to get clamped. An extent that small is also centered in the viewport once zoomed out.
	// The part of the requested zoom factor and offsets that the ScrollViewer did not apply is applied on the
	// ManipulatedElementTransform instead, so the active view is displayed unscaled where WinUI displays it.
	// When the ScrollViewer applies the full view, this leaves the transform as OnApplyTemplate and
	// ResetViewsAndSnapToActiveView set it (scale 1 / _zoomMin, translation m_manipulatedElementOffset).
	// ChangeViews reads that translation back on the DirectManipulation (pinch) path, which Uno's ScrollViewer does not
	// report today (it only reports DMManipulationCompleted), so this correction does not reach it.
	private void CorrectViewForScrollViewerLimitations()
	{
		if (m_tpScrollViewer is null || m_tpManipulatedElementTransform is null)
		{
			return;
		}

		var inZoomedInView = IsZoomedInViewActive;
		var bounds = CalculateBounds();

		var targetZoomFactor = inZoomedInView ? _zoomMax : _zoomMin;
		var targetHorizontalOffset = bounds.X * targetZoomFactor;
		var targetVerticalOffset = bounds.Y * targetZoomFactor;

		var actualZoomFactor = (double)m_tpScrollViewer.ZoomFactor;
		var actualHorizontalOffset = m_tpScrollViewer.HorizontalOffset;
		var actualVerticalOffset = m_tpScrollViewer.VerticalOffset;

		if (actualZoomFactor <= 0)
		{
			return;
		}

		var centeringOffset = m_tpScrollViewer.Presenter?.GetCenteringOffset((float)actualZoomFactor) ?? default;

		// A point p of the manipulated element is displayed at
		//     actualZoomFactor * (scale * p + translation) - actualOffset + centeringOffset
		// and WinUI displays it at
		//     targetZoomFactor * ((1 / _zoomMin) * p + m_manipulatedElementOffset) - targetOffset.
		var scale = (1 / _zoomMin) * targetZoomFactor / actualZoomFactor;

		m_tpManipulatedElementTransform.ScaleX = scale;
		m_tpManipulatedElementTransform.ScaleY = scale;
		m_tpManipulatedElementTransform.TranslateX = (targetZoomFactor * m_manipulatedElementOffset.X - targetHorizontalOffset + actualHorizontalOffset - centeringOffset.X) / actualZoomFactor;
		m_tpManipulatedElementTransform.TranslateY = (targetZoomFactor * m_manipulatedElementOffset.Y - targetVerticalOffset + actualVerticalOffset - centeringOffset.Y) / actualZoomFactor;
	}

	// Uno specific: in WinUI, BringIntoViewport always runs a DirectManipulation animation, which ends with
	// DMManipulationCompleted. Uno's ScrollViewer only reports DMManipulationCompleted (SetDirectManipulationStateChangeHandler)
	// for a view change it actually makes, and BringIntoViewport makes none when the offsets are clamped
	// (see CorrectViewForScrollViewerLimitations). Without that completion, m_changePhase would stay
	// SemanticZoomPhase_API_SwitchingViews and the views would never get CompleteViewChange.
	// The completion is raised asynchronously, as DirectManipulation does, if no view change is in progress by then.
	private void EnsureDirectManipulationCompletedAfterBringIntoViewport()
	{
		var scrollViewer = m_tpScrollViewer;

		DispatcherQueue.TryEnqueue(() =>
		{
			if (scrollViewer is not null &&
				scrollViewer == m_tpScrollViewer &&
				!scrollViewer.IsInManipulation &&
				m_changePhase == SemanticZoomPhase.SemanticZoomPhase_API_SwitchingViews)
			{
				((IDirectManipulationStateChangeHandler)this).NotifyStateChange(
					DMManipulationState.DMManipulationCompleted,
					0.0f /*xCumulativeTranslation*/,
					0.0f /*yCumulativeTranslation*/,
					1.0f /*zCumulativeFactor*/,
					0.0f /*xCenter*/,
					0.0f /*yCenter*/,
					false /*isInertial*/,
					false /*isTouchConfigurationActivated*/,
					false /*isBringIntoViewportConfigurationActivated*/);
			}
		});
	}
}
