// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoom_Partial.cpp, tag winui3/release/2.7.2, commit 1b5b1a0cc

//  Abstract:
//      Represents a scrollable area that can contain either a zoomed in view of
//      content or a zoomed out view used to navigate around the content via zoom
//      gestures.

#nullable enable

using System;
using System.Collections.Generic;
using DirectUI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.Disposables;
using Uno.Foundation.Logging;
using Uno.UI.Helpers.WinUI;
using Uno.UI.Xaml.Core;
using Uno.UI.Xaml.Core.Scaling;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.System;
using static Microsoft.UI.Xaml.Controls._Tracing;

using PointerDeviceType = Microsoft.UI.Input.PointerDeviceType;

namespace Microsoft.UI.Xaml.Controls;

partial class SemanticZoom
{
	// Uncomment to get SemanticZoom debug traces
	// #define SEZO_DBG


#if SEZO_DBG
	private const int g_szSEZOLen = 600;
	private string g_szSEZODbg = string.Empty;

	// Uno specific: Trace() of the debug traces.
	private void Trace(string message) => this.Log().Trace(message);
#endif // SEZO_DBG

	// values that influence the switching point
	// naming to match DUI implementation. Please leave as-is.
	// these values should be kept in sync with the DUI values once they
	// have been chosen
	private const double c_thresholdDeltaMin = 0.05;
	private const double c_thresholdDeltaMax = 0.95;
	private const double c_thresholdBufferDeltaMin = 0.01;
	private const double c_thresholdBufferDeltaMax = 0.10;
	private const double _upperThresholdDelta = 0.05;
	private const double _lowerThresholdDelta = 0.05;
	private const double _thresholdBufferDelta = 0.05;

	private const double zoomDeltaThreshold = 0.01;  // No semantic switch will occur if the zoom factor has changed less than this value

	// the ScrollViewer will apply this zoomfactor in the zoomed-in view
	private const double _zoomMax = 1.0;
	// the ScrollViewer will apply this zoomfactor in the zoomed-out view
	private const double _zoomMin = 0.5;

	// These values are used by tracing to note how a user zoomed in or out
	private const short _zoomedClick = 0;
	private const short _zoomedWheel = 1;
	private const short _zoomedPinch = 2;

	// Calling BringIntoViewport unnecessarily is an issue
	// these constants define the minimum delta we want to see before
	// making the call
	private const double c_minimumZoomDelta = 0.001;
	private const double c_minimumBoundsDelta = 1.0;

	// in several location we have to calculate how the zoomedinview is centered
	private static double ZOOMEDINVIEWCENTERINGCORRECTIONX(bool inZoomedInView, double viewportWidth) => inZoomedInView ? viewportWidth * _zoomMin : 0;
	private static double ZOOMEDINVIEWCENTERINGCORRECTIONY(bool inZoomedInView, double viewportHeight) => inZoomedInView ? viewportHeight * _zoomMin : 0;

	// Initializes a new instance of the SemanticZoom class.
	/// <summary>
	/// Initializes a new instance of the <see cref="SemanticZoom"/> class.
	/// </summary>
	public SemanticZoom()
	{
#if HAS_UNO
		// Uno specific: WinUI resolves the built-in style from the type; Uno uses the DefaultStyleKey.
		DefaultStyleKey = typeof(SemanticZoom);
#endif

		m_isInitializing = true;
		m_isPendingViewChange = false;
		m_isProcessingKeyboardInput = false;
		m_isProcessingPointerInput = false;
		m_isCancellingJumpList = false;
		m_zoomOriginatesFromZoomedInView = false;
		_upperThresholdLow = 0.0f;
		_upperThresholdHigh = 0.0f;
		_lowerThresholdLow = 0.0f;
		_lowerThresholdHigh = 0.0f;
		m_isZoomedInViewAnimationHooked = false;
		m_isZoomedOutViewAnimationHooked = false;
		m_emulatingGesture = false;
		m_changePhase = SemanticZoomPhase.SemanticZoomPhase_Idle;
		m_phaseChangeLockDuringViewSwitch = false;
		m_calledInitializeViewChangeSinceManipulationStart = false;
		m_cumulativeZoomFactorAtStartOfManipulation = 1.0f;
		m_isProcessingViewChange = false;
		m_isZoomOutButtonEnabled = true;
		m_hasAutomationPeer = false;

		m_zoomPoint.X = 0;
		m_zoomPoint.Y = 0;
		m_zoomPointForZoomedInView.X = 0;
		m_zoomPointForZoomedInView.Y = 0;
		m_zoomPointForZoomedOutView.X = 0;
		m_zoomPointForZoomedOutView.Y = 0;
		m_sizeChangedToken.Disposable = null;
		m_zoomedInViewSizeChangedToken.Disposable = null;
		m_zoomedOutViewSizeChangedToken.Disposable = null;
		m_elementZoomOutButtonClickToken.Disposable = null;
		m_manipulatedElementOffset.X = 0;
		m_manipulatedElementOffset.Y = 0;
	}

	// Destroys an instance of the SemanticZoom class.
#if HAS_UNO
	// TODO Uno: Original C++ destructor cleanup. Uno does not support cleanup via finalizers.
	// The ScrollViewer and BackButtonIntegration only hold this instance through weak references, and the
	// alternate view timer stops itself on its first tick (SetupAlternateView), so nothing is leaked.

	// Original destructor logic (not executed):
	// m_tpCompletedArgs.Clear();
	//
	// if (auto peg = m_tpScrollViewer.TryMakeAutoPeg())
	// {
	//     VERIFYHR(m_tpScrollViewer.Cast<ScrollViewer>()->SetDirectManipulationStateChangeHandler(NULL));
	// }
	//
	// if (DXamlCore::GetCurrent() != nullptr)
	// {
	//     VERIFYHR(BackButtonIntegration_UnregisterListener(this));
	// }
	//
	// // Makes sure the alternate view timer is stopped.
	// auto spAlternateViewTimer = m_tpAlternateViewTimer.GetSafeReference();
	// if (spAlternateViewTimer)
	// {
	//     IGNOREHR(spAlternateViewTimer->Stop());
	// }
#endif

	// Handles custom property changed events and calls their OnPropertyChanged2
	// methods.
	internal override void OnPropertyChanged2(DependencyPropertyChangedEventArgs args)
	{
		base.OnPropertyChanged2(args);

		if (args.Property == IsZoomedInViewActiveProperty)
		{
			bool canChangeViews = true;

			canChangeViews = CanChangeViews;
			if (!canChangeViews)
			{
				// IFCEXPECT(canChangeViews)
				throw new InvalidOperationException();
			}

			if (!m_isInitializing)
			{
				// Only change views if we're not in the middle of initialization.
				// initialization is now defined from ctor until template has been applied.
				if (!m_phaseChangeLockDuringViewSwitch)
				{
					m_changePhase = SemanticZoomPhase.SemanticZoomPhase_API_SwitchingViews;
				}
				ChangeViews();
			}
			else
			{
				// Otherwise, postpone the view change until EndInit is called.
				// If a change was already scheduled, cancel the view change so we don't
				// toggle to the incorrect view.
				m_isPendingViewChange = !m_isPendingViewChange;
			}
		}
		else if (args.Property == ZoomedInViewProperty)
		{
			InitializeSemanticZoomInformation(args.OldValue, args.NewValue, /* isZoomedInView */ true);
		}
		else if (args.Property == ZoomedOutViewProperty)
		{
			InitializeSemanticZoomInformation(args.OldValue, args.NewValue, /* isZoomedInView */ false);
		}
		else if (args.Property == IsZoomOutButtonEnabledProperty)
		{
			bool isZoomOutButtonEnabled = false;

			isZoomOutButtonEnabled = IsZoomOutButtonEnabled;
			m_isZoomOutButtonEnabled = isZoomOutButtonEnabled;
		}
	}

	// Associate the SemanticZoom with an ISemanticZoomInformation view.
	private void InitializeSemanticZoomInformation(
		object? pOldValue,
		object? pNewValue,
		bool isZoomedInView)
	{
		if (pOldValue is not null)
		{
			ISemanticZoomInformation? spOldView = null;

			spOldView = (ISemanticZoomInformation)pOldValue;
			if (spOldView is not null)
			{
				spOldView.SemanticZoomOwner = null;
				spOldView.IsActiveView = false;
				spOldView.IsZoomedInView = true;
			}
		}

		if (pNewValue is not null)
		{
			ISemanticZoomInformation? spNewView = null;

			spNewView = (ISemanticZoomInformation)pNewValue;
			if (spNewView is not null)
			{
				bool isZoomedInViewActive = false;

				spNewView.SemanticZoomOwner = this;
				spNewView.IsZoomedInView = isZoomedInView;

				isZoomedInViewActive = IsZoomedInViewActive;
				spNewView.IsActiveView = isZoomedInView == isZoomedInViewActive;
			}
		}
	}

