// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoom.g.cpp, SemanticZoom.g.h, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

using DirectUI;
using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

partial class SemanticZoom : IBackButtonListener
{
	// Properties.

	/// <summary>
	/// Gets or sets a value that declares whether the SemanticZoom can change display views.
	/// </summary>
	/// <value>
	/// true if views can be changed; otherwise, false. The default is true.
	/// </value>
	public bool CanChangeViews
	{
		get => (bool)GetValue(CanChangeViewsProperty);
		set => SetValue(CanChangeViewsProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Gets or sets a value that determines whether the ZoomedInView is the active view.
	/// </summary>
	/// <value>
	/// true if the ZoomedInView is the active view; otherwise, false. The default is true.
	/// </value>
	public bool IsZoomedInViewActive
	{
		get => (bool)GetValue(IsZoomedInViewActiveProperty);
		set => SetValue(IsZoomedInViewActiveProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Gets or sets a value that indicates whether the zoom out button is shown in the ZoomedInView.
	/// </summary>
	/// <value>
	/// true if the zoom out button is enabled; otherwise, false. The default is true.
	/// </value>
	public bool IsZoomOutButtonEnabled
	{
		get => (bool)GetValue(IsZoomOutButtonEnabledProperty);
		set => SetValue(IsZoomOutButtonEnabledProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Gets or sets the semantically more complete zoomed-in view of the SemanticZoom.
	/// </summary>
	/// <value>
	/// The zoomed-in view of the SemanticZoom.
	/// </value>
	public ISemanticZoomInformation? ZoomedInView
	{
		get => (ISemanticZoomInformation?)GetValue(ZoomedInViewProperty);
		set => SetValue(ZoomedInViewProperty, value);
	}

	/// <summary>
	/// Gets or sets the zoomed-out view of the SemanticZoom.
	/// </summary>
	/// <value>
	/// The zoomed-out view of the SemanticZoom.
	/// </value>
	public ISemanticZoomInformation? ZoomedOutView
	{
		get => (ISemanticZoomInformation?)GetValue(ZoomedOutViewProperty);
		set => SetValue(ZoomedOutViewProperty, value);
	}

	// Events.

	/// <summary>
	/// Occurs when a view change is complete and the view is displayed.
	/// </summary>
	public event SemanticZoomViewChangedEventHandler? ViewChangeCompleted;

	/// <summary>
	/// Occurs when a view change is requested.
	/// </summary>
	public event SemanticZoomViewChangedEventHandler? ViewChangeStarted;

	// Methods.

	bool IBackButtonListener.OnBackButtonPressed() => OnBackButtonPressedImpl();

	/// <summary>
	/// Changes from the current view to the alternate view.
	/// </summary>
	public void ToggleActiveView() => ToggleActiveViewImpl();

	// Dependency properties.

	/// <summary>
	/// Identifies the ZoomedInView dependency property.
	/// </summary>
	public static DependencyProperty ZoomedInViewProperty { get; } =
		DependencyProperty.Register(
			nameof(ZoomedInView),
			typeof(ISemanticZoomInformation),
			typeof(SemanticZoom),
			new FrameworkPropertyMetadata(default(ISemanticZoomInformation)));

	/// <summary>
	/// Identifies the ZoomedOutView dependency property.
	/// </summary>
	public static DependencyProperty ZoomedOutViewProperty { get; } =
		DependencyProperty.Register(
			nameof(ZoomedOutView),
			typeof(ISemanticZoomInformation),
			typeof(SemanticZoom),
			new FrameworkPropertyMetadata(default(ISemanticZoomInformation)));

	/// <summary>
	/// Identifies the IsZoomedInViewActive dependency property.
	/// </summary>
	public static DependencyProperty IsZoomedInViewActiveProperty { get; } =
		DependencyProperty.Register(
			nameof(IsZoomedInViewActive),
			typeof(bool),
			typeof(SemanticZoom),
			new FrameworkPropertyMetadata(BoolBoxes.True));

	/// <summary>
	/// Identifies the CanChangeViews dependency property.
	/// </summary>
	public static DependencyProperty CanChangeViewsProperty { get; } =
		DependencyProperty.Register(
			nameof(CanChangeViews),
			typeof(bool),
			typeof(SemanticZoom),
			new FrameworkPropertyMetadata(BoolBoxes.True));

	/// <summary>
	/// Identifies the IsZoomOutButtonEnabled dependency property.
	/// </summary>
	public static DependencyProperty IsZoomOutButtonEnabledProperty { get; } =
		DependencyProperty.Register(
			nameof(IsZoomOutButtonEnabled),
			typeof(bool),
			typeof(SemanticZoom),
			new FrameworkPropertyMetadata(BoolBoxes.True));
}
