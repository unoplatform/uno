#nullable enable

//// Copyright (c) Microsoft Corporation. All rights reserved.
//// Licensed under the MIT License. See LICENSE in the project root for license information.
using System;
using Uno.Extensions;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.WinRT.Extensions.UI.Popups;

namespace Microsoft.UI.Xaml.Controls
{
	partial class ContentDialog
	{
		const double ContentDialog_SIP_Bottom_Margin = 12.0;

		#region .h
		enum PlacementMode
		{
			Undetermined,
			EntireControlInPopup,
			TransplantedRootInPopup,
			InPlace
		};

		PlacementMode m_placementMode = PlacementMode.Undetermined;
		bool m_hideInProgress;
		VisualStateGroup? m_tpDialogShowingStates;
		ContentDialogResult m_inPlaceResult;

		bool m_hasPreparedContent;
		bool m_isShowing;
		Storyboard? m_layoutAdjustmentsForInputPaneStoryboard;

		double m_dialogMinHeight;
		#endregion

		private protected override void ChangeVisualState(bool useTransitions)
		{
			base.ChangeVisualState(useTransitions);

			bool fullSizeDesired = FullSizeDesired;

			{
				// ButtonsVisibilityStates
				{
					var primaryText = PrimaryButtonText;

					var secondaryText = SecondaryButtonText;

					var closeText = CloseButtonText;

					bool hasPrimary = !primaryText.IsNullOrEmpty();
					bool hasSecondary = !secondaryText.IsNullOrEmpty();
					bool hasClose = !closeText.IsNullOrEmpty();

					var buttonVisibilityState = "NoneVisible";
					if (hasPrimary && hasSecondary && hasClose)
					{
						buttonVisibilityState = "AllVisible";
					}
					else if (hasPrimary && hasSecondary)
					{
						buttonVisibilityState = "PrimaryAndSecondaryVisible";
					}
					else if (hasPrimary && hasClose)
					{
						buttonVisibilityState = "PrimaryAndCloseVisible";
					}
					else if (hasSecondary && hasClose)
					{
						buttonVisibilityState = "SecondaryAndCloseVisible";
					}
					else if (hasPrimary)
					{
						buttonVisibilityState = "PrimaryVisible";
					}
					else if (hasSecondary)
					{
						buttonVisibilityState = "SecondaryVisible";
					}
					else if (hasClose)
					{
						buttonVisibilityState = "CloseVisible";
					}

					GoToState(useTransitions, buttonVisibilityState);
				}

				// DefaultButtonStates
				{
					var defaultButtonState = "NoDefaultButton";

					var defaultButton = DefaultButton;

					if (defaultButton != ContentDialogButton.None)
					{
						// UNO TODO
						//ctl::ComPtr<DependencyObject> focusedElement;
						//IFC_RETURN(GetFocusedElement(&focusedElement));

						//BOOLEAN isFocusInCommandArea = FALSE;
						//IFC_RETURN(m_tpCommandSpacePart.Cast<Grid>()->IsAncestorOf(focusedElement.Get(), &isFocusInCommandArea));

						// If focus is not in the command area, set the default button visualization just based on the property value.
						// If focus is in the command area, set the default button visualization only if it has focus.
						if (defaultButton == ContentDialogButton.Primary)
						{
							//if (!isFocusInCommandArea || ctl::are_equal(m_tpPrimaryButtonPart.Get(), focusedElement.Get()))
							{
								defaultButtonState = "PrimaryAsDefaultButton";
							}
						}
						else if (defaultButton == ContentDialogButton.Secondary)
						{
							//if (!isFocusInCommandArea || ctl::are_equal(m_tpSecondaryButtonPart.Get(), focusedElement.Get()))
							{
								defaultButtonState = "SecondaryAsDefaultButton";
							}
						}
						else if (defaultButton == ContentDialogButton.Close)
						{
							//if (!isFocusInCommandArea || ctl::are_equal(m_tpCloseButtonPart.Get(), focusedElement.Get()))
							{
								defaultButtonState = "CloseAsDefaultButton";
							}
						}
					}

					GoToState(useTransitions, defaultButtonState);
				}
			}

			{
				// DialogShowingStates
				if (m_placementMode == PlacementMode.InPlace)
				{
					if (m_tpDialogShowingStates is not null)
					{
						// Uno: no transition outside the tree, where a dialog that left while showing closes at once.
						GoToState(IsInLiveTree, m_isShowing && !m_hideInProgress ? "DialogShowing" : "DialogHidden");
					}
					else if (m_tpLayoutRootPart is not null)
					{
						// We don't have a state transition defined so brute force it.
						m_tpLayoutRootPart.Visibility = m_isShowing && !m_hideInProgress ? Visibility.Visible : Visibility.Collapsed;
					}
				}
				else if (m_placementMode != PlacementMode.Undetermined)
				{
					// For ContentDialog's shown in the popup, set the state to always showing since the opened
					// state of the popup effectively controls whether its showing it not.
					GoToState(false, "DialogShowingWithoutSmokeLayer");
				}

				// DialogSizingStates
				{
					GoToState(useTransitions, fullSizeDesired ? "FullDialogSizing" : "DefaultDialogSizing");
				}

				// DialogBorderStates
				{
					GoToState(useTransitions, "NoBorder");
				}
			}

			// On PhoneBlue, the dialog did not move out of the way of the input pane.
			if (true)
			{
				AdjustVisualStateForInputPane();
			}
		}

#if false
		private void ResetAndPrepareContent()
		{
			// Uno TODO: understand when this is applicable (seemingly while dialog is open?)
			//if (HasValidAppliedTemplate() && m_tpCurrentAsyncOperation && m_hasPreparedContent)
			//{
			//	m_hasPreparedContent = false;
			//	PrepareContent();
			//}
		}
#endif