	// Get the view container template parts.
	/// <inheritdoc />
	protected override void OnApplyTemplate()
	{
		ScrollViewer? spScrollViewer = null;
		Button? spZoomOutButton = null;
#if !HAS_UNO
		// TODO Uno: Unused in WinUI as well.
		// ctl::ComPtr<IPopup> spPopup = NULL;
		// ctl::ComPtr<IBorder> spBorder = NULL;
#endif

		// getting to the VisualState
		IList<VisualTransition>? spVisualTransitions;
		VisualTransition? spTransition;
		Storyboard? spTransitionStoryboard;

		FrameworkElement? spZoomedInPresenterPart;
		FrameworkElement? spZoomedOutPresenterPart;
		CompositeTransform? spZoomedOutTransform;
		CompositeTransform? spZoomedInTransform;
		CompositeTransform? spManipulatedElementTransform;
		int nTransitionCount = 0;

		VisualState? spZoomedInState;
		VisualState? spZoomedOutState;
		VisualState? spZoomOutButtonVisibleState;
		VisualStateGroup? spGroup;

		bool hasZoomedOutState = false;
		bool hasZoomedInState = false;
		bool hasZoomOutButtonVisibleState = false;

		try
		{
			// reset the flags that indicate whether we have hooked the events
			m_isZoomedInViewAnimationHooked = m_isZoomedOutViewAnimationHooked = false;

			if (m_tpScrollViewer is not null)
			{
				m_tpScrollViewer.ArePointerWheelEventsIgnored = false;
				m_tpScrollViewer.SetDirectManipulationStateChangeHandler(null);
			}

			if (m_elementZoomOutButtonClickToken.Disposable is not null && m_tpZoomOutButton is not null)
			{
				m_elementZoomOutButtonClickToken.Disposable = null;
			}

			m_tpScrollViewer = null;
			m_tpZoomOutButton = null;

			// unhook events on templateparts
			if (m_zoomedInViewSizeChangedToken.Disposable is not null && m_tpZoomedInPresenterPart is not null)
			{
				m_zoomedInViewSizeChangedToken.Disposable = null;
			}
			if (m_zoomedOutViewSizeChangedToken.Disposable is not null && m_tpZoomedOutPresenterPart is not null)
			{
				m_zoomedOutViewSizeChangedToken.Disposable = null;
			}

			base.OnApplyTemplate();

			spZoomedInPresenterPart = GetTemplateChild<FrameworkElement>("ZoomedInPresenter");
			spZoomedOutPresenterPart = GetTemplateChild<FrameworkElement>("ZoomedOutPresenter");
			spZoomedOutTransform = GetTemplateChild<CompositeTransform>("ZoomedOutTransform");
			spZoomedInTransform = GetTemplateChild<CompositeTransform>("ZoomedInTransform");
			spManipulatedElementTransform = GetTemplateChild<CompositeTransform>("ManipulatedElementTransform");

			m_tpZoomedInPresenterPart = spZoomedInPresenterPart;
			m_tpZoomedOutPresenterPart = spZoomedOutPresenterPart;
			m_tpZoomedOutTransform = spZoomedOutTransform;
			m_tpZoomedInTransform = spZoomedInTransform;
			m_tpManipulatedElementTransform = spManipulatedElementTransform;

			// reset the state we are in
			m_changePhase = SemanticZoomPhase.SemanticZoomPhase_Idle;
			m_phaseChangeLockDuringViewSwitch = false;

			// set the thresholds for the first time.
			UpdateThresholds();

			spScrollViewer = GetTemplateChild<ScrollViewer>("ScrollViewer");
			if (spScrollViewer is not null)
			{
				m_tpScrollViewer = spScrollViewer;
				m_tpScrollViewer.m_templatedParentHandlesMouseButton = true;
				m_tpScrollViewer.m_ignoreSemanticZoomNavigationInput = true;

				// Ignore mouse wheel (except for zooming)
				m_tpScrollViewer.ArePointerWheelEventsIgnored = true;

				m_tpScrollViewer.SetDirectManipulationStateChangeHandler(this);

				m_tpScrollViewer.BringIntoViewOnFocusChange = false;

				// set correction scales
				// Two views:
				// 1. ZoomedInView, we will be at _zoomMax, which is a zoomfactor of 1.
				//    In that zoomfactor, we wish the zoomedinview to visually look like it is unscaled.
				// 2. ZoomedOutView, we will be at _zoomMin, which is a zoomfactor of 0.5.
				//    In that zoomfactor, we wish the zoomedoutview to visually look like it is unscaled.

				// we do this 'trick' so that we can gradually go from a zoomfactor of 1 to 0.5 and bring in the zoomedoutview at some
				// zoomfactor in between (let's say 0.7). At that zoomfactor the zoomedoutview will look as though it is scaled UP.
				// when the user releases the fingers, we will settle at 0.5. At that point the zoomedoutview will look perfect.

				// the trick is to scale everything up by 2 and apply a correction on the zoomedinview
				if (m_tpManipulatedElementTransform is not null)
				{
					// this zooms the whole tree up by 2 (and in generic.xaml the origin is specified to be (0,0) )
					// at zoomfactor 1 this would look weird (but we're faded out anyway).
					m_tpManipulatedElementTransform.ScaleX = 1 / _zoomMin;
					m_tpManipulatedElementTransform.ScaleY = 1 / _zoomMin;
				}
				if (m_tpZoomedInTransform is not null)
				{
					// correction scale so that zoomedinview looks good at at zoomfactor 1
					m_tpZoomedInTransform.ScaleX = _zoomMin;
					m_tpZoomedInTransform.ScaleY = _zoomMin;
				}
				// please look at the SizeChanged handler for the continuation of this setup. That part needs
				// to occur when we have a valid size.
			}

			spZoomOutButton = GetTemplateChild<Button>("ZoomOutButton");
			if (spZoomOutButton is not null)
			{
				m_tpZoomOutButton = spZoomOutButton;

				var zoomOutButton = m_tpZoomOutButton;
				zoomOutButton.Click += OnZoomOutButtonClick;
				m_elementZoomOutButtonClickToken.Disposable = Disposable.Create(() => zoomOutButton.Click -= OnZoomOutButtonClick);
			}

			// and subscribe to size changed so that we can position our views once we have a size
			if (m_sizeChangedToken.Disposable is null)
			{
				SizeChanged += OnSizeChanged;
				m_sizeChangedToken.Disposable = Disposable.Create(() => SizeChanged -= OnSizeChanged);
			}

			// also subscribe to the size of the views changing
			// since it can change without changing the size of this element
			if (m_tpZoomedInPresenterPart is not null)
			{
				var zoomedInPresenterPart = m_tpZoomedInPresenterPart;
				zoomedInPresenterPart.SizeChanged += OnSizeChanged;
				m_zoomedInViewSizeChangedToken.Disposable = Disposable.Create(() => zoomedInPresenterPart.SizeChanged -= OnSizeChanged);
			}

			if (m_tpZoomedOutPresenterPart is not null)
			{
				var zoomedOutPresenterPart = m_tpZoomedOutPresenterPart;
				zoomedOutPresenterPart.SizeChanged += OnSizeChanged;
				m_zoomedOutViewSizeChangedToken.Disposable = Disposable.Create(() => zoomedOutPresenterPart.SizeChanged -= OnSizeChanged);
			}

			// Now that XAML parsing is over we will display our proper view.
			// All views start out collapsed, to not pay huge layout costs that might
			// be unnecessary.
			if (m_isPendingViewChange)
			{
				if (m_tpZoomedOutPresenterPart is not null)
				{
					m_tpZoomedOutPresenterPart.Visibility = Visibility.Visible;
				}

				// ChangeViews will show a nice transition when we switch. In this case we need to
				// preempt that by going to the new VisualState immediately.
				// The UpdateVisualState(TRUE) call inside of ChangeViews will be a no-op.
				UpdateVisualState(false);
				ChangeViews();
			}
			else
			{
				// we will just display the content view
				if (m_tpZoomedInPresenterPart is not null)
				{
					m_tpZoomedInPresenterPart.Visibility = Visibility.Visible;
					m_tpZoomedInPresenterPart.IsHitTestVisible = true;
					m_tpZoomedInPresenterPart.SkipFocusSubtree = false;

					if (m_tpZoomedOutPresenterPart is not null)
					{
						m_tpZoomedOutPresenterPart.SkipFocusSubtree = true;
					}
				}

				// Ensure we display the correct view. If IsZoomedInViewActive is set while our template is not yet initialized,
				// we could show the user the incorrect view on startup.
				UpdateVisualState(false);
			}

			hasZoomedInState = TryGetState(this, "ZoomInView", out _, out spZoomedInState);
			if (hasZoomedInState)
			{
				AddStoryboardCompletedHandler(spZoomedInState!, ViewChangeAnimationFinished);
				m_isZoomedInViewAnimationHooked = true;
			}

			hasZoomedOutState = TryGetState(this, "ZoomOutView", out _, out spZoomedOutState);
			if (hasZoomedOutState)
			{
				AddStoryboardCompletedHandler(spZoomedOutState!, ViewChangeAnimationFinished);
				m_isZoomedOutViewAnimationHooked = true;
			}

			hasZoomOutButtonVisibleState = TryGetState(this, "ZoomOutButtonVisible", out spGroup, out spZoomOutButtonVisibleState);
			if (hasZoomOutButtonVisibleState)
			{
				// Get button timer transition, mark it essential
				spVisualTransitions = spGroup!.Transitions;
				if (spVisualTransitions is not null)
				{
					nTransitionCount = spVisualTransitions.Count;
					for (int j = 0; j < nTransitionCount; ++j)
					{
						spTransition = spVisualTransitions[j];
						spTransitionStoryboard = spTransition.Storyboard;
#if !HAS_UNO
						// TODO Uno: Storyboard.IsEssential (the storyboard runs even when animations are turned off) is not implemented in Uno.
						spTransitionStoryboard.IsEssential = true;
#endif
					}
				}

				AddStoryboardCompletedHandler(spZoomOutButtonVisibleState!, OnZoomOutButtonVisibleStoryboardCompleted);
			}

			hasZoomOutButtonVisibleState = TryGetState(this,
												"ZoomOutButtonVisible",
												out spGroup,
												out spZoomOutButtonVisibleState);
			if (hasZoomOutButtonVisibleState)
			{
				string? strStateName;
				const string strZoomOutButtonVisibleStateName = "ZoomOutButtonVisible";
				const string strZoomOutButtonHiddenStateName = "ZoomOutButtonHidden";
				// Get button timer transition, mark it essential
				spVisualTransitions = spGroup!.Transitions;
				if (spVisualTransitions is not null)
				{
					nTransitionCount = spVisualTransitions.Count;
					for (int j = 0; j < nTransitionCount; ++j)
					{
						spTransition = spVisualTransitions[j];
						strStateName = spTransition.To;
						if (strStateName == strZoomOutButtonHiddenStateName)
						{
							strStateName = spTransition.From;
							if (strStateName == strZoomOutButtonVisibleStateName)
							{
								spTransitionStoryboard = spTransition.Storyboard;
#if !HAS_UNO
								// TODO Uno: Storyboard.IsEssential (the storyboard runs even when animations are turned off) is not implemented in Uno.
								spTransitionStoryboard.IsEssential = true;
#endif
							}
						}
					}
				}

				AddStoryboardCompletedHandler(spZoomOutButtonVisibleState!, OnZoomOutButtonVisibleStoryboardCompleted);
			}

			HideZoomOutButton(false /* bUseTransitions */);

			// create a timer that will trigger the creation of our alternate view
			SetAlternateViewTimer();
		}
		finally
		{
			m_isPendingViewChange = false;
			m_isInitializing = false;
		}
	}

	// brings the alternate view into layout.
	private void SetupAlternateView(
		object? pUnused1,
		object? pUnused2)
	{
		m_tpAlternateViewTimer!.Stop();

		// instead of finding out which view is active, I just set visibility to true
		// on both. Setting a property to the same value causes only little overhead.
		if (m_tpZoomedOutPresenterPart is not null)
		{
			m_tpZoomedOutPresenterPart.Visibility = Visibility.Visible;
		}
		if (m_tpZoomedInPresenterPart is not null)
		{
			m_tpZoomedInPresenterPart.Visibility = Visibility.Visible;
		}


	}

