using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Samples.Controls;

namespace UITests.Windows_UI_Xaml_Controls.TextBox;

[Sample("TextBox", IsManualTest = true, Description = "Replaces the items of an ItemsRepeater whose rows are TextBoxes with a bound Text. The recycled rows must show their placeholder, and no binding error may be logged.")]
public sealed partial class TextBox_In_ItemsRepeater : Page
{
	private readonly ObservableCollection<string> _rows = new();
	private int _textChangedCount;

	public TextBox_In_ItemsRepeater()
	{
		this.InitializeComponent();

		Rows.ItemsSource = _rows;
		ReplaceRows("Row 1", "Row 2", "Row 3");
	}

	private void OnReplaceWithEmptyRows(object sender, RoutedEventArgs e) => ReplaceRows("", "", "");

	private void OnReplaceWithFilledRows(object sender, RoutedEventArgs e) => ReplaceRows("Row 1", "Row 2", "Row 3");

	private void ReplaceRows(params string[] rows)
	{
		_textChangedCount = 0;
		TextChangedStatus.Text = "TextChanged raised: 0";

		while (_rows.Count > 0)
		{
			_rows.RemoveAt(_rows.Count - 1);
		}

		foreach (var row in rows)
		{
			_rows.Add(row);
		}
	}

	private void OnRowTextChanged(object sender, TextChangedEventArgs e)
		=> TextChangedStatus.Text = $"TextChanged raised: {++_textChangedCount}";
}
