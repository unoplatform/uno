using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Samples.Controls;

namespace UITests.Windows_UI_Xaml_Controls.ItemsControl;

[Sample("ItemsControl", Description = "The containers of panels that don't virtualize: each group has a header, and the WrapGrid shows three items per row.")]
public sealed partial class ItemsControl_Generator : Page
{
	public ItemsControl_Generator()
	{
		this.InitializeComponent();

		Groups.Source = new List<ItemsControl_GeneratorGroup>
		{
			new("Fruit", "Apple", "Pear"),
			new("Vegetables", "Carrot", "Leek"),
		};
		GroupedItems.ItemsSource = Groups.View;
		WrappedItems.ItemsSource = Enumerable.Range(1, 8).Select(i => $"Item {i}").ToList();
	}
}

public sealed class ItemsControl_GeneratorGroup : List<string>
{
	public ItemsControl_GeneratorGroup(string key, params string[] items) : base(items) => Key = key;

	public string Key { get; }
}