	// sets a timer to bring the currently not active view into layout
	private void SetAlternateViewTimer()
	{
		DispatcherTimer spDispatcherTimer;
		TimeSpan showDurationTimeSpan = TimeSpan.FromTicks(150);

		spDispatcherTimer = new DispatcherTimer();

		m_tpAlternateViewTimer = spDispatcherTimer;

		m_tpAlternateViewTimer.Tick += SetupAlternateView;

		m_tpAlternateViewTimer.Interval = showDurationTimeSpan;

		m_tpAlternateViewTimer.Start();
	}

	// Change to the correct visual state for the SemanticZoom.
	private protected override void ChangeVisualState(
		// true to use transitions when updating the visual state, false to snap
		// directly to the new visual state.
		bool bUseTransitions)
	{
		bool isZoomedInViewActive = false;

		isZoomedInViewActive = IsZoomedInViewActive;
		if (!isZoomedInViewActive)
		{
			GoToState(bUseTransitions, "ZoomOutView");
		}
		else
		{
			GoToState(bUseTransitions, "ZoomInView");
		}
	}

	// Toggle the active view.
	private void ToggleActiveViewImpl()
	{
		bool canChangeViews = true;
		bool isZoomedInViewActive = false;
		bool bAutomationListener = false;

		canChangeViews = CanChangeViews;
		if (!canChangeViews)
		{
			// IFCEXPECT_RETURN(canChangeViews)
			throw new InvalidOperationException();
		}

		isZoomedInViewActive = IsZoomedInViewActive;
		isZoomedInViewActive = !isZoomedInViewActive;
		IsZoomedInViewActive = isZoomedInViewActive;

		bAutomationListener = AutomationPeer.ListenerExistsHelper(AutomationEvents.PropertyChanged);
		if (bAutomationListener)
		{
			AutomationPeer? spAutomationPeer;
			SemanticZoomAutomationPeer spSemanticZoomAutomationPeer;

			spAutomationPeer = GetOrCreateAutomationPeer();
			if (spAutomationPeer is not null)
			{
				spSemanticZoomAutomationPeer = (SemanticZoomAutomationPeer)spAutomationPeer;
				spSemanticZoomAutomationPeer.RaiseToggleStatePropertyChangedEvent(!isZoomedInViewActive);
			}
		}

		// Request a play show/hide sound for toggle active view
		ElementSoundPlayerService.RequestInteractionSoundForElementStatic(
				isZoomedInViewActive ? ElementSoundKind.Show : ElementSoundKind.Hide, this);
	}

	private void ToggleBackKeyListener(bool isZoomedOutViewActive)
	{
		if (DXamlCore.Current.BackButtonSupported)
		{
			if (isZoomedOutViewActive)
			{
				BackButtonIntegration.RegisterListener(this);
			}
			else
			{
				BackButtonIntegration.UnregisterListener(this);
			}
		}
	}

	private bool OnBackButtonPressedImpl()
	{
		bool pHandled = false;

		try
		{
			m_isCancellingJumpList = true;

			ToggleActiveView();
			pHandled = true;
		}
		finally
		{
			m_isCancellingJumpList = false;
		}

		return pHandled;
	}


	// Sets internal flags and then calls ToggleActiveView(), so that when
	// focus changes as a result of ToggleActiveView(), the new item is focused
	// using the specified FocusState
	internal void ToggleActiveViewWithFocusState(
		FocusState focusState)
	{
		bool canChangeViews = false;

		try
		{
			canChangeViews = CanChangeViews;

			if (canChangeViews)
			{
				if (FocusState.Keyboard == focusState)
				{
					m_isProcessingKeyboardInput = true;
				}
				else if (FocusState.Pointer == focusState)
				{
					m_isProcessingPointerInput = true;
				}
				else
				{
					MUX_ASSERT(false, "Error: ToggleActiveViewWithFocusState() only supports Keyboard and Pointer FocusStates");
				}

				ToggleActiveView();
			}
		}
		finally
		{
			m_isProcessingKeyboardInput = false;
			m_isProcessingPointerInput = false;
		}
	}

	// DirectManipulationStateChangeHandler implementation
	void IDirectManipulationStateChangeHandler.NotifyStateChange(
		DMManipulationState state,
		float xCumulativeTranslation,
		float yCumulativeTranslation,
		float zCumulativeFactor,
		float xCenter,
		float yCenter,
		bool isInertial,
		bool isTouchConfigurationActivated,
		bool isBringIntoViewportConfigurationActivated)
	{
		float zoomFactor = 1.0f;
		bool isHandled = false;
		bool canChangeViews = true;
		bool inZoomedInView = false;

		try
		{
#if SEZO_DBG
			double dbg_width = 0;
			double dbg_height = 0;

			if (m_tpScrollViewer is not null)
			{
				// notice use of viewport width for debugging ease
				dbg_width = m_tpScrollViewer.ComputePixelViewportWidth(null, false);
				dbg_height = m_tpScrollViewer.ComputePixelViewportHeight(null, false);
			}
#endif // SEZO_DBG

			inZoomedInView = IsZoomedInViewActive;

			switch (state)
			{
				case DMManipulationState.DMManipulationStarting:
#if SEZO_DBG
					g_szSEZODbg = $"SeZo is getting the Starting DM state, width: {dbg_width}, height {dbg_height}.";
					Trace(g_szSEZODbg);
#endif // SEZO_DBG
					if (m_tpScrollViewer is not null)
					{
						m_tpScrollViewer.m_inSemanticZoomAnimation = true;
					}

					// compare against this factor
					m_cumulativeZoomFactorAtStartOfManipulation = zCumulativeFactor;
					break;

				case DMManipulationState.DMManipulationStarted:

					// stores how we started this manipulation. This is being used during DManipulationDelta
					// to determine which thresholds to use

					// this value is not trustworthy if we did an api change. We have already set the inZoomedInView value
					m_zoomOriginatesFromZoomedInView = m_changePhase == SemanticZoomPhase.SemanticZoomPhase_API_SwitchingViews ? !inZoomedInView : inZoomedInView;
					UpdateThresholds();

					// write down the center point so we might use that information during ChangeView
					m_zoomPoint.X = xCenter;
					m_zoomPoint.Y = yCenter;

					// setting the other zoompoints to (0,0) indicates that they need to be calculated at ChangeView time
					m_zoomPointForZoomedInView.X = m_zoomPointForZoomedInView.Y = m_zoomPointForZoomedOutView.X = m_zoomPointForZoomedOutView.Y = 0;

#if SEZO_DBG
					g_szSEZODbg = $"SeZo is getting the Started DM state, width: {dbg_width}, height {dbg_height}, xCenter {xCenter}, yCenter {yCenter}.";
					Trace(g_szSEZODbg);
#endif // SEZO_DBG

					break;

				case DMManipulationState.DMManipulationDelta:
				case DMManipulationState.DMManipulationLastDelta:
					if (state == DMManipulationState.DMManipulationDelta)
					{
						canChangeViews = CanChangeViews;
						if (canChangeViews &&
							!DoubleUtil.AreWithinTolerance(m_cumulativeZoomFactorAtStartOfManipulation, zCumulativeFactor, zoomDeltaThreshold) &&
							(m_changePhase == SemanticZoomPhase.SemanticZoomPhase_Idle || m_changePhase == SemanticZoomPhase.SemanticZoomPhase_DM_SwitchingViews) &&
							!isInertial)
						{
							if (m_tpScrollViewer is not null)
							{
								// the cumulative zoomfactor is calculated by the start of the manipulation and treating
								// that zoomfactor as 1.0. This is not what we use to determine viewchange point by.
								// Thresholds are calculated based on the actual zoomfactor.
								zoomFactor = m_tpScrollViewer.ZoomFactor;
							}

							if (m_zoomOriginatesFromZoomedInView)
							{
								if (inZoomedInView && zoomFactor < _upperThresholdLow)
								{
									isHandled = true;
								}
								else if (!inZoomedInView && zoomFactor > _upperThresholdHigh)
								{
									isHandled = true;
								}
							}
							else
							{
								if (!inZoomedInView && zoomFactor > _lowerThresholdHigh)
								{
									isHandled = true;
								}
								else if (inZoomedInView && zoomFactor < _lowerThresholdLow)
								{
									isHandled = true;
								}
							}

							if (isHandled)
							{
#if SEZO_DBG
								g_szSEZODbg = $"SeZo is in a delta that crosses a threshold. Calling ChangeView. zoomFactor {zoomFactor}.";
								Trace(g_szSEZODbg);
#endif // SEZO_DBG

								// by putting a lock on this, and calling put_IsZoomedInViewActive, we tell the handler to not
								// change the phase. By calling the property, normally we would get a phase of _API_SwitchingViews.
								// This is the only place where that is not correct.
								m_phaseChangeLockDuringViewSwitch = true;
								m_changePhase = SemanticZoomPhase.SemanticZoomPhase_DM_SwitchingViews;
								IsZoomedInViewActive = !inZoomedInView;
							}

							// initialize the viewchange as soon as a DM manipulation starts
							if (canChangeViews && !m_calledInitializeViewChangeSinceManipulationStart)
							{
								ISemanticZoomInformation? spSourceView = null;
								ISemanticZoomInformation? spDestinationView = null;

								// capture that any ChangeView will have been caused by pointer input
								m_isProcessingPointerInput = true;

								// Get the source and destination views/parts
								if (inZoomedInView)
								{
									spSourceView = ZoomedInView;
									spDestinationView = ZoomedOutView;
								}
								else
								{
									spDestinationView = ZoomedInView;
									spSourceView = ZoomedOutView;
								}

								if (spSourceView is not null)
								{
									spSourceView.InitializeViewChange();
								}
								if (spDestinationView is not null)
								{
									spDestinationView.InitializeViewChange();
								}

								m_calledInitializeViewChangeSinceManipulationStart = true;
							}

						}  // switching because of DM input
					} // state is delta


					if (m_tpScrollViewer is not null)
					{
						// user interrupts when we see that we are not using a BringIntoViewportConfiguration
						// even though we are in a state where we absolutely expect one
						if ((m_changePhase == SemanticZoomPhase.SemanticZoomPhase_API_SwitchingViews ||
							 m_changePhase == SemanticZoomPhase.SemanticZoomPhase_DM_CompletingViews) &&
							!isBringIntoViewportConfigurationActivated)
						{
							// we interrupt, so we wish to go to idle again.
							// notice that we do not call Initialize again
							// since we are guaranteed a completed state still.
							m_changePhase = SemanticZoomPhase.SemanticZoomPhase_Idle;

#if SEZO_DBG
							g_szSEZODbg = $"SeZo is interrupting the biv call DMState: {state}, changephase {m_changePhase}.";
							Trace(g_szSEZODbg);
#endif // SEZO_DBG

							// we have interrupted, potentially a zoom. The factor that we currently are in,
							// should be used to indicate whether we have truly zoomed
							m_cumulativeZoomFactorAtStartOfManipulation = zCumulativeFactor;

							// Temporary workaround for DManip bug 799346
							// Undo the zoom factor boundary adjustments
							m_tpScrollViewer.SetDirectManipulationOverridingZoomBoundaries();
						}

						// nicely animate to our final position when the fingers were let go (we entered inertia mode)
						// Inertia may start in DMManipulationDelta or DMManipulationLastDelta
						else if (((state == DMManipulationState.DMManipulationDelta && isInertial) || state == DMManipulationState.DMManipulationLastDelta) &&
							(m_changePhase == SemanticZoomPhase.SemanticZoomPhase_Idle || m_changePhase == SemanticZoomPhase.SemanticZoomPhase_DM_SwitchingViews))
						{
							// Since we live in a stretched up ScrollViewer, we take control by calling BringIntoViewport
							Rect bounds = default;
							double offsetX = 0;
							double offsetY = 0;
							bool handled = false;

							bounds = CalculateBounds();

							zoomFactor = m_tpScrollViewer.ZoomFactor;
							offsetX = m_tpScrollViewer.HorizontalOffset;
							offsetY = m_tpScrollViewer.VerticalOffset;

							// crucial to only call BringIntoViewport if there is a change to scroll to.
							// if we do not, we get into deadlocks, infinite cycles and asserts.
							if (DoubleUtil.Abs(zoomFactor - (inZoomedInView ? _zoomMax : _zoomMin)) > c_minimumZoomDelta ||
								 DoubleUtil.Abs(bounds.X * (inZoomedInView ? _zoomMax : _zoomMin) - offsetX) >= c_minimumBoundsDelta ||
								 DoubleUtil.Abs(bounds.Y * (inZoomedInView ? _zoomMax : _zoomMin) - offsetY) >= c_minimumBoundsDelta)
							{
#if SEZO_DBG
								g_szSEZODbg = $"SeZo is doing a biv animation to finish a gesture, DMState: {state}, bounds.X: {bounds.X}, bounds.Y: {bounds.Y}, bounds.Width: {bounds.Width}, bounds.Height: {bounds.Height}, zf: {zoomFactor}, offsetX: {offsetX}, offsetY: {offsetY}.";
								Trace(g_szSEZODbg);
#endif // SEZO_DBG

								m_changePhase = SemanticZoomPhase.SemanticZoomPhase_DM_CompletingViews;

								// Temporary workaround for DManip bug 799346
								m_tpScrollViewer.SetDirectManipulationOverridingZoomBoundaries();

								handled = m_tpScrollViewer.BringIntoViewport(
									bounds,
									false /*skipDuringTouchContact*/,
									false /*skipAnimationWhileRunning*/,
									true  /*animate*/);
#if HAS_UNO
								// TODO Uno specific: see CorrectViewForScrollViewerLimitations (SemanticZoom.uno.cs).
								CorrectViewForScrollViewerLimitations();
#endif
							}
							else
							{
								// did not have to complete this for some reason, so reset to idle
								m_changePhase = SemanticZoomPhase.SemanticZoomPhase_Idle;
							}
						}
					}
					break;

				case DMManipulationState.DMManipulationCompleted:
					{
						Rect bounds = default;

#if SEZO_DBG
						g_szSEZODbg = $"SeZo is getting a completed DM state, width: {dbg_width}, height {dbg_height}";
						Trace(g_szSEZODbg);
#endif // SEZO_DBG

						if (m_tpScrollViewer is not null)
						{
							// Temporary workaround for DManip bug 799346
							m_tpScrollViewer.ResetDirectManipulationOverridingZoomBoundaries();
						}

						// a complete comes as either the end of the BringIntoView call by ChangeView
						// or by the completion of a gesture.
						// We complete the session only after we have completely finished our viewchange.
						// This is indicated by a cleared out m_tpCompletedArgs.
						// That means if the fadein/fadeout is still occurring
						// (we have not called OnViewChangeCompleted yet), we should not complete here, but
						// rely on ViewChangeAnimationFinished
						if (m_calledInitializeViewChangeSinceManipulationStart && m_tpCompletedArgs is null)
						{
							ISemanticZoomInformation? spSourceView = null;
							ISemanticZoomInformation? spDestinationView = null;

							m_calledInitializeViewChangeSinceManipulationStart = false;

							// Get the source and destination views/parts
							if (inZoomedInView)
							{
								spDestinationView = ZoomedInView;
								spSourceView = ZoomedOutView;
							}
							else
							{
								spSourceView = ZoomedInView;
								spDestinationView = ZoomedOutView;
							}

							// Cleanup the views
							if (spSourceView is not null)
							{
								spSourceView.CompleteViewChange();
							}
							if (spDestinationView is not null)
							{
								spDestinationView.CompleteViewChange();
							}
						}

						// mark that DM is completely done with the animation.
						m_changePhase = SemanticZoomPhase.SemanticZoomPhase_Idle;

						// get rid of all the corrections.
						if (m_tpZoomedInTransform is not null)
						{
							m_tpZoomedInTransform.TranslateX = 0;
							m_tpZoomedInTransform.TranslateY = 0;
						}

						if (m_tpZoomedOutTransform is not null)
						{
							m_tpZoomedOutTransform.TranslateX = 0;
							m_tpZoomedOutTransform.TranslateY = 0;
						}


						if (m_tpScrollViewer is not null)
						{
							bounds = CalculateBounds();

							m_tpScrollViewer.ScrollToHorizontalOffsetInternal(bounds.X * (!inZoomedInView ? _zoomMin : 1));
							m_tpScrollViewer.ScrollToVerticalOffsetInternal(bounds.Y * (!inZoomedInView ? _zoomMin : 1));
							m_tpScrollViewer.ZoomToFactorInternal((float)(inZoomedInView ? _zoomMax : _zoomMin), true /*delayAndFlushViewChanged*/);
#if HAS_UNO
							// TODO Uno specific: see CorrectViewForScrollViewerLimitations (SemanticZoom.uno.cs).
							CorrectViewForScrollViewerLimitations();
#endif
						}

#if SEZO_DBG
						{
							g_szSEZODbg = $"Completed DM State has removed corrections. Set offset to x: {bounds.X * (!inZoomedInView ? _zoomMin : 1)}, y: {bounds.Y * (!inZoomedInView ? _zoomMin : 1)}";
							Trace(g_szSEZODbg);
						}
#endif // SEZO_DBG

						break;
					}
			}
		}
		finally
		{
			m_isProcessingPointerInput = false;
			m_phaseChangeLockDuringViewSwitch = false;
		}
	}

