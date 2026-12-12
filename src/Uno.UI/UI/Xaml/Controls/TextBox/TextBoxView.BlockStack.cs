#nullable enable

using System;
using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.Disposables;
using Windows.Foundation;
using Windows.UI.Text;

namespace Microsoft.UI.Xaml.Controls
{
	partial class TextBoxView
	{
		private static bool _blockStackDisabledForTesting;

		/// <summary>Lays every multi-line text box out as one whole text, as before the block stack, until disposed.</summary>
		internal static IDisposable DisableBlockStackForTesting()
		{
			var previous = _blockStackDisabledForTesting;
			_blockStackDisabledForTesting = true;
			return Disposable.Create(() => _blockStackDisabledForTesting = previous);
		}

		// A multi-line TextBox lays its text out per block, from its first line break: a one-line field keeps the whole
		// layout, so it costs what it did. A PasswordBox never takes the stack (nor a RichEditBox, which has its own layout).
		private void UpdateBlockStack(string text)
		{
			var engage = !_blockStackDisabledForTesting
				&& !IsPasswordBox
				&& Core is { AcceptsReturn: true }
				&& text.AsSpan().IndexOfAny('\r', '\n') >= 0;
			if (engage)
			{
				if (DisplayBlock.CustomTextLayout is not TextBoxBlockFeed)
				{
					DisplayBlock.CustomTextLayout = new TextBoxBlockFeed(DisplayBlock);
				}
			}
			else if (DisplayBlock.CustomTextLayout is TextBoxBlockFeed)
			{
				DisplayBlock.CustomTextLayout = null;
			}
		}
	}

	/// <summary>
	/// A text box's feed of its <see cref="BlockStack"/>: the display block's string, the edit found by comparing it with the
	/// previous one, and one private <see cref="Run"/> per block layout.
	/// </summary>
	/// <remarks>
	/// The feed contract (<see cref="IBlockFeed"/>) holds by construction: <see cref="Create"/> reports the edit and lays
	/// out in one call, so the stack only ever reads the string it was told about.
	/// </remarks>
	internal sealed class TextBoxBlockFeed : ICustomTextLayout, IBlockFeed
	{
		// Every input of a block's layout other than its text and the values the stack decides (block 0's alignment and base
		// direction, the last block's role): the run's properties (copied from the display block), the constructor's
		// arguments, the spell-checking service, the font generation, and the ambient inputs a Run and UnicodeText read from
		// statics: the system text scale, the text-scale opt-out, and the UI language (the ICU line-break locale).
		internal readonly record struct Key(
			double Width,
			FontFamily? FontFamily,
			double FontSize,
			FontWeight FontWeight,
			FontStyle FontStyle,
			FontStretch FontStretch,
			int CharacterSpacing,
			TextDecorations TextDecorations,
			bool IsTextScaleFactorEnabled,
			FontDetails DefaultFontDetails,
			float DefaultFontSize,
			float DefaultFontScaleX,
			double LineHeight,
			LineStackingStrategy LineStackingStrategy,
			TextLineBounds TextLineBounds,
			FlowDirection FlowDirection,
			TextReadingOrder TextReadingOrder,
			TextAlignment? TextAlignment,
			TextWrapping TextWrapping,
			bool IsSpellCheckEnabled,
			object? SpellCheckingService,
			float DefaultTabStop,
			Brush? Foreground,
			bool AlignmentIncludesTrailingWhitespace,
			bool IgnoreTrailingCharacterSpacing,
			int FontGeneration,
			double TextScale,
			bool IgnoreTextScaleFactor,
			string UICulture);

		private readonly TextBlock _block;
		// The stack sets the run's direction to the box's own, which is not an app-set direction to mark.
		private readonly Run _run = new() { OwnerSetsFlowDirection = true };
		private readonly Inline[] _runs;
		private readonly UnicodeText.ShapingCache _shapingCache = new();
		private readonly BlockStack _stack;
		private string? _text;
		private Key? _lastKey;
		private FontDetails? _defaultFontDetails;
		private Brush? _defaultForeground;

		internal TextBoxBlockFeed(TextBlock block)
		{
			_block = block;
			_runs = new Inline[] { _run };
			_stack = new BlockStack(this);
		}

		internal BlockStack Stack => _stack;

