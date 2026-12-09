#nullable enable

namespace Microsoft.UI.Xaml.Documents;

/// <summary>
/// Which text decides the edge that <see cref="TextAlignment.DetectFromContent"/> aligns to: its first strong character,
/// skipping digits and neutral characters. Measured on WinUI for each control, except a TextBlock's Text (see
/// <see cref="WholeText"/>), which Uno reads differently on purpose.
/// </summary>
internal enum ContentAlignmentRule : byte
{
	/// <summary>
	/// The whole text, across line breaks, up to the first U+001C to U+001E; without a strong character, the flow direction's
	/// start. A TextBlock, from its Text or its inlines, LineBreak included. WinUI reads inlines this way
	/// (TextStore::DetermineParagraphTextReadingOrder) but only the first paragraph of Text; Uno intentionally reads Text
	/// whole too, so Text and the same inlines align alike (microsoft/microsoft-ui-xaml#13074).
	/// </summary>
	WholeText,

	/// <summary>
	/// The whole text, across line breaks; without a strong character, the left edge. A TextBox whose text had no
	/// right-to-left letter before: RichEdit keeps a paragraph's direction while it has no strong character, and starts
	/// left to right (measured with an English keyboard layout).
	/// </summary>
	TextBox,

	/// <summary>As <see cref="TextBox"/>, for a TextBox whose text last read right to left: without a strong character, the right edge.</summary>
	TextBoxRightToLeft,

	/// <summary>
	/// The direction of the run the text starts with, as before, for RichEditBox and PasswordBox. WinUI's RichEditBox
	/// aligns such text to the left whatever it holds, and WinUI's PasswordBox has no TextAlignment and keeps its masked
	/// text at the flow direction's start, which this gives.
	/// </summary>
	FirstRun,
}
