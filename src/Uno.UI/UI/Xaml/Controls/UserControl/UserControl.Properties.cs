#nullable enable

using Uno.UI.Xaml;

namespace Microsoft.UI.Xaml.Controls;

partial class UserControl
{
	// Content is hosted as a real visual child, so DataContext flows through the visual tree.
	// Don't propagate it again as a property (ValueDoesNotInheritDataContext avoids double-propagation).
	[GeneratedDependencyProperty(ChangedCallback = true, CoerceCallback = true, Options = FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext | FrameworkPropertyMetadataOptions.CoerceOnlyWhenChanged)]
	public partial UIElement Content { get; set; }

	private static UIElement? GetContentDefaultValue() => null;

	private object CoerceContent(object baseValue, DependencyPropertyValuePrecedences precedence)
		=> CoerceContentElement(this, baseValue, precedence);
}
