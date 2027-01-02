#nullable enable

using Microsoft.UI.Xaml.Controls;
using SamplesApp.Windows_UI_Xaml_Controls.ListView;
using Uno.UI.Samples.Controls;

namespace Uno.UI.Samples.Content.UITests.GridView;

[Sample("GridView", Name = "GridView_Showcase", IgnoreInSnapshotTests = true, Description = "A long list of small GridView snippets, one feature each: templates, selection, grouping, ItemsWrapGrid sizing, reorder, incremental loading, virtualization, collection changes and more. Meant for side-by-side comparison with WinUI.")]
public sealed partial class GridView_Showcase : Page
{
	private readonly ListViewBaseShowcaseController _controller;

	public GridView_Showcase()
	{
		this.InitializeComponent();

		_controller = new ListViewBaseShowcaseController(this);
	}
}
