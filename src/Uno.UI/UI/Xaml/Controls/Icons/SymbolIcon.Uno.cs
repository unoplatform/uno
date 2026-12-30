#nullable enable

namespace Microsoft.UI.Xaml.Controls;

partial class SymbolIcon
{
	private protected override void OnForegroundChanged()
	{
		if (GetChildElementNoRef() is TextBlock textBlock)
		{
			textBlock.Foreground = Foreground;
		}
	}
}
