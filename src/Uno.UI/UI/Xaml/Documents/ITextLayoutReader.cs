#nullable enable

using System.Collections.Generic;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Documents;

/// <summary>
/// What readers of a text box's layout ask beyond <see cref="IParsedText"/>: implemented by a <see cref="UnicodeText"/> and
/// by a view of a <see cref="BlockStack"/>, so no reader depends on which one lays the text out.
/// </summary>
internal interface ITextLayoutReader
{
	/// <summary>The alignment the layout resolved (from the content, when it was asked to detect it).</summary>
	TextAlignment TextAlignment { get; }

	/// <summary>The size the layout was given.</summary>
	Size AvailableSize { get; }

	(int correctionStart, int correctionEnd)? GetCorrectionAtIndex(int textIndex);

	(int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(int correctionStart, int correctionEnd);

	IReadOnlyList<RichEditSpellingAnnotationInfo> GetSpellingAnnotations();
}
