#nullable enable

using Uno.UI.Xaml;

namespace Microsoft.UI.Xaml.Controls;

partial class ListBox
{
	/// <summary>
	/// Gets or sets the selection behavior for the ListBox control.
	/// </summary>
	[GeneratedDependencyProperty(DefaultValue = SelectionMode.Single, ChangedCallback = true)]
	public partial SelectionMode SelectionMode { get; set; }

	/// <summary>
	/// Gets or sets a value that indicates whether item selection changes when keyboard focus changes.
	/// </summary>
	[GeneratedDependencyProperty(DefaultValue = true)]
	public partial bool SingleSelectionFollowsFocus { get; set; }
}
