using System;
using System.Linq;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Samples.Controls;

namespace UITests.Windows_UI_Xaml_Controls.AutoSuggestBoxTests;

[Sample("AutoSuggestBox", IsManualTest = true,
	Description = "Open the suggestion list, then scroll the page: the list should move with the box.")]
public sealed partial class AutoSuggestBox_InScrollViewer : Page
{
	private static readonly string[] _fruits =
	{
		"Apple", "Apricot", "Avocado", "Banana", "Blackberry", "Blueberry", "Cherry", "Coconut",
		"Grape", "Grapefruit", "Guava", "Kiwi", "Lemon", "Lime", "Mango", "Melon", "Orange",
		"Papaya", "Peach", "Pear", "Pineapple", "Plum", "Raspberry", "Strawberry", "Watermelon",
	};

	public AutoSuggestBox_InScrollViewer()
	{
		this.InitializeComponent();
	}

	private void OnTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
	{
		if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
		{
			sender.ItemsSource = _fruits
				.Where(f => f.Contains(sender.Text, StringComparison.OrdinalIgnoreCase))
				.ToArray();
		}
	}
}
