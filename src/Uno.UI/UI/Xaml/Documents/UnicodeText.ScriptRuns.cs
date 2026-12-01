#nullable enable
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Documents.TextFormatting;

namespace Microsoft.UI.Xaml.Documents;

internal readonly partial struct UnicodeText
{
	/// <summary>
	/// The indices where the constructor starts a new shaping run in a single run of text, for tests.
	/// </summary>
	internal static List<int> GetShapingRunStarts(string text)
	{
		var starts = new List<int>();
		var scriptRuns = new ScriptRunTracker();
		for (int i = 0, length; i < text.Length; i += length)
		{
			var codepoint = ReadCodepoint(text, i, out length);
			var script = ICU.GetMethod<ICU.uscript_getScript>()(codepoint, out var errorCode);
			ICU.CheckErrorCode<ICU.uscript_getScript>(errorCode);
			if (scriptRuns.StartsRun(codepoint, script))
			{
				starts.Add(i);
			}
		}

		return starts;
	}

	/// <summary>
	/// Whether a combining mark, joiner or variation selector the element's font has stays in the fallback font its base
	/// is drawn in: a font change splits the shaping run, so the mark would lose its base, a ZWJ its emoji sequence.
	/// </summary>
	private static bool StaysInBaseFont(int script, int codepoint, FontDetails currentFont, FontDetails elementFont)
		=> script is UScriptInherited
			&& currentFont != elementFont
			&& currentFont.FontHandle.ContainsGlyph(codepoint);

	/// <summary>
	/// Splits text into script runs as UAX #24 describes: a Common or Inherited character (a combining mark, ZWJ,
	/// a space, punctuation, a digit shared by several scripts) belongs to the run around it instead of starting one,
	/// and a closing bracket goes back to its opening bracket's script.
	/// </summary>
	/// <remarks>
	/// A new run must only start where a real script changes: HarfBuzz shapes each run on its own, so a mark split from
	/// its base loses its anchoring, and an Arabic letter followed by a haraka, a tatweel or a ZWJ stops joining.
	/// Two more cuts keep runs short enough for the font's glyph run cache (GlyphRunCache keeps runs of up to 32
	/// characters): at the first space after a word, and before the first letter after CJK clause punctuation. Nothing
	/// joins or attaches across either; the first cut loses the kerning pair between a word's last letter and the space.
	/// </remarks>
	internal struct ScriptRunTracker
	{
		// ICU's uscript_run uses the same depth.
		private const int MaxBracketDepth = 32;

		private const byte AfterSpace = 1;
		private const byte AfterClauseEnd = 2;

		private int _script;
		private byte _cut;
		private int _bracketCount;
		private BracketStack _brackets;

		/// <summary>
		/// Returns whether a new shaping run starts at this character. <paramref name="script"/> is the character's ICU script.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool StartsRun(int codepoint, int script)
		{
			if (script == _script && _cut == 0 && script is not UScriptCommon)
			{
				return false;
			}

			return StartsRunSlow(codepoint, script);
		}

		private bool StartsRunSlow(int codepoint, int script)
		{
			if (script is UScriptInherited)
			{
				return false;
			}

			if (script is UScriptCommon)
			{
				return OnCommon(codepoint);
			}

			var cut = _cut;
			_cut = 0;

			if (_script is UScriptCommon)
			{
				// Leading Common characters take the script of the first real script that follows them.
				_script = script;
				for (var i = 0; i < _bracketCount; i++)
				{
					if (_brackets[i].script is UScriptCommon)
					{
						_brackets[i].script = script;
					}
				}

				return false;
			}

			if (script != _script)
			{
				_script = script;
				return true;
			}

			return cut == AfterClauseEnd;
		}

		private bool OnCommon(int codepoint)
		{
			if (codepoint == ' ')
			{
				// Cut for the glyph run cache: words shape apart, and the spaces between them go with the next word, so a
				// font's kerning between a space and the next word still applies.
				var cut = _cut != AfterSpace && _script is not UScriptCommon;
				_cut = AfterSpace;
				return cut;
			}

			if (IsClauseEnd(codepoint))
			{
				// Cut for the glyph run cache in CJK text, which has no spaces: the next clause starts a run.
				_cut = AfterClauseEnd;
				return false;
			}

			if (_cut == AfterSpace)
			{
				_cut = 0;
			}

			var opener = GetPairedOpeningBracket(codepoint, out var isOpening);
			if (opener < 0)
			{
				return false;
			}

			if (isOpening)
			{
				if (_bracketCount < MaxBracketDepth)
				{
					_brackets[_bracketCount++] = (opener, _script);
				}

				return false;
			}

			for (var i = _bracketCount - 1; i >= 0; i--)
			{
				if (_brackets[i].opener == opener)
				{
					var script = _brackets[i].script;
					_bracketCount = i;
					if (script is not UScriptCommon && script != _script)
					{
						_script = script;
						_cut = 0;
						return true;
					}

					return false;
				}
			}

			return false;
		}

		// The ideographic comma and full stop, and the fullwidth comma, full stop, colon, semicolon, exclamation and
		// question marks.
		private static bool IsClauseEnd(int codepoint)
			=> codepoint is 0x3001 or 0x3002 or 0xFF0C or 0xFF0E or 0xFF1A or 0xFF1B or 0xFF01 or 0xFF1F;

		/// <summary>
		/// The opening bracket of a Bidi_Paired_Bracket pair (BidiBrackets.txt), or -1 when <paramref name="codepoint"/>
		/// isn't a paired bracket. U+2329 and U+232A pair as their canonical equivalents U+3008 and U+3009 do.
		/// </summary>
		internal static int GetPairedOpeningBracket(int codepoint, out bool isOpening)
		{
			isOpening = false;
			switch (codepoint)
			{
				case '(':
				case '[':
				case '{':
				case 0x169B:
				case 0x298D:
				case 0x298F:
				case 0xFF08:
				case 0xFF3B:
				case 0xFF5B:
					isOpening = true;
					return codepoint;
				case 0x2329:
					isOpening = true;
					return 0x3008;
				case ')':
					return '(';
				case ']':
					return '[';
				case '}':
					return '{';
				case 0x169C:
					return 0x169B;
				case 0x232A:
					return 0x3008;
				case 0x298E:
					return 0x298F;
				case 0x2990:
					return 0x298D;
				case 0xFF09:
					return 0xFF08;
				case 0xFF3D:
					return 0xFF3B;
				case 0xFF5D:
					return 0xFF5B;
			}

			if (codepoint < 0x0F3A)
			{
				return -1;
			}

			// The remaining pairs come in blocks where each opening bracket is followed by its closing one.
			if (codepoint is (>= 0x0F3A and <= 0x0F3D)
				or (>= 0x2045 and <= 0x2046)
				or (>= 0x207D and <= 0x207E)
				or (>= 0x208D and <= 0x208E)
				or (>= 0x2308 and <= 0x230B)
				or (>= 0x2768 and <= 0x2775)
				or (>= 0x27C5 and <= 0x27C6)
				or (>= 0x27E6 and <= 0x27EF)
				or (>= 0x2983 and <= 0x298C)
				or (>= 0x2991 and <= 0x2998)
				or (>= 0x29D8 and <= 0x29DB)
				or (>= 0x29FC and <= 0x29FD)
				or (>= 0x2E22 and <= 0x2E29)
				or (>= 0x2E55 and <= 0x2E5C)
				or (>= 0x3008 and <= 0x3011)
				or (>= 0x3014 and <= 0x301B)
				or (>= 0xFE59 and <= 0xFE5E)
				or (>= 0xFF5F and <= 0xFF60)
				or (>= 0xFF62 and <= 0xFF63))
			{
				var isFirstOfPair = ((codepoint - GetBlockStart(codepoint)) & 1) == 0;
				isOpening = isFirstOfPair;
				return isFirstOfPair ? codepoint : codepoint - 1;
			}

			return -1;
		}

		private static int GetBlockStart(int codepoint) => codepoint switch
		{
			<= 0x0F3D => 0x0F3A,
			<= 0x2046 => 0x2045,
			<= 0x207E => 0x207D,
			<= 0x208E => 0x208D,
			<= 0x230B => 0x2308,
			<= 0x2775 => 0x2768,
			<= 0x27C6 => 0x27C5,
			<= 0x27EF => 0x27E6,
			<= 0x298C => 0x2983,
			<= 0x2998 => 0x2991,
			<= 0x29DB => 0x29D8,
			<= 0x29FD => 0x29FC,
			<= 0x2E29 => 0x2E22,
			<= 0x2E5C => 0x2E55,
			<= 0x3011 => 0x3008,
			<= 0x301B => 0x3014,
			<= 0xFE5E => 0xFE59,
			<= 0xFF60 => 0xFF5F,
			_ => 0xFF62,
		};

		[InlineArray(MaxBracketDepth)]
		private struct BracketStack
		{
			private (int opener, int script) _element;
		}
	}
}
