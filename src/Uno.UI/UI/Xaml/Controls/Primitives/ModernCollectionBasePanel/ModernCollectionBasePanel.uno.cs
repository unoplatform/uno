#nullable enable

using System.ComponentModel;

namespace Microsoft.UI.Xaml.Controls.Primitives;

public abstract partial class ModernCollectionBasePanel
{
	private void OnGroupStylePropertyChanged(object? sender, PropertyChangedEventArgs e)
		=> OnGroupStyleChanged(e.PropertyName);

	// TODO Uno: a VirtualizingStackPanel without a scroll owner derives from this panel, but only stacks the containers
	// that its ItemsControl adds (#26974). WinUI code that asks for a modern panel means one that generates them.
	internal virtual bool GeneratesContainers => true;

	internal static ModernCollectionBasePanel? AsGeneratingPanel(Panel? panel)
		=> panel is ModernCollectionBasePanel { GeneratesContainers: true } modernPanel ? modernPanel : null;
}