		private void PrepareContent()
		{
			global::System.Diagnostics.Debug.Assert(HasValidAppliedTemplate());

			if (!m_hasPreparedContent)
			{
				// Uno note: removed unused code (PlacementMode::TransplantedRootInPopup isn't used by most recent template)

				UpdateVisualState();
				UpdateTitleSpaceVisibility();

				// Not in place, nor when UpdateVisualState raised Opened and a handler already closed the dialog.
				if (m_placementMode == PlacementMode.EntireControlInPopup)
				{
					SizeAndPositionContentInPopup();
				}

				// Uno TODO (for now this would have to be applied in-app using Uno.UI.Xaml.Controls.ElevatedView)
				//// Cast a shadow
				//(ApplyElevationEffect(m_tpBackgroundElementPart.AsOrNull<UIElement>()));

				m_hasPreparedContent = true;
			}
		}

		protected override Size ArrangeOverride(Size finalSize)
			=> m_isShowing ? base.ArrangeOverride(finalSize) : default;

		// MUX Reference: ContentDialog::ShowAsyncWithPlacementImpl (InPlace branch)
		private void ShowInPlace()
		{
			ApplyTemplate();

			m_isShowing = true;
			m_hideInProgress = false;

			AttachDialogShowingStates();
			var hasDialogShowingStates = m_tpDialogShowingStates is not null;

			CollapseSmokeLayer();

			if (HasValidAppliedTemplate())
			{
				PrepareContent();
			}
			else
			{
				UpdateVisualState();
			}

			InvalidateArrange();

			if (!hasDialogShowingStates)
			{
				// Uno: without DialogShowingStates WinUI never raises Opened or completes the operation; don't hang.
				SetInitialFocus();
				Opened?.Invoke(this, new ContentDialogOpenedEventArgs());
			}
		}

		private void CollapseSmokeLayer()
		{
			if (m_tpSmokeLayerPart is not null)
			{
				// WinUI removes the smoke layer from the template: an in-place dialog draws no smoke.
				m_tpSmokeLayerPart.Visibility = Visibility.Collapsed;
			}
		}

		// MUX Reference: ContentDialog::HideAfterDeferralWorker (InPlace branch)
		private void HideInPlace(ContentDialogResult result)
		{
			m_inPlaceResult = result;
			m_hideInProgress = true;

			UpdateVisualState();

			// Uno: finish now if there are no DialogShowingStates to do it.
			if (m_hideInProgress && m_tpDialogShowingStates is null)
			{
				m_hideInProgress = false;
				OnFinishedClosing();
			}
		}