	internal void AutomationSemanticZoomOnToggle()
	{
		bool canChangeViews = false;

		canChangeViews = CanChangeViews;

		if (canChangeViews)
		{
			// Jump to focused item through UIAutomation
			this.ToggleActiveView();
		}
	}

	internal FrameworkElement? AutomationGetActivePresenter()
	{
		FrameworkElement? ppActivePresenter = null;
		bool isZoomedIn = false;

		isZoomedIn = IsZoomedInViewActive;

		if (isZoomedIn && m_tpZoomedInPresenterPart is not null)
		{
			ppActivePresenter = m_tpZoomedInPresenterPart;
		}
		else if (!isZoomedIn && m_tpZoomedOutPresenterPart is not null)
		{
			ppActivePresenter = m_tpZoomedOutPresenterPart;
		}
		else
		{
			ppActivePresenter = null;
		}

		return ppActivePresenter;
	}

	private void AutomationReparentPresenters(
		SemanticZoomAutomationPeer sezoPeer)
	{
		SemanticZoomAutomationPeer spSemanticZoomAutomationPeer = sezoPeer;

		if (m_tpZoomedInPresenterPart is not null)
		{
			UIElement spPresenterAsUIElement;
			List<AutomationPeer> spAPChildren;
			int childCount = 0;

			spPresenterAsUIElement = m_tpZoomedInPresenterPart;

			spAPChildren = new List<AutomationPeer>();
#if HAS_UNO
			// TODO Uno specific: FrameworkElementAutomationPeer.GetAutomationPeerChildren(element, children) is private in Uno;
			// GetAutomationPeersForChildrenOfElement is its internal wrapper.
			spAPChildren.AddRange(spSemanticZoomAutomationPeer.GetAutomationPeersForChildrenOfElement(spPresenterAsUIElement));
#else
			spSemanticZoomAutomationPeer.GetAutomationPeerChildren(
			spPresenterAsUIElement, spAPChildren);
#endif

			childCount = spAPChildren.Count;

			for (int childIdx = 0; childIdx < childCount; childIdx++)
			{
				AutomationPeer spPresenterSubpeer;
				spPresenterSubpeer = spAPChildren[childIdx];

				// CoreImports::SetAutomationPeerParent
				spPresenterSubpeer.SetParent(spSemanticZoomAutomationPeer);
			}
		}

		if (m_tpZoomedOutPresenterPart is not null)
		{
			UIElement spPresenterAsUIElement;
			List<AutomationPeer> spAPChildren;
			int childCount = 0;

			spPresenterAsUIElement = m_tpZoomedOutPresenterPart;

			spAPChildren = new List<AutomationPeer>();
#if HAS_UNO
			// TODO Uno specific: FrameworkElementAutomationPeer.GetAutomationPeerChildren(element, children) is private in Uno;
			// GetAutomationPeersForChildrenOfElement is its internal wrapper.
			spAPChildren.AddRange(spSemanticZoomAutomationPeer.GetAutomationPeersForChildrenOfElement(spPresenterAsUIElement));
#else
			spSemanticZoomAutomationPeer.GetAutomationPeerChildren(
			spPresenterAsUIElement, spAPChildren);
#endif

			childCount = spAPChildren.Count;

			for (int childIdx = 0; childIdx < childCount; childIdx++)
			{
				AutomationPeer spPresenterSubpeer;
				spPresenterSubpeer = spAPChildren[childIdx];

				// CoreImports::SetAutomationPeerParent
				spPresenterSubpeer.SetParent(spSemanticZoomAutomationPeer);
			}
		}
	}

