namespace Microsoft.UI.Xaml.Controls
{
	partial class RichTextBlock
	{
		// CRichTextBlock::HitTestLocalInternal hits the whole inner bounds, whatever the content.
		internal override bool IsViewHit() => true;
	}
}
