#nullable enable

using Microsoft.UI.Xaml.Data;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// The template an <see cref="ItemsControl"/> gives a container when it shows <see cref="ItemsControl.DisplayMemberPath"/>:
/// a TextBlock whose text is bound to the path of the item (WinUI's DisplayMemberTemplate).
/// </summary>
internal sealed class DisplayMemberTemplate : DataTemplate
{
	public DisplayMemberTemplate(string displayMemberPath)
		: base(null, (_, _) => CreateTextBlock(displayMemberPath))
	{
		DisplayMemberPath = displayMemberPath;
	}

	public string DisplayMemberPath { get; }

	// WinUI CContentPresenter::CreateDefaultContent and ContentPresenter::BindDefaultTextBlock.
	private static TextBlock CreateTextBlock(string displayMemberPath)
	{
		var textBlock = new TextBlock
		{
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			TextAlignment = TextAlignment.Left,
			TextWrapping = TextWrapping.NoWrap,
		};

		textBlock.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath(displayMemberPath), Mode = BindingMode.OneWay });

		return textBlock;
	}
}