	// Create SemanticZoomAutomationPeer to represent the SemanticZoom.
	/// <inheritdoc />
	protected override AutomationPeer OnCreateAutomationPeer()
	{
		AutomationPeer ppAutomationPeer;
		SemanticZoomAutomationPeer spSemanticZoomAutomationPeer;

#if !HAS_UNO
		// TODO Uno: The activation factory and CreateInstanceWithOwner aggregation are replaced by the peer's constructor.
		// spActivationFactory.Attach(ctl::ActivationFactoryCreator<DirectUI::SemanticZoomAutomationPeerFactory>::CreateActivationFactory());
		// IFC(spActivationFactory.As(&spSemanticZoomAPFactory));
#endif

		spSemanticZoomAutomationPeer = new SemanticZoomAutomationPeer(this);

		ppAutomationPeer = spSemanticZoomAutomationPeer;
		m_hasAutomationPeer = true;

		AutomationReparentPresenters(spSemanticZoomAutomationPeer);

		return ppAutomationPeer;
	}

	// Handles when a key is pressed down on the SemanticZoom.
	/// <inheritdoc />
	protected override void OnKeyDown(
		KeyRoutedEventArgs pArgs)
	{
		bool isHandled = false;

		try
		{
			m_isProcessingKeyboardInput = true;

			ArgumentNullException.ThrowIfNull(pArgs);
			isHandled = pArgs.Handled;
			if (!isHandled)
			{
				bool canChangeViews = true;
				canChangeViews = CanChangeViews;
				if (canChangeViews)
				{
					ZoomDirection messageZoomDirection = ZoomDirection.ZoomDirection_None;
					VirtualKeyModifiers modifiers = VirtualKeyModifiers.None;
					VirtualKey key = VirtualKey.None;
					bool isZoomedInViewActive = false;

					// Get the current view so we can determine whether the desired key
					// press can navigate to the desired view
					isZoomedInViewActive = IsZoomedInViewActive;
					modifiers = GetKeyboardModifiers();
					key = pArgs.Key;
					messageZoomDirection = ScrollViewer.GetKeyboardMessageZoomAction(modifiers, key);

					if (messageZoomDirection == ZoomDirection.ZoomDirection_Out)
					{
						// We can only change to the ZoomedOutView if we're already
						// in the ZoomedInView
						if (isZoomedInViewActive)
						{
							isHandled = true;
							IsZoomedInViewActive = false;
						}
					}
					else if (messageZoomDirection == ZoomDirection.ZoomDirection_In)
					{
						// We can only change to the ZoomedInView if we're
						// already in the ZoomedOutView
						if (!isZoomedInViewActive)
						{
							isHandled = true;
							IsZoomedInViewActive = true;
						}
					}

					// Update when we've handled the event
					if (isHandled)
					{
						pArgs.Handled = isHandled;
					}
				}
			}
		}
		finally
		{
			m_isProcessingKeyboardInput = false;
		}
	}

	// Handles when the mouse wheel spins to change active views.
	/// <inheritdoc />
	protected override void OnPointerWheelChanged(
		PointerRoutedEventArgs pArgs)
	{
		bool isHandled = false;

		try
		{
			ArgumentNullException.ThrowIfNull(pArgs);

			m_isProcessingPointerInput = true;

			base.OnPointerWheelChanged(pArgs);

			isHandled = pArgs.Handled;
			if (!isHandled)
			{
				// allow zooming using mouse in Win8 desktop apps. Phone does not have mouse in phone blue.
				bool shouldAllowMouseZoom = true;

				// in threshold mouse zoom is disabled by default. unless you enable zoom mode on the
				// ScrollViewer
				if (m_tpScrollViewer is not null)
				{
					ZoomMode zoomMode = ZoomMode.Disabled;

					zoomMode = m_tpScrollViewer.ZoomMode;
					shouldAllowMouseZoom = zoomMode != ZoomMode.Disabled;
				}
				else
				{
					shouldAllowMouseZoom = false;
				}

				if (shouldAllowMouseZoom)
				{
					bool canChangeViews = true;
					canChangeViews = CanChangeViews;
					if (canChangeViews)
					{
						// Only use Ctrl+Mousewheel to change the zoom
						VirtualKeyModifiers modifiers = VirtualKeyModifiers.None;
						modifiers = GetKeyboardModifiers();
						if ((modifiers & VirtualKeyModifiers.Control) != 0)
						{
							int delta = 0;
							bool isZoomedInViewActive = false;
							PointerPointProperties? spPointerProperties = null;
							PointerPoint? spPointerPoint = null;

							// Get the amount scrolled
							spPointerPoint = pArgs.GetCurrentPoint(this);
							spPointerProperties = spPointerPoint.Properties;
							ArgumentNullException.ThrowIfNull(spPointerProperties);
							delta = spPointerProperties.MouseWheelDelta;

							// get the point that we scrolled on
							m_zoomPoint = spPointerPoint.Position;

							// Get the current view so we can determine whether the desired zoom gesture
							// can navigate to the desired view
							isZoomedInViewActive = IsZoomedInViewActive;

							// set to gesture emulation
							m_emulatingGesture = true;

							// We can only change to the ZoomedInView if we're already in the
							// ZoomedOutView
							if (!isZoomedInViewActive && delta > 0)
							{
								isHandled = true;
								IsZoomedInViewActive = true;
							}
							// We can only change to the ZoomedOutView if we're already in the
							// ZoomedInView
							else if (isZoomedInViewActive && delta < 0)
							{
								isHandled = true;
								IsZoomedInViewActive = false;
							}

							// Update when we've handled the event
							if (isHandled)
							{
								pArgs.Handled = isHandled;
							}
						}
					}
				}
			}
		}
		finally
		{
			m_emulatingGesture = false;
			m_isProcessingPointerInput = false;
		}
	}

	// clamps a value to be within a min and max value
	private static float Clamp(double value, double min, double max)
	{
		if (value >= min && value <= max)
		{
			return (float)value;
		}
		if (value < min)
		{
			return (float)min;
		}
		else
		{
			return (float)max;
		}
	}

	// matches DUI implementation that calculates the threshold points where we switch
	private void UpdateThresholds()
	{
		float zoomRange = (float)(_zoomMax - _zoomMin);
		if (zoomRange > 0)
		{
			float upperDelta = Clamp((zoomRange * _upperThresholdDelta), c_thresholdDeltaMin, c_thresholdDeltaMax);
			float lowerDelta = Clamp((zoomRange * _lowerThresholdDelta), c_thresholdDeltaMin, c_thresholdDeltaMax);
			float thresholdBufferDelta = Clamp(_thresholdBufferDelta, c_thresholdBufferDeltaMin, c_thresholdBufferDeltaMax);

			_upperThresholdLow = (float)(_zoomMax - upperDelta - thresholdBufferDelta);
			_upperThresholdHigh = (float)(_zoomMax - upperDelta);
			_lowerThresholdLow = (float)(_zoomMin + lowerDelta);
			_lowerThresholdHigh = (float)(_zoomMin + lowerDelta + thresholdBufferDelta);

			MUX_ASSERT((_upperThresholdLow > _zoomMin) && (_lowerThresholdHigh < _zoomMax));
		}
		else
		{
			_upperThresholdHigh = _upperThresholdLow = _lowerThresholdHigh = _lowerThresholdLow = (float)_zoomMax;
		}
	}

	// Raise the ViewChangeStarted event.
	private void OnViewChangeStarted(
		SemanticZoomViewChangedEventArgs e)
	{
		ArgumentNullException.ThrowIfNull(e);

		// Raise the event
		ViewChangeStarted?.Invoke(this, e);
	}

	// Raise the ViewChangeCompleted event.
	private void OnViewChangeCompleted(
		SemanticZoomViewChangedEventArgs e)
	{
		try
		{
			ArgumentNullException.ThrowIfNull(e);

			// Raise the event
			ViewChangeCompleted?.Invoke(this, e);
		}
		finally
		{
			m_isProcessingViewChange = false;
		}
	}

	// This method does nothing on Windows no-op (it's under an APISet
	// SemanticZoom_JumpList) to toggle the active view if we're in jump
	// list behavior.
	internal bool ToggleActiveViewFromHeaderItem()
	{
		bool bToggled = false;

		ToggleActiveView();
		bToggled = true;

		return bToggled;
	}

