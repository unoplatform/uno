#nullable enable

using Microsoft.UI.Xaml.Controls;
using Uno.UI.Samples.Controls;

namespace SamplesApp.Windows_UI_Xaml_Controls.ListView;

[Sample("ListView", Name = "ListView_Showcase", IgnoreInSnapshotTests = true, Description = "A long list of small ListView snippets, one feature each: templates, selection, grouping, reorder, incremental loading, virtualization, collection changes and more. Meant for side-by-side comparison with WinUI.")]
public sealed partial class ListView_Showcase : Page
{
	private readonly ListViewBaseShowcaseController _controller;

	public ListView_Showcase()
	{
		this.InitializeComponent();

		_controller = new ListViewBaseShowcaseController(this);
	}
}
