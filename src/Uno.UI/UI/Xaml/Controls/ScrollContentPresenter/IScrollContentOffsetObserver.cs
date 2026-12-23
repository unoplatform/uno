#nullable enable

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Content of a scroll presenter that draws something outside itself, and moves it in the frame the presenter applies a
/// new offset to the content.
/// </summary>
internal interface IScrollContentOffsetObserver
{
	void OnScrollOffsetApplied();
}
