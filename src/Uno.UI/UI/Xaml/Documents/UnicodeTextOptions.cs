#nullable enable

using System;

namespace Microsoft.UI.Xaml.Documents;

/// <summary>
/// Optional inputs to a <see cref="UnicodeText"/> layout. The default value changes nothing, so callers that don't set
/// it lay out exactly as before.
/// </summary>
internal readonly record struct UnicodeTextOptions
{
	/// <summary>
	/// The index where the visible layout resumes, for text that a previous layout of the same paragraph broke at its
	/// own width. 0 lays out from the start.
	/// </summary>
	/// <remarks>
	/// The bidi resolution and the shaping still cover the whole text, so the resumed lines keep the paragraph's level
	/// and the joining across the break. The text before the index is laid out on lines that never wrap and end at the
	/// index; <see cref="UnicodeText.FirstResumedLine"/> is the first line after them. An index inside a
	/// cluster moves back to the cluster's start: a line start of the previous layout can be inside one when a fallback
	/// font arrived since. The lines before the index are never trimmed, and the line count and height limits (maxLines,
	/// the available height) and the calculated size count them too, so a resumed layout passes 0 and infinity for those,
	/// reads the metrics of the lines from <see cref="UnicodeText.FirstResumedLine"/> on, and leaves paging to its caller.
	/// </remarks>
	public int ResumeIndex { get; init; }

	/// <summary>
	/// The width a line must fit for trimming, when it differs from the width the text wraps at. Null trims at the
	/// available width.
	/// </summary>
	public float? TrimmingWidth { get; init; }

	/// <summary>
	/// The index of a line that gets an ellipsis even if it fits, as the last line before text that won't be shown,
	/// with the trimming set on the layout. The lines after it are dropped. It must not be before
	/// <see cref="UnicodeText.FirstResumedLine"/>; the constructor throws otherwise. A line of a single cluster keeps
	/// that cluster and gets no ellipsis, as with maxLines.
	/// </summary>
	public int? ForcedEllipsisLine { get; init; }

	/// <summary>
	/// The direction of the paragraph, whatever its content. Null detects it from the first strong character of each
	/// paragraph, falling back to the flow direction, as before.
	/// </summary>
	public FlowDirection? ParagraphDirection { get; init; }

	/// <summary>
	/// Measures an <see cref="InlineUIContainer"/> found among the inlines. When set, each container takes one U+FFFC
	/// character of the layout's text, sized by the result (null for an empty placeholder); a container before
	/// <see cref="ResumeIndex"/> gets an empty placeholder without being measured. When null, containers take no
	/// character, as before.
	/// </summary>
	public Func<InlineUIContainer, InlineObjectInfo?>? InlineContainers { get; init; }

	/// <summary>
	/// The base direction of the text this layout is a part of (the direction of that text's first paragraph), in place of
	/// the one detected from this layout's own text. Null detects it.
	/// </summary>
	public bool? BaseRightToLeft { get; init; }

	/// <summary>
	/// Whether each paragraph takes its base direction from the direction of its runs (all the runs of a paragraph share
	/// one), as a RichEditBox paragraph does from its right-to-left flag, rather than detecting it from its text and
	/// embedding the runs whose direction differs from the element's.
	/// </summary>
	public bool ParagraphDirectionFromRuns { get; init; }

	/// <summary>
	/// Spaces the characters as WinUI's TextBlock and RichTextBlock do: not after the last character before a hard line
	/// break or the end of the text, with each gap on the side its character advances to. False spaces every character
	/// alike, as the editors do.
	/// </summary>
	public bool SpaceAsTextBlock { get; init; }

	/// <summary>
	/// Detects one direction for the whole text, from its first strong character before any U+001C-U+001E, where each hard
	/// line break would otherwise start a paragraph that detects its own. Ignored when <see cref="ParagraphDirection"/> is set.
	/// </summary>
	public bool DetectDirectionOnce { get; init; }
}
