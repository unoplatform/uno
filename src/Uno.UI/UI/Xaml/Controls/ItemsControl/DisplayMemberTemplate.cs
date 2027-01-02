#nullable enable

using Uno.UI;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// The template an <see cref="ItemsControl"/> gives a container when it shows <see cref="ItemsControl.DisplayMemberPath"/>:
/// the presenter's default text, bound to the path of the item (WinUI's DisplayMemberTemplate).
/// </summary>
internal sealed class DisplayMemberTemplate : DataTemplate
{
	public DisplayMemberTemplate(string displayMemberPath)
		: base(null, (_, settings) => CreateText(displayMemberPath, settings))
	{
		DisplayMemberPath = displayMemberPath;
	}

	public string DisplayMemberPath { get; }

	// WinUI CDisplayMemberTemplate::LoadContent.
	private static ImplicitTextBlock CreateText(string displayMemberPath, TemplateMaterializationSettings settings)
	{
		var textBlock = ContentPresenter.CreateDefaultContent(settings.TemplatedParent, displayMemberPath);
		settings.OnMemberCreated(textBlock);

		return textBlock;
	}
}
