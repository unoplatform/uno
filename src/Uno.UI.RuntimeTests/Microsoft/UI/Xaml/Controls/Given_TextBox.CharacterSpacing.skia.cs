#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// A TextBox's CharacterSpacing is laid out once, by its display block: the glyphs it draws, the caret, the selection,
	// hit-testing and its measured width must all come from that one layout.
	public partial class Given_TextBox
	{
		private const double SpacingFontSize = 20;

		private static async Task<TextBlock> LoadSpaced(string text, int characterSpacing, FlowDirection flowDirection)
		{
			var box = new TextBox
			{
				Text = text,
				FontSize = SpacingFontSize,
				MinWidth = 0,
				CharacterSpacing = characterSpacing,
				FlowDirection = flowDirection,
				IsSpellCheckEnabled = false,
				HorizontalAlignment = HorizontalAlignment.Left,
			};
			WindowHelper.WindowContent = box;
			await WindowHelper.WaitForLoaded(box);
			await WindowHelper.WaitForIdle();
			return box.TextBoxView!.DisplayBlock;
		}

		// Each character's box, between its two caret positions, left to right.
		private static (double left, double right)[] CharacterBoxes(TextBlock block, int length)
		{
			var layout = block.ParsedText;
			return Enumerable.Range(0, length)
				.Select(i =>
				{
					var a = layout.GetGeometryPosition(i).CharacterRect;
					return (a.Left, a.Right);
				})
				.ToArray();
		}

		private static double[] GlyphLefts(TextBlock block)
			=> RecordDraw(block, caret: null, selection: null, composition: null, squiggles: false).entries
				.Where(e => e.StartsWith("glyph ", StringComparison.Ordinal))
				.Select(e => double.Parse(e.Split(' ')[2].Split(',')[0], CultureInfo.InvariantCulture))
				.ToArray();

		// shifts: how many gaps each glyph moves, from the left, as measured on WinUI (a space draws no glyph but takes a gap).
		// spaced: which characters get a gap ("1"), where a connected script gets none ("0"); empty is all of them.
		[TestMethod]
		[DataRow("abcde", 500, false, "0 1 2 3 4", "")]
		[DataRow("abcde", -100, false, "0 1 2 3 4", "")]
		[DataRow("abcde", 1000, false, "0 1 2 3 4", "")]
		[DataRow("\u05E9\u05DC\u05D5\u05DD", 500, true, "0 1 2 3", "")]
		[DataRow("\u05E9\u05DC\u05D5\u05DD abc", 500, true, "0 1 2 4 5 6 7", "")]
		[DataRow("abc \u05E9\u05DC\u05D5\u05DD", 300, true, "0 1 2 4 5 6 7", "")]
		[DataRow("abc \u05E9\u05DC\u05D5\u05DD", 300, false, "0 1 2 4 5 6 7", "")]
		[DataRow("ab \u0628\u0628\u0628\u0628", 500, false, "0 1 3 3 3 3", "1110000")]
		[DataRow("ab \u0628\u0628\u0628\u0628", 500, true, "0 1 3 3 3 3", "1110000")]
		public async Task When_CharacterSpacing_Then_Glyphs_Caret_Hits_And_Width_Agree(string text, int characterSpacing, bool rightToLeft, string shifts, string spaced)
		{
			var gap = characterSpacing / 1000.0 * SpacingFontSize;
			var gaps = shifts.Split(' ').Select(int.Parse).ToArray();
			bool IsSpaced(int i) => spaced.Length == 0 || spaced[i] == '1';
			var flowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			var plainBlock = await LoadSpaced(text, 0, flowDirection);
			var plainBoxes = CharacterBoxes(plainBlock, text.Length);
			var plainGlyphs = GlyphLefts(plainBlock).OrderBy(x => x).ToArray();
			var plainWidth = plainBlock.DesiredSize.Width;

			var block = await LoadSpaced(text, characterSpacing, flowDirection);
			var boxes = CharacterBoxes(block, text.Length);
			var glyphs = GlyphLefts(block).OrderBy(x => x).ToArray();
			var layout = block.ParsedText;
			string Xs(IEnumerable<double> xs) => string.Join(" ", xs.Select(x => x.ToString("0.##", CultureInfo.InvariantCulture)));
			var dump = $" | glyphs {Xs(plainGlyphs)} -> {Xs(glyphs)}";

			// Every spaced character, the last one included, is one gap wider (as WinUI's RichEdit lays a TextBox out).
			var spacedCount = Enumerable.Range(0, text.Length).Count(IsSpaced);
			Assert.AreEqual(plainWidth + spacedCount * gap, block.DesiredSize.Width, 0.01, "measured width" + dump);
			for (var i = 0; i < text.Length; i++)
			{
				Assert.AreEqual(plainBoxes[i].right - plainBoxes[i].left + (IsSpaced(i) ? gap : 0), boxes[i].right - boxes[i].left, 0.01, $"selection width of character {i}" + dump);
			}

			// The glyphs are drawn one gap further right per character to their left, in either direction. A font may draw a
			// letter in more than one glyph (the browser's Arabic fallback draws a beh's dots apart), which all move with it:
			// then the shifts hold per run of glyphs that move alike.
			Assert.AreEqual(plainGlyphs.Length, glyphs.Length, "glyph count" + dump);
			var moved = Enumerable.Range(0, glyphs.Length).Select(g => (int)Math.Round((glyphs[g] - plainGlyphs[g]) / gap)).ToArray();
			for (var g = 0; g < glyphs.Length; g++)
			{
				Assert.AreEqual(plainGlyphs[g] + moved[g] * gap, glyphs[g], 0.01, $"glyph {g} from the left" + dump);
			}

			// A dropped glyph or a ligature would draw fewer glyphs than the characters that draw one.
			Assert.IsTrue(glyphs.Length >= gaps.Length, "at least a glyph per character that draws one" + dump);
			var oneGlyphPerCharacter = glyphs.Length == gaps.Length;
			static string Runs(IEnumerable<int> xs) => string.Join(" ", xs.Where((x, i) => i == 0 || x != xs.ElementAt(i - 1)));
			Assert.AreEqual(oneGlyphPerCharacter ? shifts : Runs(gaps), oneGlyphPerCharacter ? string.Join(" ", moved) : Runs(moved), "gaps each glyph moved" + dump);

			// Between two neighbouring glyphs lies the left one's character and its gap, if it has one: a hit near either end
			// of it lands on that character's two edges, the gap included, across a joined run too. Two glyphs that move alike
			// may draw one letter, unless each draws its own.
			for (var g = 0; g + 1 < glyphs.Length; g++)
			{
				if (moved[g + 1] - moved[g] > 1 || gap <= 1 || (!oneGlyphPerCharacter && moved[g + 1] == moved[g]))
				{
					continue;
				}

				var y = layout.GetGeometryPosition(0).CharacterRect.Y + 5;
				var near = layout.GetIndexAt(new Point(glyphs[g] + 0.5, y), ignoreEndingNewLine: false, extendedSelection: false);
				var far = layout.GetIndexAt(new Point(glyphs[g + 1] - 0.5, y), ignoreEndingNewLine: false, extendedSelection: false);
				Assert.AreEqual(1, Math.Abs(far - near), $"hits at both ends of glyph {g}'s character and gap: {near}, {far}" + dump);
			}
		}

		// A display block lays its text out with its host's spacing, whether the value reached it set or inherited.
		[TestMethod]
		public async Task When_A_Display_Block_Inherits_Its_Spacing_Then_It_Is_Laid_Out_Spaced()
		{
			var host = (await LoadSpaced("abcde", 0, FlowDirection.LeftToRight)).OwningTextBox;
			var plain = new TextBlock { Text = "abcde", FontSize = SpacingFontSize, OwningTextBox = host };
			var spaced = new TextBlock { Text = "abcde", FontSize = SpacingFontSize, OwningTextBox = host };
			WindowHelper.WindowContent = new StackPanel { Children = { plain, new UserControl { CharacterSpacing = 500, Content = spaced } } };
			await WindowHelper.WaitForLoaded(spaced);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(500, spaced.CharacterSpacing);
			Assert.AreEqual(plain.DesiredSize.Width + 5 * 10, spaced.DesiredSize.Width, 0.01);
		}

		// An editor leaves the scripts whose letters connect unspaced too, so a joined word stays joined; WinUI's RichEdit
		// spaces them and cuts the strokes between the letters. The other scripts get a gap after every character.
		[TestMethod]
		[DataRow("TextBox", "ARABIC", 0)]
		[DataRow("TextBox", "DEVANAGARI", 0)]
		[DataRow("TextBox", "MIXED", 3)]
		[DataRow("TextBox", "abcd", 4)]
		[DataRow("PasswordBox", "ARABIC", 0)]
		[DataRow("RichEditBox", "ARABIC", 0)]
		[DataRow("RichEditBox", "MIXED", 3)]
		public async Task When_An_Editor_Shows_A_Connected_Script_Then_Its_Letters_Stay_Joined(string control, string text, int gaps)
		{
			text = text switch
			{
				"ARABIC" => "\u0628\u0628\u0628\u0628",
				"DEVANAGARI" => "\u0928\u092E\u0938\u094D\u0924\u0947",
				"MIXED" => "ab \u0628\u0628\u0628\u0628",
				_ => text,
			};
			var ink = Microsoft.UI.Colors.Blue;
			async Task<(double width, int pieces)> Draw(int characterSpacing)
			{
				Control editor = control switch
				{
					"TextBox" => new TextBox { Text = text, IsSpellCheckEnabled = false },
					"PasswordBox" => new PasswordBox { Password = text, PasswordRevealMode = PasswordRevealMode.Visible },
					_ => new RichEditBox { IsSpellCheckEnabled = false },
				};
				editor.FontSize = SpacingFontSize;
				editor.MinWidth = 0;
				editor.CharacterSpacing = characterSpacing;
				editor.Foreground = new SolidColorBrush(ink);
				var (host, bitmap) = await TextInkHelper.Show(editor, 400, 120);
				if (editor is RichEditBox richEditBox)
				{
					richEditBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, text);
					bitmap = await TextInkHelper.Capture(host);
				}

				editor.UpdateLayout();
				return (editor.ActualWidth, TextInkHelper.Pieces(bitmap, ink).Count);
			}

			var (plainWidth, plainPieces) = await Draw(0);
			var (width, pieces) = await Draw(1000);

			Assert.AreEqual(plainWidth + gaps * 1000 / 1000.0 * SpacingFontSize, width, 1, "width");
			if (gaps == 0)
			{
				Assert.AreEqual(plainPieces, pieces, "the letters stay joined");
			}
		}

		// The pixels, whatever the renderer: each "I" is drawn where the layout puts it, a gap or more from the one before.
		[TestMethod]
		public async Task When_CharacterSpacing_Then_Glyphs_Are_Drawn_Where_The_Layout_Puts_Them()
		{
			var ink = Microsoft.UI.Colors.Blue;
			var box = new TextBox
			{
				Text = "IIII",
				// Bold and large, so each stem has solid columns.
				FontSize = 2 * SpacingFontSize,
				FontWeight = Microsoft.UI.Text.FontWeights.Bold,
				MinWidth = 0,
				CharacterSpacing = 1000,
				IsSpellCheckEnabled = false,
				Foreground = new SolidColorBrush(ink),
			};
			var (_, bitmap) = await TextInkHelper.Show(box);
			var pieces = TextInkHelper.Pieces(bitmap, ink);
			var glyphs = GlyphLefts(box.TextBoxView!.DisplayBlock).OrderBy(x => x).ToArray();
			var drawn = string.Join(" ", pieces);

			Assert.AreEqual(4, pieces.Count, "four separate letters: " + drawn);
			for (var i = 1; i < pieces.Count; i++)
			{
				Assert.AreEqual(glyphs[i] - glyphs[0], pieces[i].Min - pieces[0].Min, 1, $"letter {i} is drawn where the layout puts it: {drawn}");
				Assert.IsGreaterThanOrEqualTo(2 * SpacingFontSize, pieces[i].Min - pieces[i - 1].Min, $"letter {i} is a gap or more from the one before: {drawn}");
			}
		}

		[TestMethod]
		public async Task When_CharacterSpacing_Changes_Then_Every_Block_Is_Laid_Out_As_A_Whole_Text()
		{
			using var _ = BlockLength(64);
			try
			{
				var text = BlockStackText("mixed", 3000);
				await WaitForBlockStackFonts(text);
				var whole = LayoutSnapshot(await LoadMultiline(text, whole: true, configure: b => b.CharacterSpacing = 300));

				var box = await LoadMultiline(text, whole: false);
				var before = LayoutSnapshot(box);
				box.CharacterSpacing = 300;
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(300, box.TextBoxView!.DisplayBlock.CharacterSpacing);
				AssertSameLayout("spaced", whole, LayoutSnapshot(box));
				CollectionAssert.AreNotEqual(before, LayoutSnapshot(box), "the spacing moved the text");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[DataRow("left")]
		[DataRow("right rtl")]
		[DataRow("detect")]
		public async Task When_CharacterSpacing_Then_Layout_Equals_Whole_Text_Through_Edits(string layout)
		{
			using var _ = BlockLength(64);
			try
			{
				var configure = Configure(layout);
				Action<TextBox> spaced = b =>
				{
					configure(b);
					b.CharacterSpacing = 300;
				};
				var text = BlockStackText(layout == "left" ? "wrapped" : "mixed", 3000);
				var box = await LoadMultiline(text, whole: false, configure: spaced);
				Assert.AreEqual(300, box.TextBoxView!.DisplayBlock.CharacterSpacing, "the stack lays the text out spaced");

				await AssertEqualToWholeThroughEdits(layout, text, spaced);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
	}
}
