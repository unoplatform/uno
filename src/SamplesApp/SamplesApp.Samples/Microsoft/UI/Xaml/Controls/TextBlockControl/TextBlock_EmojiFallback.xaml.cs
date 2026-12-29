using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Samples.Controls;

namespace UITests.Windows_UI_Xaml_Controls.TextBlockControl;

[Sample("TextBlock", IsManualTest = true, Description = "Colour emoji and text-presentation symbols in a TextBlock, a Button, a MenuFlyoutItem and a TextBox, left to right and right to left.")]
public sealed partial class TextBlock_EmojiFallback : Page
{
	private static readonly (string Label, string Text)[] _emoji =
	[
		("thumbs up, eyes, pizza, grinning", "\U0001F44D \U0001F440 \U0001F355 \U0001F600"),
		("heart, pencil + FE0F", "\u2764\uFE0F \u270F\uFE0F"),
		("wastebasket + FE0F", "\U0001F5D1\uFE0F"),
		("skin tone", "\U0001F44D\U0001F3FD"),
		("ZWJ family", "\U0001F468\u200D\U0001F469\u200D\U0001F467"),
		("flag", "\U0001F1E8\U0001F1E6"),
		("keycap", "1\uFE0F\u20E3"),
		("grinning + FE0E, which no text font has", "\U0001F600\uFE0E"),
		("labels", "\U0001F44D 3 \U0001F440 Eyes \u270F\uFE0F Edit \U0001F5D1\uFE0F Delete"),
		("Latin", "abc \U0001F600 def"),
		("Hebrew", "\u05E9\u05DC\u05D5\u05DD \U0001F600 \u05E2\u05D5\u05DC\u05DD"),
		("Arabic", "\u0645\u0631\u062D\u0628\u0627 \U0001F600 \u0639\u0627\u0644\u0645"),
	];

	private static readonly (string Label, string Text)[] _text =
	[
		("heart, pencil, warning, play", "\u2764 \u270F \u26A0 \u25B6"),
		("wastebasket", "\U0001F5D1"),
		("arrowhead, triangles, notes", "\u27A4 \u25B2 \u25BC \u266B"),
		("heart, hot beverage, Aries + FE0E", "\u2764\uFE0E \u2615\uFE0E \u2648\uFE0E"),
	];

	public TextBlock_EmojiFallback()
	{
		this.InitializeComponent();

		AddHeader("Emoji");
		foreach (var (label, text) in _emoji)
		{
			AddRow(label, text, FlowDirection.LeftToRight);
		}

		AddHeader("Emoji, right to left");
		foreach (var (label, text) in _emoji.Skip(9))
		{
			AddRow(label, text, FlowDirection.RightToLeft);
		}

		AddHeader("Text presentation");
		foreach (var (label, text) in _text)
		{
			AddRow(label, text, FlowDirection.LeftToRight);
		}
	}

	private void AddHeader(string text)
	{
		var header = new TextBlock { Text = text, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) };
		Add(header, 0);
		Grid.SetColumnSpan(header, 5);
	}

	private void AddRow(string label, string text, FlowDirection direction)
	{
		Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, 0);
		Add(new TextBlock { Text = text, FontSize = 24, FlowDirection = direction }, 1);
		Add(new Button { Content = text, FlowDirection = direction }, 2);
		Add(new Button { Content = "Flyout", Flyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = text, FlowDirection = direction } } } }, 3);
		Add(new Microsoft.UI.Xaml.Controls.TextBox { Text = text, FlowDirection = direction, MinWidth = 160 }, 4);
	}

	private void Add(FrameworkElement element, int column)
	{
		if (column == 0)
		{
			Rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		}

		Grid.SetRow(element, Rows.RowDefinitions.Count - 1);
		Grid.SetColumn(element, column);
		Rows.Children.Add(element);
	}
}