		public IParsedText Create(Size availableSize, Inline[] inlines, FontDetails defaultFontDetails, UnicodeText.IFontCacheUpdateListener fontListener, Brush? defaultForeground, TextAlignment? textAlignment, out Size size)
		{
			var block = _block;
			var text = block.Text ?? "";
			if (_text is null)
			{
				_stack.Reset(text.Length);
			}
			else if (!ReferenceEquals(text, _text))
			{
				var (start, oldEnd, newEnd) = FindEdit(_text, text);
				if (oldEnd > start || newEnd > start)
				{
					_stack.Replace(start, oldEnd, newEnd);
				}
			}

			_text = text;
			var key = new Key(
				availableSize.Width,
				block.FontFamily,
				block.FontSize,
				block.FontWeight,
				block.FontStyle,
				block.FontStretch,
				block.CharacterSpacing,
				block.TextDecorations,
				block.IsTextScaleFactorEnabled,
				defaultFontDetails,
				defaultFontDetails.FontSize,
				defaultFontDetails.FontScaleX,
				block.LineHeight,
				block.LineStackingStrategy,
				block.TextLineBounds,
				block.FlowDirection,
				block.TextReadingOrder,
				textAlignment,
				block.TextWrapping,
				block.IsSpellCheckEnabled,
				UnicodeText.CurrentSpellCheckingService,
				block.DefaultTabStop,
				defaultForeground,
				block.AlignmentIncludesTrailingWhitespace,
				block.IgnoreTrailingCharacterSpacing,
				_stack.FontGeneration,
				Uno.UI.Xaml.Core.CoreServices.Instance.FontScale,
				Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor,
				CultureInfo.CurrentUICulture.Name);
			if (_lastKey != key)
			{
				// The private run sits in no TextBlock.Inlines, so a text-scale change never reaches its cached font.
				_run.InvalidateTextScaleFontInfo();
				_lastKey = key;
			}

			_defaultFontDetails = defaultFontDetails;
			_defaultForeground = defaultForeground;
			return _stack.Layout(availableSize.Width, key, textAlignment, fontListener, out size);
		}

		/// <summary>
		/// The edit between two strings: their common prefix (vectorized), and their common suffix, compared backwards in
		/// 256-character chunks (vectorized), then character by character. Scattered edits give one range from the first
		/// change to the last.
		/// </summary>
		internal static (int start, int oldEnd, int newEnd) FindEdit(string oldText, string newText)
		{
			var prefix = oldText.AsSpan().CommonPrefixLength(newText);
			var maxSuffix = Math.Min(oldText.Length, newText.Length) - prefix;
			var suffix = 0;
			const int Chunk = 256;
			while (suffix + Chunk <= maxSuffix
				&& oldText.AsSpan(oldText.Length - suffix - Chunk, Chunk).SequenceEqual(newText.AsSpan(newText.Length - suffix - Chunk, Chunk)))
			{
				suffix += Chunk;
			}

			while (suffix < maxSuffix && oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix])
			{
				suffix++;
			}

			return (prefix, oldText.Length - suffix, newText.Length - suffix);
		}

		// A paragraph ends after "\r\n", "\r" or "\n", the line breaks a TextBox has.
		public int NextParagraphEnd(int index)
		{
			var text = _text ?? "";
			if (index >= text.Length)
			{
				return text.Length;
			}

			var from = Math.Max(0, index);
			var found = text.AsSpan(from).IndexOfAny('\r', '\n');
			if (found < 0)
			{
				return text.Length;
			}

			var at = from + found;
			return text[at] == '\r' && at + 1 < text.Length && text[at + 1] == '\n' ? at + 2 : at + 1;
		}

		public IParsedText LayOutBlock(int start, int length, in BlockLayoutRequest request, out Size size)
		{
			var block = _block;
			var text = _text ?? "";
			_run.Text = start == 0 && length == text.Length ? text : text.Substring(start, length);
			_run.FontFamily = block.FontFamily;
			_run.FontSize = block.FontSize;
			_run.FontWeight = block.FontWeight;
			_run.FontStyle = block.FontStyle;
			_run.FontStretch = block.FontStretch;
			_run.CharacterSpacing = block.CharacterSpacing;
			_run.TextDecorations = block.TextDecorations;
			_run.FlowDirection = block.FlowDirection;
			_run.IsTextScaleFactorEnabled = block.IsTextScaleFactorEnabled;
			_run.Foreground = _defaultForeground;
			return new UnicodeText(
				new Size(request.Width, double.PositiveInfinity),
				_runs,
				_defaultFontDetails!,
				maxLines: 0,
				(float)block.LineHeight,
				block.LineStackingStrategy,
				block.TextLineBounds,
				block.FlowDirection,
				request.Alignment,
				block.TextWrapping,
				TextTrimming.None,
				block.IsSpellCheckEnabled,
				request.FontListener,
				includeTrailingWhitespaceInMeasurement: true,
				block.DefaultTabStop,
				endingParagraphLayout: null,
				endingParagraphAlignment: null,
				_defaultForeground,
				block.AlignmentIncludesTrailingWhitespace,
				block.IgnoreTrailingCharacterSpacing,
				out size,
				_shapingCache,
				suppressEndingNewLineLine: !request.IsLast,
				includeLineGap: false,
				options: new UnicodeTextOptions
				{
					BaseRightToLeft = request.BaseRightToLeft,
					// As the display block's whole-text layout does: every paragraph takes the box's direction, whatever its text.
					ParagraphDirection = block.TextReadingOrder is TextReadingOrder.DetectFromContent ? null : block.FlowDirection,
				});
		}
	}
}
