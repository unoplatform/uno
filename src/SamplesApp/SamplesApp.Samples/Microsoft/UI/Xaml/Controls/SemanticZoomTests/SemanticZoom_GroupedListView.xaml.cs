#nullable enable

using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Uno.UI.Samples.Controls;

namespace UITests.Shared.Windows_UI_Xaml_Controls.SemanticZoomTests;

[Sample(
	"SemanticZoom",
	Name = "SemanticZoom_GroupedListView",
	IsManualTest = true,
	Description = "A grouped ListView as the zoomed-in view and a GridView of its groups as the zoomed-out view, as in the Microsoft Learn SemanticZoom sample. " +
		"Zoom out by tapping a group header or pressing Ctrl+minus; zoom in by tapping a group or pressing Ctrl+plus. " +
		"With IsZoomOutButtonEnabled checked, moving the mouse over the list shows the zoom-out button.")]
public sealed partial class SemanticZoom_GroupedListView : Page
{
	private string _lastViewChange = "none";

	public SemanticZoom_GroupedListView()
	{
		this.InitializeComponent();

		var source = new CollectionViewSource
		{
			IsSourceGrouped = true,
			Source = CreateGroups(),
		};
		ZoomedInListView.ItemsSource = source.View;
		ZoomedOutGridView.ItemsSource = source.View.CollectionGroups;

		// The default SemanticZoom style turns the zoom-out button off, so read the value once the style is applied.
		Loaded += (_, _) =>
		{
			ZoomOutButtonCheckBox.IsChecked = SemanticZoomControl.IsZoomOutButtonEnabled;
			UpdateStatus();
		};
	}

	private void OnToggleActiveViewClick(object sender, RoutedEventArgs e)
	{
		// ToggleActiveView throws when CanChangeViews is false.
		if (SemanticZoomControl.CanChangeViews)
		{
			SemanticZoomControl.ToggleActiveView();
		}
	}

	private void OnCanChangeViewsClick(object sender, RoutedEventArgs e)
	{
		SemanticZoomControl.CanChangeViews = CanChangeViewsCheckBox.IsChecked == true;
		UpdateStatus();
	}

	private void OnZoomOutButtonEnabledClick(object sender, RoutedEventArgs e)
	{
		SemanticZoomControl.IsZoomOutButtonEnabled = ZoomOutButtonCheckBox.IsChecked == true;
		UpdateStatus();
	}

	private void OnViewChangeStarted(object sender, SemanticZoomViewChangedEventArgs e)
	{
		_lastViewChange = $"started {Describe(e)}";
		UpdateStatus();
	}

	private void OnViewChangeCompleted(object sender, SemanticZoomViewChangedEventArgs e)
	{
		_lastViewChange = $"completed {Describe(e)}";
		UpdateStatus();
	}

	private void UpdateStatus()
		=> StatusText.Text =
			$"Active view: {(SemanticZoomControl.IsZoomedInViewActive ? "zoomed in (items)" : "zoomed out (groups)")}" +
			$" | CanChangeViews: {SemanticZoomControl.CanChangeViews}" +
			$" | IsZoomOutButtonEnabled: {SemanticZoomControl.IsZoomOutButtonEnabled}" +
			$" | Last view change: {_lastViewChange}";

	private static string Describe(SemanticZoomViewChangedEventArgs e)
		=> $"from the {(e.IsSourceZoomedInView ? "zoomed-in" : "zoomed-out")} view, source {DescribeItem(e.SourceItem?.Item)}, destination {DescribeItem(e.DestinationItem?.Item)}";

	private static string DescribeItem(object? item)
		=> item switch
		{
			null => "(none)",
			ICollectionViewGroup { Group: PlantGroup group } => $"group {group.Key}",
			PlantGroup group => $"group {group.Key}",
			_ => $"'{item}'",
		};

	private static List<PlantGroup> CreateGroups()
		=> new()
		{
			new("A", new[] { "Acacia", "Alder", "Aloe", "Aster", "Azalea" }),
			new("B", new[] { "Basil", "Begonia", "Birch", "Bluebell", "Bramble" }),
			new("C", new[] { "Cedar", "Clover", "Cosmos", "Crocus", "Cypress" }),
			new("D", new[] { "Dahlia", "Daisy", "Daphne", "Dill", "Dogwood" }),
			new("E", new[] { "Elder", "Elm", "Eucalyptus", "Euphorbia", "Evening primrose" }),
			new("F", new[] { "Fennel", "Fern", "Fir", "Flax", "Foxglove" }),
			new("G", new[] { "Gardenia", "Geranium", "Ginger", "Gorse", "Gypsophila" }),
			new("H", new[] { "Hawthorn", "Hazel", "Heather", "Hibiscus", "Holly" }),
		};

	public sealed class PlantGroup : List<string>
	{
		public PlantGroup(string key, IEnumerable<string> items)
			: base(items)
		{
			Key = key;
		}

		public string Key { get; }
	}
}
