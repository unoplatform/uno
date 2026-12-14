// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference microsoft.ui.xaml.controls.controls.idl, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Communicates the info needed for a view to serve as one of the two possible views (ZoomedOutView or ZoomedInView) of a <see cref="SemanticZoom"/>.
/// </summary>
public partial interface ISemanticZoomInformation
{
	/// <summary>
	/// Gets or sets the <see cref="SemanticZoom"/> owner that hosts the implementing view.
	/// </summary>
	SemanticZoom? SemanticZoomOwner { get; set; }

	/// <summary>
	/// Gets or sets a value that indicates whether the implementing view is the active view.
	/// </summary>
	bool IsActiveView { get; set; }

	/// <summary>
	/// Gets or sets a value that indicates whether the implementing view is the semantically more complete zoomed-in view.
	/// </summary>
	bool IsZoomedInView { get; set; }

	/// <summary>
	/// Initializes the changes to related aspects of presentation (such as scrolling UI or state) when the overall view for a <see cref="SemanticZoom"/> is about to change.
	/// </summary>
	void InitializeViewChange();

	/// <summary>
	/// Changes related aspects of presentation (such as scrolling UI or state) when the overall view for a <see cref="SemanticZoom"/> changes.
	/// </summary>
	void CompleteViewChange();

	/// <summary>
	/// Forces content in the view to scroll until the item specified by <see cref="SemanticZoomLocation"/> is visible. Also focuses that item if found.
	/// </summary>
	/// <param name="item">The item in the view to scroll to.</param>
	void MakeVisible(SemanticZoomLocation item);

	/// <summary>
	/// Initializes item-wise operations related to a view change when the implementing view is the source view and the pending destination view is a potentially different implementing view.
	/// </summary>
	/// <param name="source">The view item as represented in the source view.</param>
	/// <param name="destination">The view item as represented in the destination view.</param>
	void StartViewChangeFrom(SemanticZoomLocation source, SemanticZoomLocation destination);

	/// <summary>
	/// Initializes item-wise operations related to a view change when the source view is a different view and the pending destination view is the implementing view.
	/// </summary>
	/// <param name="source">The view item as represented in the source view.</param>
	/// <param name="destination">The view item as represented in the destination view.</param>
	void StartViewChangeTo(SemanticZoomLocation source, SemanticZoomLocation destination);

	/// <summary>
	/// Completes item-wise operations related to a view change when the implementing view is the source view and the new view is a potentially different implementing view.
	/// </summary>
	/// <param name="source">The view item as represented in the source view.</param>
	/// <param name="destination">The view item as represented in the destination view.</param>
	void CompleteViewChangeFrom(SemanticZoomLocation source, SemanticZoomLocation destination);

	/// <summary>
	/// Completes item-wise operations related to a view change when the implementing view is the destination view and the source view is a potentially different implementing view.
	/// </summary>
	/// <param name="source">The view item as represented in the source view.</param>
	/// <param name="destination">The view item as represented in the destination view.</param>
	void CompleteViewChangeTo(SemanticZoomLocation source, SemanticZoomLocation destination);
}