		private void AttachDialogShowingStates()
		{
			DetachDialogShowingStates();

			if (GetTemplateChild("DialogShowingStates") is VisualStateGroup dialogShowingStates)
			{
				dialogShowingStates.CurrentStateChanged += OnDialogShowingStateChanged;
				m_tpDialogShowingStates = dialogShowingStates;
			}
		}

		private void DetachDialogShowingStates()
		{
			if (m_tpDialogShowingStates is not null)
			{
				m_tpDialogShowingStates.CurrentStateChanged -= OnDialogShowingStateChanged;
				m_tpDialogShowingStates = null;
			}
		}

		// MUX Reference: ContentDialog::OnDialogShowingStateChanged
		private void OnDialogShowingStateChanged(object sender, VisualStateChangedEventArgs args)
		{
			if (m_placementMode != PlacementMode.InPlace)
			{
				return;
			}

			// Fire the opened or closed events after visual transitions have played.
			if (m_isShowing && !m_hideInProgress)
			{
				SetInitialFocus();
				Opened?.Invoke(this, new ContentDialogOpenedEventArgs());
			}
			else
			{
				m_hideInProgress = false;
				OnFinishedClosing();
			}
		}

		// MUX Reference: ContentDialog::OnFinishedClosing (InPlace branch)
		private void OnFinishedClosing()
		{
			m_isShowing = false;

			UpdateVisualState();
			m_tpSmokeLayerPart?.ClearValue(VisibilityProperty);
			InvalidateArrange();

			// Uno: done before Closed (WinUI does it after), so a dialog shown again from Closed keeps its new show.
			DetachDialogShowingStates();

			// Reset this so that it can be re-evaluated the next time the dialog is opened.
			m_placementMode = PlacementMode.Undetermined;

			CompleteShow(m_inPlaceResult);
		}

		private void AbandonInPlaceShow()
		{
			if (m_tpDialogShowingStates is not null)
			{
				// Back to hidden without raising Closed for a show that failed.
				m_tpDialogShowingStates.CurrentStateChanged -= OnDialogShowingStateChanged;
			}

			m_hideInProgress = false;
			UpdateVisualState();
			m_tpDialogShowingStates = null;
			m_tpSmokeLayerPart?.ClearValue(VisibilityProperty);
			InvalidateArrange();
		}

		// Uno: an in-place dialog that leaves the tree while showing is hidden, so it stops taking the back button.
		// Checked a tick later, so a dialog moved to another parent in one go stays open.
		private void HideIfLeftTheTreeWhileShowingInPlace()
		{
			if (m_placementMode == PlacementMode.InPlace && m_isShowing)
			{
				DispatcherQueue.TryEnqueue(() =>
				{
					if (!IsInLiveTree)
					{
						Hide();
					}
				});
			}
		}