	// Change from one view to another.
	private void ChangeViews()
	{
		// calls to this method are deferred until applytemplate has run
		// therefore spSourcePart and spDestinationPart can be guaranteed to have
		// been initialized.

		bool canChangeViews = true;
		bool changingToZoomedOutView = false;
		ISemanticZoomInformation? spSourceView;
		ISemanticZoomInformation? spDestinationView;
		FrameworkElement? spSourcePart;
		FrameworkElement? spDestinationPart;
		SemanticZoomLocation? spSourceItem;
		SemanticZoomLocation? spDestinationItem;
		SemanticZoomViewChangedEventArgs spArgs;

		Rect sourceCoordinateSystem = default;
		Rect destinationCoordinateSystem = default;    // we will compare this the end result after make visible has run and setup correction animations

		canChangeViews = CanChangeViews;
		if (!canChangeViews)
		{
			// IFCEXPECT(canChangeViews)
			throw new InvalidOperationException();
		}

		m_isProcessingViewChange = true;

		if (SharedHelpers.IsInDesignModeV2())
		{
			// ChangeViews will show a nice transition when we switch. In this case we need to
			// preempt that by going to the new visualstate immediately as we do not want
			// any visual transitions in design mode.
			UpdateVisualState(false);
		}

		// Determine if we're flipping from ZoomedInView to ZoomedOutView (note: This
		// method is only called via the property changed handler when
		// IsZoomedInViewActive is updated - so the value has already been updated
		// before we change the view and we need to flip it here)
		changingToZoomedOutView = IsZoomedInViewActive;
		changingToZoomedOutView = !changingToZoomedOutView;

		// Get the source and destination views/parts
		if (changingToZoomedOutView)
		{
			spSourceView = ZoomedInView;
			spDestinationView = ZoomedOutView;
			spSourcePart = m_tpZoomedInPresenterPart;
			spDestinationPart = m_tpZoomedOutPresenterPart;

			if (m_tpZoomedOutTransform is not null)
			{
				m_tpZoomedOutTransform.TranslateX = 0;
				m_tpZoomedOutTransform.TranslateY = 0;
			}
		}
		else
		{
			spSourceView = ZoomedOutView;
			spDestinationView = ZoomedInView;
			spSourcePart = m_tpZoomedOutPresenterPart;
			spDestinationPart = m_tpZoomedInPresenterPart;

			if (m_tpZoomedInTransform is not null)
			{
				m_tpZoomedInTransform.TranslateX = 0;
				m_tpZoomedInTransform.TranslateY = 0;
			}
		}

		ToggleBackKeyListener(changingToZoomedOutView);

		// Initialize the views
		// this has already been taken care of by NotifyStateChange
		// in the case of a DM driven change
		if (m_changePhase == SemanticZoomPhase.SemanticZoomPhase_API_SwitchingViews &&
			!m_calledInitializeViewChangeSinceManipulationStart)
		{
			if (spSourceView is not null)
			{
				spSourceView.InitializeViewChange();
			}
			if (spDestinationView is not null)
			{
				spDestinationView.InitializeViewChange();
			}
			m_calledInitializeViewChangeSinceManipulationStart = true;
		}

		// Allow the SemanticZoomInformation views to setup the view change
		spSourceItem = new SemanticZoomLocation();
		spDestinationItem = new SemanticZoomLocation();

		// initialize to correct values
		if (m_tpScrollViewer is not null && spSourceView is not null && spDestinationView is not null && !m_isPendingViewChange)
		{
			ISemanticZoomInformation? spZoomedInView = null;
			UIElement? spZoomedInContent = null;

			ISemanticZoomInformation? spZoomedOutView = null;
			UIElement? spZoomedOutContent = null;

			Point zoomPointZoomedInView = new Point(0, 0);
			Point zoomPointZoomedOutView = new Point(0, 0);

			// todo: move this outside of this if().
			spZoomedInView = ZoomedInView;
			spZoomedInContent = spZoomedInView as UIElement;
			spZoomedOutView = ZoomedOutView;
			spZoomedOutContent = spZoomedOutView as UIElement;

			// the zoompoint (if relevant) can come from two places:
			// 1. ctrl-mousewheel, in which case it is just a point relative to this element
			//    this point is in layoutpixels, relative to SeZo
			//    We will need to hand it off relative to the correct view in their coordinate system
			//
			// 2. DM (during pinch gesture) in which case it is a point relative to the manipulated element
			//    normalized to DM factor 1 (natural size/layout pixels)


			// track which method was used to zoom
			short zoomType = _zoomedClick;

			if (m_changePhase == SemanticZoomPhase.SemanticZoomPhase_DM_SwitchingViews || m_emulatingGesture)
			{
				if (m_changePhase == SemanticZoomPhase.SemanticZoomPhase_API_SwitchingViews)
				{
					// case 1: point is relative to sezo

					GeneralTransform? spTransformFromSezoToZoomedInContent = null;
					GeneralTransform? spTransformFromSezoToZoomedOutContent = null;

					// get the transforms between these two visuals
					spTransformFromSezoToZoomedInContent = TransformToVisual(spZoomedInContent);
					spTransformFromSezoToZoomedOutContent = TransformToVisual(spZoomedOutContent);

					m_zoomPointForZoomedInView = spTransformFromSezoToZoomedInContent.TransformPoint(m_zoomPoint);
					m_zoomPointForZoomedOutView = spTransformFromSezoToZoomedOutContent.TransformPoint(m_zoomPoint);

					// no corrections to take in
					zoomPointZoomedInView = m_zoomPointForZoomedInView;
					zoomPointZoomedOutView = m_zoomPointForZoomedOutView;

					zoomType = _zoomedWheel;
				}
				else
				{
					// case 2: point is relative to manipulated element
					double width = 0;
					double height = 0;
					double offsetX = 0;
					double offsetY = 0;

					double correctionX = 0;
					double correctionY = 0;

					FrameworkElement? spZoomedInFE = null;
					FrameworkElement? spZoomedOutFE = null;

					Point zoomPoint = m_zoomPoint;
					object? spManipulatedElement = null;
					FrameworkElement? spManipulatedFE = null;


					spManipulatedElement = m_tpScrollViewer.Content;
					spManipulatedFE = spManipulatedElement as FrameworkElement;

					spZoomedInFE = m_tpZoomedInPresenterPart;
					spZoomedOutFE = m_tpZoomedOutPresenterPart;

					if (m_tpManipulatedElementTransform is not null)
					{
						offsetX = m_tpManipulatedElementTransform.TranslateX;
						offsetY = m_tpManipulatedElementTransform.TranslateY;
					}
					zoomPoint.X -= (float)offsetX;
					zoomPoint.Y -= (float)offsetY;

					// only calculate once (in case we're doing many changeviews)
					if (DoubleUtil.AreClose(m_zoomPointForZoomedInView.X, 0) && DoubleUtil.AreClose(m_zoomPointForZoomedInView.Y, 0))
					{
						if (spZoomedInFE is not null)
						{
							width = spZoomedInFE.ActualWidth;
							height = spZoomedInFE.ActualHeight;
						}

						m_zoomPointForZoomedInView = zoomPoint;

						// deduct the offsets
						m_zoomPointForZoomedInView.X -= (float)width * (float)_zoomMin;
						m_zoomPointForZoomedInView.Y -= (float)height * (float)_zoomMin;

					}

					zoomPointZoomedInView = m_zoomPointForZoomedInView;

					// and each time correction
					if (m_tpZoomedInTransform is not null)
					{
						correctionX = m_tpZoomedInTransform.TranslateX;
						correctionY = m_tpZoomedInTransform.TranslateY;
						zoomPointZoomedInView.X -= (float)correctionX / (float)_zoomMin;
						zoomPointZoomedInView.Y -= (float)correctionY / (float)_zoomMin;
					}


					// work on the zoomedoutviews point
					if (DoubleUtil.AreClose(m_zoomPointForZoomedOutView.X, 0) && DoubleUtil.AreClose(m_zoomPointForZoomedOutView.Y, 0))
					{
						m_zoomPointForZoomedOutView = zoomPoint;

						// there is a factor of 2 involved
						m_zoomPointForZoomedOutView.X *= _zoomMin;
						m_zoomPointForZoomedOutView.Y *= _zoomMin;
					}

					zoomPointZoomedOutView = m_zoomPointForZoomedOutView;

					// and its correction
					if (m_tpZoomedOutTransform is not null)
					{
						correctionX = m_tpZoomedOutTransform.TranslateX;
						correctionY = m_tpZoomedOutTransform.TranslateY;

						zoomPointZoomedOutView.X -= (float)correctionX;
						zoomPointZoomedOutView.Y -= (float)correctionY;
					}

					zoomType = _zoomedPinch;
				}

				spSourceItem.ZoomPoint = changingToZoomedOutView ? zoomPointZoomedInView : zoomPointZoomedOutView;
				spDestinationItem.ZoomPoint = changingToZoomedOutView ? zoomPointZoomedOutView : zoomPointZoomedInView;
			}

#if HAS_UNO
			// TODO Uno specific: TraceLogging telemetry is not available in Uno; the same data is written to the trace log.
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"SeZoZoom IsZoomingOut: {changingToZoomedOutView}, Type: {zoomType}");
			}
#else
			// TraceLoggingWrite(g_hTraceProvider, "SeZoZoom", TelemetryPrivacyDataTag(PDT_ProductAndServicePerformance), TraceLoggingKeyword(MICROSOFT_KEYWORD_TELEMETRY), TraceLoggingBoolean(changingToZoomedOutView, "IsZoomingOut"), TraceLoggingInt16(zoomType, "Type"));
#endif

#if SEZO_DBG
			g_szSEZODbg = $"doing changeview with x {m_zoomPoint.X}, y {m_zoomPoint.Y}. ZoomedInViewCoordinates x {zoomPointZoomedInView.X}, y {zoomPointZoomedInView.Y}. ZoomedOutViewCoordinates x {zoomPointZoomedOutView.X}, y {zoomPointZoomedOutView.Y}.";
			Trace(g_szSEZODbg);
#endif //SEZO_DBG

		}

		// give the source view the chance to determine the item that was being pressed
		// possibly even suggest a destination item
		if (spSourceView is not null)
		{
			spSourceView.StartViewChangeFrom(spSourceItem, spDestinationItem);
		}

		// take the output from StartViewChangeFrom and convert coordinate systems between source and destination
		// the difficulty here really is about how you wish to handoff: (A) in the case of a direct manipulation (pinch)
		// we wish to do the handoff immediately, at the zoomfactor that is currently being applied. A
		// simple transformToVisual will suffice.
		// (B) in the case of a programmatic switch (ctrl-mousewheel for instance), we wish to do a handoff
		// where the destination will _endup_ in the location that sourceitem returned.
		if (m_tpScrollViewer is not null && !m_isPendingViewChange)
		{
			// case (A): we wish to have the destination element show up at the current location as
			// dictated by the sourceitem
			sourceCoordinateSystem = spSourceItem.Bounds;
			if (spSourcePart is not null)
			{
				GeneralTransform? spTransformFromSourceToDestination = null;
				spTransformFromSourceToDestination = spSourcePart.TransformToVisual(spDestinationPart);
				destinationCoordinateSystem = spTransformFromSourceToDestination.TransformBounds(sourceCoordinateSystem);
			}
			else
			{
				destinationCoordinateSystem = sourceCoordinateSystem;
			}


			if (m_changePhase == SemanticZoomPhase.SemanticZoomPhase_API_SwitchingViews)
			{
				// case (B): we wish to have the destination element show up at a location such that when we reach
				// the final zoomfactor we will be at the point that the source item is in right now
				float zoomfactor = 0;
				object? spManipulatedElement = null;
				FrameworkElement? spManipulatedFE = null;
				double width = 0;
				double height = 0;
				Point distanceToCenter = default;

				zoomfactor = m_tpScrollViewer.ZoomFactor;
				spManipulatedElement = m_tpScrollViewer.Content;
				spManipulatedFE = spManipulatedElement as FrameworkElement;

				width = spManipulatedFE!.ActualWidth;
				height = spManipulatedFE.ActualHeight;


				// the manipulated element is currently centered and at some zoomfactor (0.5)
				// the distance we have is the distance to the left of that manipulated element

				// calculate the distance to the center
				distanceToCenter.X = (float)(destinationCoordinateSystem.X - width / 2);
				distanceToCenter.Y = (float)(destinationCoordinateSystem.Y - height / 2);

				// this is how it would be if the pixels would remain at this zoomfactor
				// however, they will change zoomfactor

				// get the distanceToCenter if we go to our destination zoomfactor
				distanceToCenter.X *= zoomfactor;
				distanceToCenter.X /= (float)(changingToZoomedOutView ? _zoomMin : _zoomMax);
				distanceToCenter.Y *= zoomfactor;
				distanceToCenter.Y /= (float)(changingToZoomedOutView ? _zoomMin : _zoomMax);

				destinationCoordinateSystem.X = (float)(distanceToCenter.X + width / 2);
				destinationCoordinateSystem.Y = (float)(distanceToCenter.Y + height / 2);
			}
			spDestinationItem.Bounds = destinationCoordinateSystem;
		}

		// give the destination view the chance to determine a destination item
		if (spDestinationView is not null)
		{
			spDestinationView.StartViewChangeTo(spSourceItem, spDestinationItem);
		}

		// no need to transform this output, since it will already be in the destination coordinate system


		// Raise the ViewChangeStarted event
		spArgs = new SemanticZoomViewChangedEventArgs();
		spArgs.IsSourceZoomedInView = changingToZoomedOutView;
		spArgs.SourceItem = spSourceItem;
		spArgs.DestinationItem = spDestinationItem;
		OnViewChangeStarted(spArgs);

		// Make the destination the active view
		if (spSourceView is not null)
		{
			spSourceView.IsActiveView = false;
		}
		if (spDestinationView is not null)
		{
			spDestinationView.IsActiveView = true;
		}

		// Move the destination item into view (we're doing it as we start the
		// transition animation so any animation it does will take place as the
		// cross fade happens)
		spDestinationItem = spArgs.DestinationItem;

		if (spDestinationView is not null)
		{
			Rect remainder = new Rect(0, 0, 0, 0);

			// the main call that will attempt to overlap the two views.
			spDestinationView.MakeVisible(spDestinationItem!);

			// set correction transforms only during a pinch gesture.
			if (m_changePhase == SemanticZoomPhase.SemanticZoomPhase_DM_SwitchingViews)
			{
				SemanticZoomLocation? spConcreteLocation = null;

				spConcreteLocation = spDestinationItem;
				if (spConcreteLocation is not null)
				{
					// great, we have gotten a destination container as close to where it needs to be as possible
					// however, it could be that it was not able to completely get the destination container to
					// where it needed to be.

					// the delta that we still have to scroll is now in the destination bounds. We are introducing
					// that distance is in destination views coordinate system
					remainder = spConcreteLocation.Remainder;

#if SEZO_DBG
					g_szSEZODbg = $"SeZo got a remainder of {remainder.X}, {remainder.Y} that we could not get into view.";
					Trace(g_szSEZODbg);
#endif // SEZO_DBG

					if (m_tpScrollViewer is not null)
					{
						ScrollMode horizontalScrollMode = ScrollMode.Disabled;
						ScrollMode verticalScrollMode = ScrollMode.Disabled;

						horizontalScrollMode = m_tpScrollViewer.HorizontalScrollMode;
						verticalScrollMode = m_tpScrollViewer.VerticalScrollMode;

						if (changingToZoomedOutView)
						{
							if (m_tpZoomedOutTransform is not null)
							{
								// the zoomedoutview was our target
								if (horizontalScrollMode == ScrollMode.Enabled)
								{
									m_tpZoomedOutTransform.TranslateX = remainder.X;
								}
								if (verticalScrollMode == ScrollMode.Enabled)
								{
									m_tpZoomedOutTransform.TranslateY = remainder.Y;
								}
							}
						}
						else if (m_tpZoomedInTransform is not null)
						{
							// the zoomedinview was our target
							if (horizontalScrollMode == ScrollMode.Enabled)
							{
								m_tpZoomedInTransform.TranslateX = remainder.X * _zoomMin;
							}
							if (verticalScrollMode == ScrollMode.Enabled)
							{
								m_tpZoomedInTransform.TranslateY = remainder.Y * _zoomMin;
							}
						}
					}
				}
			}
		}

		// if programmatic, we will animate ourselves
		if (m_tpScrollViewer is not null &&
			!m_isPendingViewChange &&                                   // if during Applying of template, no animation is used
			m_changePhase == SemanticZoomPhase.SemanticZoomPhase_API_SwitchingViews &&    // only when we are switching for because of an API call.
			m_tpZoomedInTransform is not null &&                                    // needed for a correct call to BringIntoViewport
			m_tpZoomedOutTransform is not null)
		{
			Rect bounds = default;
			bool handled = false;

			bounds = CalculateBounds();
			if (SharedHelpers.IsInDesignModeV2())
			{
				ResetViewsAndSnapToActiveView();
#if SEZO_DBG
				g_szSEZODbg = "SeZo is skipping the animation for view change as we are in design mode.";
				Trace(g_szSEZODbg);
#endif // SEZO_DBG
			}
			else
			{
				handled = m_tpScrollViewer.BringIntoViewport(
					bounds,
					false /*skipDuringTouchContact*/,
					false /*skipAnimationWhileRunning*/,
					true  /*animate*/);
#if HAS_UNO
				// TODO Uno specific: see CorrectViewForScrollViewerLimitations and
				// EnsureDirectManipulationCompletedAfterBringIntoViewport (SemanticZoom.uno.cs).
				CorrectViewForScrollViewerLimitations();
				EnsureDirectManipulationCompletedAfterBringIntoViewport();
#endif
#if SEZO_DBG
				g_szSEZODbg = $"SeZo is doing a biv animation to finish a API call, bounds.X {bounds.X}, bounds.Y {bounds.Y}, bounds.Width {bounds.Width}, bounds.Height {bounds.Height}.";
				Trace(g_szSEZODbg);
#endif // SEZO_DBG
			}
		}

		// set hit-test visibility so that the front view (that might not be shown)
		// doesn't eat hits
		if (spSourcePart is not null)
		{
			spSourcePart.IsHitTestVisible = false;
			// This part is going out of view. We do not want it grabbing focus at that state.
			spSourcePart.SkipFocusSubtree = true;
		}
		if (spDestinationPart is not null)
		{
			spDestinationPart.IsHitTestVisible = true;
			// This part is coming into view, it can start grabbing the focus once more.
			spDestinationPart.SkipFocusSubtree = false;
		}


		// Go to the destination's visual state
		HideZoomOutButton(false /* bUseTransitions */);
		UpdateVisualState(true);

		m_tpCompletedArgs = spArgs; // store for later, used when the animation has ended

		// Raise the ViewChangeCompleted event
		spSourceItem = m_tpCompletedArgs.SourceItem;
		spDestinationItem = m_tpCompletedArgs.DestinationItem;

		if (spSourceView is not null)
		{
			spSourceView.CompleteViewChangeFrom(spSourceItem!, spDestinationItem!);
		}
		if (spDestinationView is not null)
		{
			spDestinationView.CompleteViewChangeTo(spSourceItem!, spDestinationItem!);
		}

		m_tpCompletedArgs.SourceItem = spSourceItem;
		m_tpCompletedArgs.DestinationItem = spDestinationItem;

		// normally we are deferred, but if the animation is not hooked we need to complete immediately
		if (m_isPendingViewChange || (changingToZoomedOutView && !m_isZoomedOutViewAnimationHooked) || (!changingToZoomedOutView && !m_isZoomedInViewAnimationHooked))
		{
			OnViewChangeCompleted(m_tpCompletedArgs);

			// we will ultimately always use DM to bring a SemanticZoomView into view.
			// so the complete should occur at the end of that animation.
			// If there was a pending view change or if there is no ScrollViewer in the
			// default template (such as the Phone's), we will not have used DM
			if ((m_isPendingViewChange || m_tpScrollViewer is null) && m_calledInitializeViewChangeSinceManipulationStart)
			{
				m_calledInitializeViewChangeSinceManipulationStart = false;
				if (spSourceView is not null)
				{
					spSourceView.CompleteViewChange();
				}
				if (spDestinationView is not null)
				{
					spDestinationView.CompleteViewChange();
				}
			}
			m_tpCompletedArgs = null;
		}
	}


	private void ViewChangeAnimationFinished(
		object? pUnused1,
		object? pUnused2)
	{
		bool inZoomedInView = false;
		ISemanticZoomInformation? spSourceView = null;
		ISemanticZoomInformation? spDestinationView = null;

		if (m_tpCompletedArgs is not null)
		{

			// if contentview is active now, the source was the jumpview
			inZoomedInView = IsZoomedInViewActive;

			// Get the source and destination views/parts
			if (inZoomedInView)
			{
				spDestinationView = ZoomedInView;
				spSourceView = ZoomedOutView;
			}
			else
			{
				spSourceView = ZoomedInView;
				spDestinationView = ZoomedOutView;
			}

			// this marks the event that we always raise after the
			// animation is done.
			OnViewChangeCompleted(m_tpCompletedArgs);

			// Cleanup the views only when DM session has already completed.
			// if DM has not yet completed, it means the session has not yet
			// ended, and we will call CompleteViewChange from DM.
			//
			// In it's turn, DM (NotifyStateChange) will forego calling CompleteViewChange
			// if it notices the animation has not finished yet (marked by m_tpCompletedArgs != null
			if (m_calledInitializeViewChangeSinceManipulationStart &&
				m_changePhase == SemanticZoomPhase.SemanticZoomPhase_Idle)
			{
				m_calledInitializeViewChangeSinceManipulationStart = false;
				if (spSourceView is not null)
				{
					spSourceView.CompleteViewChange();
				}
				if (spDestinationView is not null)
				{
					spDestinationView.CompleteViewChange();
				}
			}

			// clear out the args, this allows NotifyStateChange to complete ViewChanges if needed.
			m_tpCompletedArgs = null;
		}
	}

	// Calculate the position and bring the active view to view without
	// animations by re-evaluating the bounds we should be.
	private void ResetViewsAndSnapToActiveView()
	{
		// this continues the setup that was started in OnApplyTemplate. We need to have the ScrollViewers
		// template be expanded and have valid widths on our views.
		double extentWidth = 0;
		double extentHeight = 0;
		double viewportWidth = 0;
		double viewportHeight = 0;
		bool roundOffsets = false;
		float horizontalOffset = 0;
		float verticalOffset = 0;
		bool inZoomedInView = false;
		Size layoutSize = default;
#if !HAS_UNO
		Point targetPointClientDips = default;
#endif
		Rect availableMonitorRect = default;

		if (m_tpScrollViewer is null)
		{
			return;
		}

		if (m_hasAutomationPeer)
		{
			AutomationPeer? spAutomationPeer;

			spAutomationPeer = GetOrCreateAutomationPeer();
			if (spAutomationPeer is not null)
			{
				SemanticZoomAutomationPeer spSemanticZoomAutomationPeer;

				spSemanticZoomAutomationPeer = (SemanticZoomAutomationPeer)spAutomationPeer;
				AutomationReparentPresenters(spSemanticZoomAutomationPeer);
			}
		}

		inZoomedInView = IsZoomedInViewActive;

#if !HAS_UNO
		// TODO Uno: XamlOneCoreTransforms and DXamlCore::CalculateAvailableMonitorRect are not available in Uno;
		// the DisplayInformation fallback below is always used.
		if (!XamlOneCoreTransforms.IsEnabled())
		{
			// In some cases (XAML-on-win32) this code can get called during a size-changed event, before the island has a valid
			// rasterization scale.  If the rasterization scale is still unset, fall through and get the monitor size from DisplayInformation.
			// This could be wrong in the case that the island is on a different monitor than the CoreWindow.
			// http://osgvsowi/19285997 Semantic zoom inside an island may initialize itself incorrectly
			VisualTree? visualTree = VisualTree.GetForElement(this);
			if (visualTree is not null && visualTree.RasterizationScale != 0.0f)
			{
				availableMonitorRect = DXamlCore.Current.CalculateAvailableMonitorRect(this, targetPointClientDips);
			}
		}
#endif

		if (availableMonitorRect.Width == 0.0f)
		{
			// In OneCoreStrict/OneCoreTransforms mode the CalculateAvailableMonitorRect function isn't available.
			DisplayInformation displayInformation;
			displayInformation = DisplayInformation.GetForCurrentView();

			uint widthPixels;
			uint heightPixels;
			widthPixels = displayInformation.ScreenWidthInRawPixels;
			heightPixels = displayInformation.ScreenHeightInRawPixels;

			float zoomScale = RootScale.GetRasterizationScaleForElement(this);

			// This isn't as good as the non-OneCoreTransforms path yet (CalculateAvailableMonitorRect has more logic than this)
			// but is good enough for now for our purposes.
			// http://osgvsowi/12283211 -- Remove use of win32-based monitor functions, use display regions instead
			availableMonitorRect = new Rect(
				0.0f,
				0.0f,
				widthPixels / zoomScale,
				heightPixels / zoomScale);
		}


		// Picking 6 times the screen size because of x2 for the scaling and 3x to have enough manipulation room around the displayed middle.
		layoutSize.Width = availableMonitorRect.Width * 6;
		layoutSize.Height = availableMonitorRect.Height * 6;

		// this will stretch up the extent manually
		m_tpScrollViewer.SetLayoutSize(layoutSize);

		viewportWidth = m_tpScrollViewer.ComputePixelViewportWidth(null, false);
		viewportHeight = m_tpScrollViewer.ComputePixelViewportHeight(null, false);

		extentWidth = m_tpScrollViewer.ComputePixelExtentWidth();
		extentHeight = m_tpScrollViewer.ComputePixelExtentHeight();

		// the manipulated element is scaled up twice, so takes up two widths
		m_manipulatedElementOffset.X = (float)(extentWidth / 2 - viewportWidth);
		m_manipulatedElementOffset.Y = (float)(extentHeight / 2 - viewportHeight);

		// so we place it smack in the middle of our stretched up ScrollViewer
		if (m_tpManipulatedElementTransform is not null)
		{
			m_tpManipulatedElementTransform.TranslateX = m_manipulatedElementOffset.X;
			m_tpManipulatedElementTransform.TranslateY = m_manipulatedElementOffset.Y;
		}

		// calculate the horizontal and vertical offsets to scroll the ScrollViewer to. Note that we might end up in a sub-pixel boundary and cause jiggling when you resize
		// the window. To avoid this, we layout round the offsets if layout rounding is enabled (which by default it is).
		horizontalOffset = (float)((m_manipulatedElementOffset.X + ZOOMEDINVIEWCENTERINGCORRECTIONX(inZoomedInView, viewportWidth)) * (inZoomedInView ? _zoomMax : _zoomMin));
		verticalOffset = (float)((m_manipulatedElementOffset.Y + ZOOMEDINVIEWCENTERINGCORRECTIONY(inZoomedInView, viewportHeight)) * (inZoomedInView ? _zoomMax : _zoomMin));
		roundOffsets = UseLayoutRounding;
		if (roundOffsets)
		{
			horizontalOffset = (float)LayoutRound(horizontalOffset);
			verticalOffset = (float)LayoutRound(verticalOffset);
		}

		// start off scrolled to either the zoomed in or the zoomed out view
		m_tpScrollViewer.ScrollToHorizontalOffsetInternal(horizontalOffset);
		m_tpScrollViewer.ScrollToVerticalOffsetInternal(verticalOffset);
		m_tpScrollViewer.ZoomToFactorInternal(inZoomedInView ? (float)_zoomMax : (float)_zoomMin, true /*delayAndFlushViewChanged*/);
#if HAS_UNO
		// TODO Uno specific: see CorrectViewForScrollViewerLimitations (SemanticZoom.uno.cs).
		CorrectViewForScrollViewerLimitations();
#endif

		// remove individual corrections
		if (m_tpZoomedInTransform is not null)
		{
			m_tpZoomedInTransform.TranslateX = 0;
			m_tpZoomedInTransform.TranslateY = 0;
		}
		if (m_tpZoomedOutTransform is not null)
		{
			m_tpZoomedOutTransform.TranslateX = 0;
			m_tpZoomedOutTransform.TranslateY = 0;
		}
	}

	// handle the size changed event on the SeZo itself
	// by re-evaluating the bounds we should be at.
	private void OnSizeChanged(
		object pSender,
		SizeChangedEventArgs pArgs)
	{
		ResetViewsAndSnapToActiveView();
	}

	// helper method that will calculate the bounds that we would like to be at
	private Rect CalculateBounds()
	{
		Rect pBounds;

		double viewportWidth = 0;
		double viewportHeight = 0;
		Rect bounds = new Rect(0, 0, 0, 0);
		double correctionX = 0;
		double correctionY = 0;
		bool inZoomedInView = false;

		pBounds = bounds;

		inZoomedInView = IsZoomedInViewActive;
		if (m_tpScrollViewer is not null && m_tpZoomedInTransform is not null && m_tpZoomedOutTransform is not null)
		{
			viewportWidth = m_tpScrollViewer.ComputePixelViewportWidth(null, false);
			viewportHeight = m_tpScrollViewer.ComputePixelViewportHeight(null, false);

			if (inZoomedInView)
			{
				correctionX = m_tpZoomedInTransform.TranslateX;
				correctionY = m_tpZoomedInTransform.TranslateY;

				// this correction was applied on a surface that was scaled up
				// so will calculate appropriately
				correctionX /= _zoomMin;
				correctionY /= _zoomMin;

				// we are going to _zoomMax
				bounds.Width = (float)viewportWidth / (float)_zoomMax;
				bounds.Height = (float)viewportHeight / (float)_zoomMax;
			}
			else
			{
				correctionX = m_tpZoomedOutTransform.TranslateX;
				correctionY = m_tpZoomedOutTransform.TranslateY;

				// this correction was applied on a surface that was scaled up
				// so will calculate appropriately
				correctionX /= _zoomMin;
				correctionY /= _zoomMin;

				// we are going to _zoomMin
				bounds.Width = (float)(viewportWidth / _zoomMin);
				bounds.Height = (float)(viewportHeight / _zoomMin);
			}

			bounds.X = (float)(m_manipulatedElementOffset.X + ZOOMEDINVIEWCENTERINGCORRECTIONX(inZoomedInView, viewportWidth)) + (float)correctionX;
			bounds.Y = (float)(m_manipulatedElementOffset.Y + ZOOMEDINVIEWCENTERINGCORRECTIONY(inZoomedInView, viewportHeight)) + (float)correctionY;
		}

		pBounds = bounds;

		return pBounds;
	}

	// Called whenever the ZoomOutButton is clicked.
	private void OnZoomOutButtonClick(
		object pSender,
		RoutedEventArgs pArgs)
	{
		ToggleActiveViewWithFocusState(FocusState.Pointer);
	}

	// Helper function to add an EventHandler to the Completed event of the given VisualState.
	private void AddStoryboardCompletedHandler(
		VisualState pState,
		EventHandler<object> pHandler)
	{
		Storyboard? spStoryboard = null;

		spStoryboard = pState.Storyboard;
		if (spStoryboard is not null)
		{
			// The registration token is ignored, as in WinUI: the handler lives as long as the template's storyboard.
			spStoryboard.Completed += pHandler;
		}
	}

	// When the ZoomOutButtonVisible state's Storyboard completes, kicks off the delay-hide transition.
	private void OnZoomOutButtonVisibleStoryboardCompleted(
		object? pUnused1,
		object? pUnused2)
	{
		HideZoomOutButton(true /* bUseTransitions */);
	}

	// PointerMoved event handler.
	/// <inheritdoc />
	protected override void OnPointerMoved(
		PointerRoutedEventArgs pArgs)
	{
		ArgumentNullException.ThrowIfNull(pArgs);

		base.OnPointerMoved(pArgs);

		if (!m_isProcessingViewChange)
		{
			bool isZoomedInViewActive = false;

			isZoomedInViewActive = IsZoomedInViewActive;
			if (isZoomedInViewActive && m_isZoomOutButtonEnabled)
			{
				Pointer? spPointer = null;
				PointerDeviceType pointerDeviceType = PointerDeviceType.Mouse;

				spPointer = pArgs.Pointer;
				ArgumentNullException.ThrowIfNull(spPointer);
				pointerDeviceType = spPointer.PointerDeviceType;

				// Mouse input dominates. If we are showing panning indicators and then mouse comes into play, mouse indicators win.
				if (PointerDeviceType.Touch != pointerDeviceType)
				{
					// Even though we are taking action here, we choose not to handle the event and to let it keep routing.
					// We just use this event to detect that the ZoomOutButton needs to be re-shown (and its fade-out reset if
					// it is currently showing).
					// This is consistent with ScrollViewer::OnPointerMoved() displaying the scrolling indicators but marking the args as handled.
					ShowZoomOutButton();
				}
			}
		}
	}

	// Shows the ZoomOutButton.
	private void ShowZoomOutButton()
	{
		MUX_ASSERT(m_isZoomOutButtonEnabled);
		GoToState(true, "ZoomOutButtonVisible");
	}

	// Hides the ZoomOutButton.
	private void HideZoomOutButton(
		bool bUseTransitions)
	{
		GoToState(bUseTransitions, "ZoomOutButtonHidden");

		if (m_tpZoomOutButton is not null)
		{
			m_tpZoomOutButton.IsPointerOver = false;
		}
	}

	// Called when the element enters the tree.
	private protected override void EnterImpl(
		bool isLive
		//bool skipNameRegistration,
		//bool coercedIsEnabled,
		//bool useLayoutRounding
		)
	{
		base.EnterImpl(isLive);

		// During CUIElement::LeaveImpl we clear the skip focus subtree.
		// The code below ensures that upon entering back into scope the
		// SemanticZoom will SetSkipFocusSubtree on the correct portions.
		if (isLive)
		{
			bool zoomedInViewActive = false;
			zoomedInViewActive = IsZoomedInViewActive;

			if (m_tpZoomedInPresenterPart is not null)
			{
				m_tpZoomedInPresenterPart.SkipFocusSubtree = !zoomedInViewActive;
			}

			if (m_tpZoomedOutPresenterPart is not null)
			{
				m_tpZoomedOutPresenterPart.SkipFocusSubtree = zoomedInViewActive;
			}
		}
	}
}
