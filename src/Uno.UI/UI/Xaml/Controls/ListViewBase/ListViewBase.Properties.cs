using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Uno.UI.Helpers.Boxes;
using NotImplementedException = System.NotImplementedException;

namespace Microsoft.UI.Xaml.Controls;

public partial class ListViewBase
{
	/// <summary>
	/// Gets or sets a value that indicates whether item selection changes when keyboard focus changes.
	/// </summary>
	public bool SingleSelectionFollowsFocus
	{
		get => (bool)GetValue(SingleSelectionFollowsFocusProperty);
		set => SetValue(SingleSelectionFollowsFocusProperty, value);
	}

	/// <summary>
	/// Identifies the SingleSelectionFollowsFocus dependency property.
	/// </summary>
	public static DependencyProperty SingleSelectionFollowsFocusProperty { get; } =
		DependencyProperty.Register(
			nameof(SingleSelectionFollowsFocus),
			typeof(bool),
			typeof(ListViewBase),
			new FrameworkPropertyMetadata(BoolBoxes.True));

	public bool IsMultiSelectCheckBoxEnabled
	{
		get => (bool)GetValue(IsMultiSelectCheckBoxEnabledProperty);
		set => SetValue(IsMultiSelectCheckBoxEnabledProperty, value);
	}

	public static DependencyProperty IsMultiSelectCheckBoxEnabledProperty { get; } =
		DependencyProperty.Register(
			nameof(IsMultiSelectCheckBoxEnabled), typeof(bool),
			typeof(ListViewBase),
			new FrameworkPropertyMetadata(BoolBoxes.True, (o, args) => ((ListViewBase)o).OnIsMultiSelectCheckBoxEnabledPropertyChanged(args)));

	// MUX Reference ListViewBase_Partial.cpp, lines 213-219
	private void OnIsMultiSelectCheckBoxEnabledPropertyChanged(DependencyPropertyChangedEventArgs args) =>
		UpdateItemsMultiSelectVisualState();

	// MUX Reference ListViewBase.g.cpp, ListViewBase.g.h, tag winui3/release/2.7.2, commit 1b5b1a0cc
	// ISemanticZoomInformation properties. None of them has a property changed handler.

	/// <summary>
	/// Gets or sets a value that indicates whether the ListViewBase instance is the active view in its owning SemanticZoom.
	/// </summary>
	public bool IsActiveView
	{
		get => (bool)GetValue(IsActiveViewProperty);
		set => SetValue(IsActiveViewProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Identifies the IsActiveView dependency property.
	/// </summary>
	public static DependencyProperty IsActiveViewProperty { get; } =
		DependencyProperty.Register(
			nameof(IsActiveView),
			typeof(bool),
			typeof(ListViewBase),
			new FrameworkPropertyMetadata(BoolBoxes.False));

	/// <summary>
	/// Gets or sets a value that indicates whether the ListViewBase instance is the zoomed-in view in its owning SemanticZoom.
	/// </summary>
	public bool IsZoomedInView
	{
		get => (bool)GetValue(IsZoomedInViewProperty);
		set => SetValue(IsZoomedInViewProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Identifies the IsZoomedInView dependency property.
	/// </summary>
	// The default value is TRUE (DependencyProperty.cpp, GetDefaultValue).
	public static DependencyProperty IsZoomedInViewProperty { get; } =
		DependencyProperty.Register(
			nameof(IsZoomedInView),
			typeof(bool),
			typeof(ListViewBase),
			new FrameworkPropertyMetadata(BoolBoxes.True));

	/// <summary>
	/// Gets or sets a reference to the owner SemanticZoom, if this ListViewBase instance is hosted as a view for a SemanticZoom.
	/// </summary>
	public SemanticZoom SemanticZoomOwner
	{
		get => (SemanticZoom)GetValue(SemanticZoomOwnerProperty);
		set => SetValue(SemanticZoomOwnerProperty, value);
	}

	/// <summary>
	/// Identifies the SemanticZoomOwner dependency property.
	/// </summary>
	public static DependencyProperty SemanticZoomOwnerProperty { get; } =
		DependencyProperty.Register(
			nameof(SemanticZoomOwner),
			typeof(SemanticZoom),
			typeof(ListViewBase),
			new FrameworkPropertyMetadata(null));

	// ISemanticZoomInformation methods.
#if !HAS_UNO
	// TODO Uno: Uno has no XAML telemetry and does not check thread access or strict API mode. Each generated method
	// below also calls XamlTelemetry::PublicApiCall (start/stop), IFC(CheckThread()) and IFC(DefaultStrictApiCheck(this)).
#endif

	/// <summary>
	/// Changes related aspects of presentation (such as scrolling UI or state) when the overall view for a SemanticZoom changes.
	/// </summary>
	public void CompleteViewChange() => CompleteViewChangeImpl();

	/// <summary>
	/// Completes item-wise operations related to a view change when the implementing view is the source view and the new view is a potentially different implementing view.
	/// </summary>
	/// <param name="source">The view item as represented in the source view.</param>
	/// <param name="destination">The view item as represented in the destination view.</param>
	public void CompleteViewChangeFrom(SemanticZoomLocation source, SemanticZoomLocation destination)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(destination);
		CompleteViewChangeFromImpl(source, destination);
	}

	/// <summary>
	/// Completes item-wise operations related to a view change when the implementing view is the destination view and the source view is a potentially different implementing view.
	/// </summary>
	/// <param name="source">The view item as represented in the source view.</param>
	/// <param name="destination">The view item as represented in the destination view.</param>
	public void CompleteViewChangeTo(SemanticZoomLocation source, SemanticZoomLocation destination)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(destination);
		CompleteViewChangeToImpl(source, destination);
	}

	/// <summary>
	/// Initializes the changes to related aspects of presentation (such as scrolling UI or state) when the overall view for a SemanticZoom is about to change.
	/// </summary>
	public void InitializeViewChange() => InitializeViewChangeImpl();

	/// <summary>
	/// Forces content in the view to scroll until the item specified by SemanticZoomLocation is visible. Also focuses that item if found.
	/// </summary>
	/// <param name="item">The item in the view to scroll to.</param>
	public void MakeVisible(SemanticZoomLocation item)
	{
		ArgumentNullException.ThrowIfNull(item);
		MakeVisibleImpl(item);
	}

	/// <summary>
	/// Initializes item-wise operations related to a view change when the implementing view is the source view and the pending destination view is a potentially different implementing view.
	/// </summary>
	/// <param name="source">The view item as represented in the source view.</param>
	/// <param name="destination">The view item as represented in the destination view.</param>
	public void StartViewChangeFrom(SemanticZoomLocation source, SemanticZoomLocation destination)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(destination);
		StartViewChangeFromImpl(source, destination);
	}

	/// <summary>
	/// Initializes item-wise operations related to a view change when the source view is a different view and the pending destination view is the implementing view.
	/// </summary>
	/// <param name="source">The view item as represented in the source view.</param>
	/// <param name="destination">The view item as represented in the destination view.</param>
	public void StartViewChangeTo(SemanticZoomLocation source, SemanticZoomLocation destination)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(destination);
		StartViewChangeToImpl(source, destination);
	}
}