		private void SizeAndPositionContentInPopup()
		{
			var m_tpPopup = _popup;

			double xOffset = 0;
			double yOffset = 0;

			if (XamlRoot is null)
			{
				if (this is not MessageDialogContentDialog)
				{
					throw new InvalidOperationException(
						"Trying to set position of the dialog before it is associated with a visual tree. " +
						"This can happen if the dialog's XamlRoot was not set.");
				}
				else
				{
					throw new InvalidOperationException(
						"Trying to set position of the dialog before it is associated with a visual tree. " +
						"Make sure to use InitializeWithWindow before calling ShowAsync.");
				}
			}

#if !HAS_UNO
			var xamlRootSize = XamlRoot.Size;
#else
			var xamlRootSize = XamlRoot.VisualTree.VisibleBounds.Size;
#endif

			var flowDirection = FlowDirection;

			FrameworkElement spBackgroundAsFE = m_tpBackgroundElementPart;

			// Uno note: we're using latest template version (Redstone3). For now we're not supporting legacy templates.

			if (m_placementMode == PlacementMode.EntireControlInPopup)
			{
				Height = xamlRootSize.Height;
				Width = xamlRootSize.Width;
			}
			else if (m_tpLayoutRootPart != null)
			{
				m_tpLayoutRootPart.Height = xamlRootSize.Height;
				m_tpLayoutRootPart.Width = xamlRootSize.Width;
			}

			// Uno - omitted code related to display regions, which aren't currently supported

			// When the ContentDialog is in the visual tree, the popup offset has added
			// to it the top-left point of where layout measured and arranged it to.
			// Since we want ContentDialog to be an overlay, we need to subtract off that
			// point in order to ensure the ContentDialog is always being displayed in
			// window coordinates instead of local coordinates.
			if (m_placementMode == PlacementMode.TransplantedRootInPopup)
			{
				GeneralTransform transformToRoot = m_tpPopup.TransformToVisual(null);
				var offsetFromRoot = (transformToRoot.TransformPoint(default));

				{
					xOffset =
						flowDirection == FlowDirection.LeftToRight ?
						(xOffset - offsetFromRoot.X) :
						(xOffset - offsetFromRoot.X) * -1;
				}

				yOffset -= offsetFromRoot.Y;
			}

			// Set the ContentDialog left and top position.
			m_tpPopup.HorizontalOffset = xOffset;
			m_tpPopup.VerticalOffset = yOffset;
		}

		private void UpdateTitleSpaceVisibility()
		{
			if (m_tpTitlePart != null)
			{
				var hasTitle = Title != null || TitleTemplate != null;
				m_tpTitlePart.Visibility = hasTitle ? Visibility.Visible : Visibility.Collapsed;
			}
		}

		private void AdjustVisualStateForInputPane()
		{
			Rect inputPaneRect = InputPane.GetForCurrentView().OccludedRect;

			if (m_isShowing && inputPaneRect.Height > 0)
			{
				// UNO TODO (but in most cases if we're showing a software input pane, the app won't be windowed)
				//// The rect we get is in screen coordinates, so translate it into client
				//// coordinates by subtracting our window's origin point (itself translated
				//// into screen coords) from it.
				//{
				//	wf.Point point = { 0, 0 };
				//	DXamlCore.GetCurrent().ClientToScreen(&point);

				//	inputPaneRect.X -= point.X;
				//	inputPaneRect.Y -= point.Y;
				//}

				Rect getElementBounds(FrameworkElement element)
				{
					GeneralTransform transform = element.TransformToVisual(null);
					var width = element.ActualWidth;
					var height = element.ActualHeight;

					return transform.TransformBounds(new Rect(0, 0, width, height));
				}

				Rect layoutRootBounds = getElementBounds(m_tpLayoutRootPart);

				Rect dialogBounds = getElementBounds(m_tpBackgroundElementPart);

				// If the input pane overlaps the dialog (including a 12px bottom margin), the dialog will get translated
				// up so that is not occluded, while also preserving a 12px margin between the bottom of the dialog
				// and the top of the input pane (see redlines).
				// We achieve this by aligning the dialog to the bottom of its parent panel, if not full-size, and
				// then setting a bottom padding on the parent panel creating a reserved area that corresponds to the
				// intersection of the parent panel's bounds and the input pane's bounds.
				if (inputPaneRect.Y < (dialogBounds.Y + dialogBounds.Height + ContentDialog_SIP_Bottom_Margin))
				{
					var contentVerticalScrollBarVisibility = ScrollBarVisibility.Auto;
					bool setDialogVisibility = false;
					var dialogVerticalAlignment = VerticalAlignment.Center;

					var layoutRootPadding = new Thickness(0, 0, 0, layoutRootBounds.Height - Math.Max(inputPaneRect.Y - layoutRootBounds.Y, (float)(m_dialogMinHeight)) + ContentDialog_SIP_Bottom_Margin);

					bool fullSizeDesired = FullSizeDesired;
					if (!fullSizeDesired)
					{
						dialogVerticalAlignment = VerticalAlignment.Bottom;
						setDialogVisibility = true;
					}

					// Apply our layout adjustments using a storyboard so that we don't stomp over template or user
					// provided values.  When we stop the storyboard, it will restore the previous values.
					var storyboard = CreateStoryboardForLayoutAdjustmentsForInputPane(layoutRootPadding, contentVerticalScrollBarVisibility, setDialogVisibility, dialogVerticalAlignment);

					storyboard.Begin();
					storyboard.SkipToFill();
					m_layoutAdjustmentsForInputPaneStoryboard = storyboard;
				}
			}
			else if (m_layoutAdjustmentsForInputPaneStoryboard != null)
			{
				m_layoutAdjustmentsForInputPaneStoryboard.Stop();
				m_layoutAdjustmentsForInputPaneStoryboard = null;
			}
		}

