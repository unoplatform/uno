#nullable enable

namespace Microsoft.UI.Xaml.Documents.TextFormatting;

/// <summary>
/// The rules that decide how a <see cref="Controls.TextBlock"/> lays out and reports its text, measured on WinUI, in one
/// place for the engine and the element to share.
/// </summary>
internal static class TextRules
{
	/// <summary>
	/// Whether the line the available height cuts through is kept: laid out, drawn and clipped by the element. Without
	/// trimming the layout ends after that line (a line is kept while its top is within the height); with trimming it
	/// ends after the last whole line. MUX Reference ParagraphNode.cpp, ParagraphNode::MeasureCore.
	/// </summary>
	internal static bool KeepsCutLine(TextTrimming trimming) => trimming == TextTrimming.None;
}