		private Storyboard CreateStoryboardForLayoutAdjustmentsForInputPane(
		   Thickness layoutRootPadding,
		   ScrollBarVisibility contentVerticalScrollBarVisiblity,
		   bool setDialogVerticalAlignment,
		   VerticalAlignment dialogVerticalAlignment)
		{
			Storyboard storyboardLocal = new Storyboard();

			var storyboardChildren = storyboardLocal.Children;

			// LayoutRoot Padding
			{
				ObjectAnimationUsingKeyFrames objectAnimation = new ObjectAnimationUsingKeyFrames();

				Storyboard.SetTarget(objectAnimation, m_tpBackgroundElementPart);
				Storyboard.SetTargetProperty(objectAnimation, "Margin");

				var objectKeyFrames = objectAnimation.KeyFrames;

				DiscreteObjectKeyFrame discreteObjectKeyFrame = new DiscreteObjectKeyFrame();

				KeyTime keyTime = KeyTime.FromTimeSpan(TimeSpan.Zero);

				discreteObjectKeyFrame.KeyTime = keyTime;
				discreteObjectKeyFrame.Value = layoutRootPadding;

				objectKeyFrames.Add(discreteObjectKeyFrame as DiscreteObjectKeyFrame);
				storyboardChildren.Add(objectAnimation as ObjectAnimationUsingKeyFrames);
			}

			// ContentScrollViewer VerticalScrollBarVisibility
			{
				ObjectAnimationUsingKeyFrames objectAnimation = new ObjectAnimationUsingKeyFrames();

				Storyboard.SetTarget((objectAnimation), m_tpContentScrollViewerPart);
				Storyboard.SetTargetProperty(objectAnimation, "VerticalScrollBarVisibility");

				var objectKeyFrames = (objectAnimation.KeyFrames);

				DiscreteObjectKeyFrame discreteObjectKeyFrame = new DiscreteObjectKeyFrame();

				KeyTime keyTime = KeyTime.FromTimeSpan(TimeSpan.Zero);

				discreteObjectKeyFrame.KeyTime = keyTime;
				discreteObjectKeyFrame.Value = contentVerticalScrollBarVisiblity;

				objectKeyFrames.Add(discreteObjectKeyFrame as DiscreteObjectKeyFrame);
				storyboardChildren.Add(objectAnimation as ObjectAnimationUsingKeyFrames);
			}

			// BackgroundElement VerticalAlignment
			if (setDialogVerticalAlignment)
			{
				ObjectAnimationUsingKeyFrames objectAnimation = new ObjectAnimationUsingKeyFrames();

				Storyboard.SetTarget(objectAnimation, m_tpBackgroundElementPart);
				Storyboard.SetTargetProperty(objectAnimation, "VerticalAlignment");

				var objectKeyFrames = (objectAnimation.KeyFrames);

				DiscreteObjectKeyFrame discreteObjectKeyFrame = new DiscreteObjectKeyFrame();

				KeyTime keyTime = KeyTime.FromTimeSpan(TimeSpan.Zero);

				discreteObjectKeyFrame.KeyTime = keyTime;
				discreteObjectKeyFrame.Value = dialogVerticalAlignment;

				objectKeyFrames.Add(discreteObjectKeyFrame as DiscreteObjectKeyFrame);
				storyboardChildren.Add(objectAnimation as ObjectAnimationUsingKeyFrames);
			}

			return storyboardLocal;
		}
	}
}
