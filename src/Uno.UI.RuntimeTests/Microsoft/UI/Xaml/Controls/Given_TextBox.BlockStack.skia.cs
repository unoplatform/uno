#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.Disposables;
using Uno.UI.Extensions;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.Xaml.Core;
using Windows.Foundation;
using Windows.System;
using static Private.Infrastructure.TestServices;
using Color = Windows.UI.Color;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// A multi-line TextBox lays its text out per block (BlockStack). Its layout must equal a whole layout of the same text,
	// draw the same, and lay out only what an edit changed.
	public partial class Given_TextBox
	{
		private static readonly string[] _latin = "lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor incididunt ut labore et dolore magna aliqua".Split(' ');

		private static string Words(ref int i, int target)
		{
			var builder = new StringBuilder();
			while (builder.Length < target)
			{
				if (builder.Length > 0)
				{
					builder.Append(' ');
				}

				builder.Append(_latin[(i++ * 7) % _latin.Length]);
			}

			return builder.ToString();
		}

		// short: lines of 25-45 characters, a blank line every 6th. wrapped: paragraphs of 520-680 characters. mixed: Arabic
		// and Hebrew lines, tabs and a final line break. spaces: lines ending in spaces. empty: runs of empty paragraphs.
		// long: one paragraph, and a short one after it. symbols: paragraphs that start with a symbol from a fallback font
		// (after a CJK paragraph, whose font a symbol could carry on), an emoji, and a combining mark. fractional: short's lines,
		// at a font size whose line heights a float can't sum exactly.
		internal static string BlockStackText(string kind, int length)
		{
			if (kind == "long")
			{
				var j = 0;
				return Words(ref j, length) + "\rtail";
			}

			var lines = new List<string>();
			var total = 0;
			var i = 0;
			var n = 0;
			while (total < length)
			{
				var line = kind switch
				{
					"wrapped" => Words(ref i, 520 + (n * 37) % 160),
					"mixed" when n % 5 == 3 => n % 10 == 3 ? "مرحبا بالعالم هذا نص عربي " + n : "שלום עולם זה טקסט " + n + " abc",
					"mixed" when n % 7 == 2 => Words(ref i, 25 + (n * 7) % 21).Insert(5, "\t"),
					"spaces" => Words(ref i, 25 + (n * 7) % 21) + new string(' ', n % 4),
					"empty" when n % 3 != 0 => "",
					"symbols" => (n % 4) switch
					{
						0 => "日本語の文章です " + n,
						1 => "★ " + Words(ref i, 20 + n % 9),
						2 => "😀 " + Words(ref i, 20 + n % 9),
						_ => "\u0301e " + Words(ref i, 20 + n % 9),
					},
					_ => Words(ref i, 25 + (n * 7) % 21),
				};
				lines.Add(line);
				total += line.Length + 1;
				n++;
				if (kind is "short" or "mixed" && n % 6 == 0)
				{
					lines.Add("");
					total += 1;
				}
			}

			var text = string.Join("\r", lines);
			return kind == "mixed" ? text + "\r" : text;
		}

		internal static IDisposable BlockLength(int length)
		{
			var previous = BlockStack.MinBlockLength;
			BlockStack.MinBlockLength = length;
			return Disposable.Create(() => BlockStack.MinBlockLength = previous);
		}

		private static async Task<TextBox> LoadMultiline(string text, bool whole, double width = 480, Action<TextBox>? configure = null)
		{
			var box = new TextBox { Width = width, Height = 320, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, IsSpellCheckEnabled = false };
			configure?.Invoke(box);
			using (whole ? TextBoxView.DisableBlockStackForTesting() : null)
			{
				box.Text = text;
				WindowHelper.WindowContent = box;
				await WindowHelper.WaitForLoaded(box);
				await WindowHelper.WaitForIdle();
			}

			Assert.AreEqual(!whole, box.TextBoxView!.DisplayBlock.CustomTextLayout is TextBoxBlockFeed, "whether the block stack lays the text out");
			return box;
		}

		private static string R(Rect r) => FormattableString.Invariant($"{r.X:R},{r.Y:R},{r.Width:R},{r.Height:R}");

		// Every geometry query the editors make, over a sample of indices, every line and points on each line.
		private static List<string> LayoutSnapshot(TextBox box) => LayoutSnapshot(box.TextBoxView!.DisplayBlock, box.Text);

		internal static List<string> LayoutSnapshot(TextBlock block, string text)
		{
			var layout = block.ParsedText;
			var values = new List<string>
			{
				FormattableString.Invariant($"desired {block.DesiredSize.Width:R}x{block.DesiredSize.Height:R}"),
				"lines " + layout.VisualLineCount,
				"rtl " + layout.IsBaseDirectionRightToLeft + " baseline " + layout.FirstLineBaseline.ToString("R", CultureInfo.InvariantCulture),
			};
			var indices = new SortedSet<int> { 0, text.Length };
			var step = text.Length <= 3000 ? 1 : 7;
			for (var i = 0; i <= text.Length; i += step)
			{
				indices.Add(i);
			}

			for (var i = 0; i < text.Length; i++)
			{
				if (text[i] is '\r' or '\n')
				{
					indices.Add(i);
					indices.Add(i + 1);
					if (i > 0)
					{
						indices.Add(i - 1);
					}
				}
			}

			foreach (var i in indices)
			{
				var position = layout.GetGeometryPosition(i);
				values.Add(FormattableString.Invariant($"i{i} rect {R(layout.GetRectForIndex(i))} caret {R(position.CaretRect)} char {R(position.CharacterRect)} {position.Kind} base {layout.GetBaselineForIndex(i):R} line {layout.GetLineAt(i)} word {layout.GetWordAt(i, true)} {layout.GetWordAt(i, false)}"));
			}

			for (var l = 0; l < layout.VisualLineCount; l++)
			{
				var line = layout.GetVisualLine(l);
				values.Add("L" + l + " " + line);
				var y = line.Bounds.Y + line.Bounds.Height / 2;
				foreach (var x in new[] { -5.0, 0, 3, 40, 150, 300, 470, 900 })
				{
					values.Add(FormattableString.Invariant($"hit {x},{y:R} {layout.GetIndexAt(new Point(x, y), false, false)} {layout.GetIndexAt(new Point(x, y), true, true)}"));
				}
			}

			foreach (var y in new[] { -10.0, block.ActualHeight - 1, block.ActualHeight + 10 })
			{
				foreach (var x in new[] { -5.0, 10, block.ActualWidth / 2, block.ActualWidth + 5 })
				{
					values.Add(FormattableString.Invariant($"corner {x:R},{y:R} {layout.GetIndexAt(new Point(x, y), false, false)} {layout.GetIndexAt(new Point(x, y), true, true)} {layout.GetIndexAt(new Point(x, y), false, true)}"));
				}
			}

			return values;
		}

		// Where the line heights don't sum exactly in a float (a fractional font size, some fallback fonts on Apple platforms
		// and Android), a whole layout and a block stack round their tops apart. A whole layout keeps each line's bottom, the
		// exact sum rounded to a float, and takes the line's height off in float: up to 1.5 float steps from the exact sum, the
		// bottom being possibly a power of two higher. A block's top is the exact sum of the blocks above plus its own top,
		// worked out the same way at a smaller magnitude. A baseline or a rect's bottom adds one more float addition. So layout
		// numbers are compared within 4 float steps at their magnitude, and in the browser within a thousandth of a pixel.
		// Drawn coordinates are printed to a thousandth, so one can print a step apart.
		private const int LayoutFloatSteps = 4;

		internal static double LayoutTolerance => OperatingSystem.IsBrowser() ? 0.001 : 0;

		internal static double DrawTolerance => OperatingSystem.IsBrowser() ? 0.0015 : 0;

		// Indices, counts and flags must be equal, and numbers within the tolerance (or the float steps at their magnitude).
		[System.Text.RegularExpressions.GeneratedRegex(@"-?\d+(\.\d+)?(E[-+]?\d+)?")]
		private static partial System.Text.RegularExpressions.Regex Number();

		internal static bool SameUpToRounding(string whole, string stack, double tolerance, int floatSteps = 0)
		{
			if (whole == stack)
			{
				return true;
			}

			var number = Number();
			if (number.Replace(whole, "#") != number.Replace(stack, "#"))
			{
				return false;
			}

			var w = number.Matches(whole);
			var s = number.Matches(stack);
			for (var i = 0; i < w.Count; i++)
			{
				var (a, b) = (double.Parse(w[i].Value, CultureInfo.InvariantCulture), double.Parse(s[i].Value, CultureInfo.InvariantCulture));
				if (Math.Abs(a - b) > Math.Max(tolerance, floatSteps * FloatStep(Math.Max(Math.Abs(a), Math.Abs(b)))))
				{
					return false;
				}
			}

			return true;
		}

		internal static void AssertSameLayout(string label, List<string> whole, List<string> stack, double? tolerance = null)
		{
			var differences = new List<string>();
			for (var i = 0; i < Math.Max(whole.Count, stack.Count); i++)
			{
				var w = i < whole.Count ? whole[i] : "<none>";
				var s = i < stack.Count ? stack[i] : "<none>";
				if (!SameUpToRounding(w, s, tolerance ?? LayoutTolerance, LayoutFloatSteps))
				{
					differences.Add($"whole [{w}]\n  stack [{s}]");
				}
			}

			Assert.AreEqual(0, differences.Count, $"{label}: {differences.Count} of {whole.Count} values differ:\n" + string.Join("\n", differences.Take(20)));
		}

		// Fallback fonts arrive asynchronously: wait until two layouts of the text made apart give the same glyphs.
		private static Task WaitForBlockStackFonts(string text)
			=> Windows_UI_Xaml_Documents.Given_UnicodeTextOptions.WaitForFonts(new Inline[] { new Run { Text = text } }, 480);

		[TestMethod]
		[DataRow("short", 64, 2000)]
		[DataRow("wrapped", 64, 2000)]
		[DataRow("mixed", 64, 2000)]
		[DataRow("spaces", 64, 2000)]
		[DataRow("empty", 64, 2000)]
		[DataRow("long", 64, 2000)]
		[DataRow("short", 1, 2000)]
		[DataRow("mixed", 1, 2000)]
		[DataRow("short", 1024, 20000)]
		[DataRow("symbols", 64, 2000)]
		[DataRow("symbols", 1, 2000)]
		[DataRow("fractional", 64, 2000)]
		public async Task When_Multiline_Then_Layout_Equals_Whole_Text(string kind, int blockLength, int size)
		{
			using var _ = BlockLength(blockLength);
			try
			{
				await AssertEqualToWholeThroughEdits(kind, BlockStackText(kind, size), kind == "fractional" ? box => box.FontSize = 14.3 : null);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[DataRow("right")]
		[DataRow("center")]
		[DataRow("justify")]
		[DataRow("left rtl")]
		[DataRow("right rtl")]
		[DataRow("center rtl")]
		[DataRow("justify rtl")]
		[DataRow("nowrap")]
		[DataRow("nowrap center")]
		[DataRow("nowrap rtl")]
		[DataRow("detect")]
		[DataRow("detect rtl")]
		public async Task When_Aligned_Or_Right_To_Left_Then_Layout_Equals_Whole_Text(string layout)
		{
			using var _ = BlockLength(64);
			try
			{
				await AssertEqualToWholeThroughEdits(layout, BlockStackText(layout.Contains("rtl") || layout.Contains("detect") ? "mixed" : "wrapped", 3000), Configure(layout));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// "right", "center", "justify", "detect" (from the content), "rtl" (flow) and "nowrap", space-separated.
		private static Action<TextBox> Configure(string layout) => box =>
		{
			var words = layout.Split(' ');
			box.TextAlignment = words.Contains("right") ? TextAlignment.Right : words.Contains("center") ? TextAlignment.Center : words.Contains("justify") ? TextAlignment.Justify : words.Contains("detect") ? TextAlignment.DetectFromContent : TextAlignment.Left;
			box.FlowDirection = words.Contains("rtl") ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			box.TextWrapping = words.Contains("nowrap") ? TextWrapping.NoWrap : TextWrapping.Wrap;
		};

		// The stack's geometry against a whole layout's, fresh, then after edits that cross blocks, a Text set and an undo,
		// and a select-all replace.
		private static async Task AssertEqualToWholeThroughEdits(string kind, string text, Action<TextBox>? configure)
		{
			{
				await WaitForBlockStackFonts(text);
				var whole = LayoutSnapshot(await LoadMultiline(text, whole: true, configure: configure));
				var box = await LoadMultiline(text, whole: false, configure: configure);
				AssertSameLayout($"{kind}, fresh", whole, LayoutSnapshot(box));

				// Typing, deleting, a line break in and out, at the ends, a paste of lines, a block edge, block 0's base
				// direction flipped (Hebrew typed at the start), then select-all and replace.
				var stack = ((TextBoxBlockFeed)box.TextBoxView!.DisplayBlock.CustomTextLayout!).Stack;
				var edge = stack.Table.Count > 1 ? stack.Table.Entries[1].Start : text.Length / 2;
				var m = text.Length / 2;
				var paste = string.Join("\r", BlockStackText("short", 600).Split('\r').Take(10));
				var edits = new (int start, int length, string insert)[]
				{
					(m, 0, "x"), (m, 1, ""), (m, 0, "\r"), (m, 1, ""), (text.Length, 0, "z"), (text.Length, 1, ""),
					(0, 0, "Q"), (0, 1, ""), (m, 0, paste), (edge, 0, "edge "), (edge - 1, 1, ""), (edge - 1, 0, "\r"),
					(0, 0, "שלום "), (text.Length - 3, 3, ""),
				};
				foreach (var (start, length, insert) in edits)
				{
					var s = Math.Min(start, box.Text.Length);
					box.Select(s, Math.Min(length, box.Text.Length - s));
					box.SelectedText = insert;
				}

				await WindowHelper.WaitForIdle();
				var edited = box.Text;
				var afterEdits = LayoutSnapshot(box);
				AssertSameLayout($"{kind}, after {edits.Length} edits", LayoutSnapshot(await LoadMultiline(edited, whole: true, configure: configure)), afterEdits);

				// A Text set that changes a line, then an undo.
				box = await LoadMultiline(text, whole: false, configure: configure);
				box.Text = text.Substring(0, m) + "Hello\rWorld" + text.Substring(Math.Min(text.Length, m + 3));
				box.Select(10, 0);
				box.SelectedText = "k";
				box.Undo();
				await WindowHelper.WaitForIdle();
				var restored = LayoutSnapshot(box);
				AssertSameLayout($"{kind}, after a Text set and undo", LayoutSnapshot(await LoadMultiline(box.Text, whole: true, configure: configure)), restored);

				// Select all and type.
				box = await LoadMultiline(text, whole: false, configure: configure);
				box.SelectAll();
				box.SelectedText = "a\rb";
				await WindowHelper.WaitForIdle();
				var replaced = LayoutSnapshot(box);
				AssertSameLayout($"{kind}, after select all and type", LayoutSnapshot(await LoadMultiline(box.Text, whole: true, configure: configure)), replaced);
			}
		}

		// A whole layout's line top is its exact double sum rounded to a float once; the stack's is the double sum of the blocks
		// above plus the block's own float top. However long the text, each is within one float step of the exact sum, and
		// of each other.
		[TestMethod]
		public async Task When_Long_Multiline_Then_Line_Tops_Agree_With_Whole_Text()
		{
			try
			{
				var text = BlockStackText("short", 200_000);
				var whole = (await LoadMultiline(text, whole: true)).TextBoxView!.DisplayBlock.ParsedText;
				var wholeTops = Enumerable.Range(0, whole.VisualLineCount).Select(l => whole.GetVisualLine(l).Bounds).ToArray();
				var stack = (await LoadMultiline(text, whole: false)).TextBoxView!.DisplayBlock.ParsedText;

				Assert.AreEqual(wholeTops.Length, stack.VisualLineCount);
				double exact = 0;
				for (var l = 0; l < wholeTops.Length; l++)
				{
					var top = stack.GetVisualLine(l).Bounds;
					var step = FloatStep(exact);
					Assert.AreEqual(wholeTops[l].Y, top.Y, step, $"line {l}");
					Assert.AreEqual(exact, top.Y, step, $"line {l} against the exact sum");
					exact += top.Height;
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A line's top is the exact sum of the heights above it, within one float step, however many lines (a float running
		// sum drifted by 5.9 px over 6,300 lines).

		// The distance from a value to the next float: the rounding of a float at that magnitude.
		private static double FloatStep(double value) => MathF.BitIncrement((float)Math.Abs(value)) - (float)Math.Abs(value);
		[TestMethod]
		public async Task When_Long_Text_Then_Line_Tops_Are_The_Exact_Sum()
		{
			var block = new TextBlock { Text = BlockStackText("short", 200_000) };
			WindowHelper.WindowContent = new ScrollViewer { Content = block, Width = 480, Height = 320 };
			try
			{
				await WindowHelper.WaitForLoaded(block);
				var layout = block.ParsedText;
				double exact = 0;
				for (var l = 0; l < layout.VisualLineCount; l++)
				{
					var line = layout.GetVisualLine(l).Bounds;
					Assert.AreEqual(exact, line.Y, FloatStep(exact), $"line {l}'s top against the exact sum of the lines above it");
					exact += line.Height;
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// Records what a layout draws, in the text's coordinates: a glyph run split into its glyphs, so runs grouped
		// differently compare equal when they draw the same glyphs; the kind of each primitive in order, for the layers.
		private sealed class DrawRecorder : IDrawingSession
		{
			private readonly Stack<Matrix4x4> _stack = new();
			private Matrix4x4 _m = Matrix4x4.Identity;
			public readonly List<string> Entries = new();
			public readonly List<string> Kinds = new();
			// False draws nothing into the lists, so a draw's own allocations can be measured.
			public bool Recording = true;
			public int GlyphCount;
			public int GlyphRuns;

			public Matrix4x4 TotalMatrix => _m;
			public object? NativeSurface => null;
			// The window's own factory: an inline image is drawn from the texture the window's frames use.
			public IDrawingFactory Factory => WindowHelper.XamlRoot!.VisualTree.RootElement!.Visual.CompositionTarget!.Renderer!;
			public void SetMatrix(in Matrix4x4 matrix) => _m = matrix;
			public void Concat(in Matrix4x4 matrix) => _m = matrix * _m;
			public void Translate(float dx, float dy) => _m = Matrix4x4.CreateTranslation(dx, dy, 0) * _m;
			public void Scale(float sx, float sy) => _m = Matrix4x4.CreateScale(sx, sy, 1) * _m;
			public int Save() { _stack.Push(_m); return _stack.Count; }
			public int SaveCount => _stack.Count;
			public void Restore() => _m = _stack.Pop();
			public void RestoreToCount(int count) { while (_stack.Count >= count && _stack.Count > 0) { _m = _stack.Pop(); } }
			public void SaveLayer() => Save();
			public void SaveLayer(IColorFilter colorFilter) => Save();
			public void SaveLayerMask() => Save();
			public void SaveLayer(IEffectFilter filter) => Save();
			private Vector2 P(float x, float y) => Vector2.Transform(new Vector2(x, y), _m);
			private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
			private string Box(Rect r) { var a = P((float)r.X, (float)r.Y); return $"{F(a.X)},{F(a.Y)},{F(r.Width)},{F(r.Height)}"; }
			private void Add(string kind, string entry) { if (!Recording) { return; } Entries.Add(kind + " " + entry); if (Kinds.Count == 0 || Kinds[^1] != kind) { Kinds.Add(kind); } }
			public void ClipRect(in Rect rect, ClipOperation operation = ClipOperation.Intersect) { }
			public void ClipRoundRect(in RoundRectangle roundRect, ClipOperation operation = ClipOperation.Intersect) { }
			public void ClipPath(IGeometry geometry, ClipOperation operation = ClipOperation.Intersect) { }
			public void Clear(Color color) { }
			public void DrawRect(in Rect rect, Color color) { if (Recording) { Add("fill", $"{Box(rect)} {color}"); } }
			public void DrawRect(in Rect rect, IShader shader) { if (Recording) { Add("fill", Box(rect)); } }
			public void DrawRoundedRect(in RoundRectangle roundRect, Color color) { if (Recording) { Add("fill", color.ToString()); } }
			public void DrawRoundedRectBorder(in RoundRectangle outer, in RoundRectangle inner, Color color) { if (Recording) { Add("fill", color.ToString()); } }
			public void DrawPath(IGeometry geometry, Color color) { if (Recording) { Add("path", $"{Box(geometry.Bounds)} {color}"); } }
			public void DrawGlyphRun(IFont font, ReadOnlySpan<ushort> glyphs, ReadOnlySpan<Vector2> positions, float baselineY, Color color)
			{
				GlyphCount += glyphs.Length;
				GlyphRuns++;
				if (!Recording)
				{
					return;
				}

				for (var i = 0; i < glyphs.Length; i++)
				{
					var a = P(positions[i].X, positions[i].Y + baselineY);
					Add("glyph", $"{glyphs[i]} {F(a.X)},{F(a.Y)} {color} {System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(font)}");
				}
			}
			public void StrokeGlyphRun(IFont font, ReadOnlySpan<ushort> glyphs, ReadOnlySpan<Vector2> positions, float baselineY, Color color, float strokeWidth) => DrawGlyphRun(font, glyphs, positions, baselineY, color);
			public void DrawShadow(IGeometry silhouette, Color color, float sigmaX, float sigmaY, bool additive) { }
			public void StrokePath(IGeometry geometry, Color color, float strokeWidth, StrokeJoin join = StrokeJoin.Miter) { if (Recording) { Add("path", $"{Box(geometry.Bounds)} {color}"); } }
			public void DrawLine(Vector2 p0, Vector2 p1, Color color, float strokeWidth) { if (!Recording) { return; } var a = P(p0.X, p0.Y); var b = P(p1.X, p1.Y); Add("line", $"{F(a.X)},{F(a.Y)} {F(b.X)},{F(b.Y)} {color}"); }
			public void DrawImage(ITexture texture, float x, float y, float opacity = 1f) { if (Recording) { var a = P(x, y); var b = P(x + texture.PixelWidth, y + texture.PixelHeight); Add("image", $"{F(a.X)},{F(a.Y)} {F(b.X)},{F(b.Y)} {F(opacity)}"); } }
			public void DrawImage(ITexture texture, float x, float y, IColorFilter colorFilter) { if (Recording) { var a = P(x, y); var b = P(x + texture.PixelWidth, y + texture.PixelHeight); Add("image", $"{F(a.X)},{F(a.Y)} {F(b.X)},{F(b.Y)} filtered"); } }
			public void DrawImageTiled(ITexture texture, in Rect destination, EdgeExtend extendX, EdgeExtend extendY, float opacity = 1f) { if (Recording) { Add("image", ""); } }
			public void DrawImageNineSlice(ITexture texture, in Rect centerSlice, in Rect destination, bool centerHollow) { if (Recording) { Add("image", ""); } }
			public void DrawEffectBackdrop(IEffectFilter filter, float opacity) { }
		}

		private delegate void PaintCallback(in Visual.PaintingSession session);

		// A visual whose paint calls back into the test's own drawing session, on every render and unrecorded.
		private sealed class CallbackVisual : ContainerVisual
		{
			private readonly PaintCallback _paint;

			public CallbackVisual(Compositor compositor, PaintCallback paint) : base(compositor) => _paint = paint;

			internal override bool CanPaint() => true;

			internal override bool RequiresRepaintOnEveryFrame => true;

			internal override void Paint(in Visual.PaintingSession session) => _paint(in session);
		}

		// Flags every word that starts with 'l': one entry per word, the misspelling's range inside the word.
		internal sealed class LetterLSpellChecker : ISpellCheckingService
		{
			public List<(int correctionStart, int correctionEnd)?> SpellCheck(List<int> wordBoundaries, string text)
			{
				var corrections = new List<(int, int)?>(wordBoundaries.Count);
				var start = 0;
				foreach (var end in wordBoundaries)
				{
					var word = text.Substring(start, end - start);
					var trimmed = word.Trim();
					var at = word.IndexOf(trimmed, StringComparison.Ordinal);
					corrections.Add(trimmed.Length > 0 && trimmed[0] == 'l' ? (at, at + trimmed.Length) : null);
					start = end;
				}

				return corrections;
			}

			public (int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(string text, List<int> wordBoundaries, int correctionStart, int correctionEnd)
				=> (correctionStart, correctionEnd, new List<string> { "suggestion" });
		}

		internal static (List<string> entries, List<string> kinds, int glyphRuns) RecordDraw(TextBlock block, int? caret, (int start, int length)? selection, (int start, int length)? composition, bool squiggles, IParsedText? text = null)
		{
			var parsed = text ?? block.ParsedText;
			var recorder = new DrawRecorder();
			var highlighters = new List<TextHighlighter>();
			if (selection is { } range)
			{
				var highlighter = new TextHighlighter { Background = new SolidColorBrush(Microsoft.UI.Colors.Blue), Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) };
				highlighter.Ranges.Add(new TextRange { StartIndex = range.start, Length = range.length });
				highlighters.Add(highlighter);
			}

			var compositor = block.Visual.Compositor;
			var caretBrush = compositor.CreateColorBrush(Microsoft.UI.Colors.Black);
			var visual = new CallbackVisual(compositor, (in Visual.PaintingSession session) =>
				parsed.Draw(block, session, caret is { } c ? (c, caretBrush, 1f) : null, highlighters, composition));
			visual.Size = new Vector2(1000, 100_000);
			visual.RenderRootVisual(recorder, offsetOverride: Vector2.Zero);
			Assert.IsTrue(recorder.GlyphCount > 0, "the layout drew its glyphs");
			if (squiggles)
			{
				var list = new List<SpellCheckSquiggle>();
				parsed.AddSpellCheckSquiggles(list, 0, int.MaxValue);
				recorder.Entries.AddRange(list.Select(q => FormattableString.Invariant($"squiggle {q.Left:0.###},{q.MidY:0.###},{q.Width:0.###} {q.Scale:0.###}")));
			}

			return (recorder.Entries, recorder.Kinds, recorder.GlyphRuns);
		}

		[TestMethod]
		[DataRow("plain")]
		[DataRow("caret at a block start")]
		[DataRow("caret at a block end")]
		[DataRow("selection across blocks")]
		[DataRow("selection of one block")]
		[DataRow("composition across a block edge")]
		[DataRow("spell check")]
		[DataRow("all at once")]
		[DataRow("underline and strikethrough, selection across blocks")]
		[DataRow("high contrast, selection across blocks")]
		[DataRow("right to left, centred, caret at a block start")]
		public async Task When_Multiline_Then_It_Draws_What_A_Whole_Layout_Draws(string scenario)
		{
			using var _ = BlockLength(64);
			var spell = scenario is "spell check" or "all at once";
			var previousChecker = UnicodeText.SpellCheckingServiceOverrideForTesting;
			var previousHighContrast = Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride;
			if (spell)
			{
				UnicodeText.SpellCheckingServiceOverrideForTesting = new LetterLSpellChecker();
			}

			if (scenario.StartsWith("high contrast", StringComparison.Ordinal))
			{
				Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = true;
			}

			Action<TextBox> configure = b =>
			{
				b.IsSpellCheckEnabled = spell;
				if (scenario.StartsWith("high contrast", StringComparison.Ordinal))
				{
					b.HighContrastAdjustment = ElementHighContrastAdjustment.Auto;
				}
				else if (scenario.StartsWith("right to left", StringComparison.Ordinal))
				{
					(b.FlowDirection, b.TextAlignment) = (FlowDirection.RightToLeft, TextAlignment.Center);
				}
			};

			// A TextBox has no decorations of its own: they go on its display block, whose layout key includes them.
			async Task<TextBox> Decorate(TextBox box)
			{
				if (scenario.StartsWith("underline", StringComparison.Ordinal))
				{
					box.TextBoxView!.DisplayBlock.TextDecorations = global::Windows.UI.Text.TextDecorations.Underline | global::Windows.UI.Text.TextDecorations.Strikethrough;
					await WindowHelper.WaitForIdle();
				}

				return box;
			}

			try
			{
				var text = BlockStackText("mixed", 3000);
				await WaitForBlockStackFonts(text);
				var stackBox = await Decorate(await LoadMultiline(text, whole: false, configure: configure));
				var table = ((TextBoxBlockFeed)stackBox.TextBoxView!.DisplayBlock.CustomTextLayout!).Stack.Table;
				Assert.IsTrue(table.Count > 5, "the text spans several blocks");
				var (b1, b2, b4) = (table.Entries[1], table.Entries[2], table.Entries[4]);
				int? caret = scenario switch
				{
					"caret at a block start" or "all at once" or "right to left, centred, caret at a block start" => b2.Start,
					"caret at a block end" => b2.End - 1,
					_ => null,
				};
				(int, int)? selection = scenario switch
				{
					"selection across blocks" or "all at once" or "underline and strikethrough, selection across blocks" or "high contrast, selection across blocks" => (b1.Start + 10, b4.Start + 5 - (b1.Start + 10)),
					"selection of one block" => (b2.Start, b2.Length),
					_ => null,
				};
				(int, int)? composition = scenario is "composition across a block edge" or "all at once" ? (b2.Start - 4, 9) : null;

				var stack = RecordDraw(stackBox.TextBoxView!.DisplayBlock, caret, selection, composition, spell);
				var wholeBox = await Decorate(await LoadMultiline(text, whole: true, configure: configure));
				var whole = RecordDraw(wholeBox.TextBoxView!.DisplayBlock, caret, selection, composition, spell);

				// The same primitives, as multisets, and the same sequence of layers.
				var onlyWhole = whole.entries.GroupBy(e => e).SelectMany(g => g.Skip(stack.entries.Count(e => e == g.Key))).ToList();
				var onlyStack = stack.entries.GroupBy(e => e).SelectMany(g => g.Skip(whole.entries.Count(e => e == g.Key))).ToList();
				// In the browser, an entry printed a thousandth apart still pairs up (see DrawTolerance).
				for (var i = onlyWhole.Count - 1; i >= 0; i--)
				{
					var match = onlyStack.FindIndex(e => SameUpToRounding(onlyWhole[i], e, DrawTolerance));
					if (match >= 0)
					{
						onlyStack.RemoveAt(match);
						onlyWhole.RemoveAt(i);
					}
				}
				Assert.AreEqual(0, onlyWhole.Count + onlyStack.Count,
					$"{onlyWhole.Count} drawn by the whole layout only:\n{string.Join("\n", onlyWhole.Take(10))}\n{onlyStack.Count} by the stack only:\n{string.Join("\n", onlyStack.Take(10))}");
				CollectionAssert.AreEqual(whole.kinds, stack.kinds, $"layers: whole {string.Join(", ", whole.kinds)}; stack {string.Join(", ", stack.kinds)}");

				// The blocks' glyphs join the page's runs: one run per font, color and chunk of page lines, as in one layout.
				Assert.AreEqual(whole.glyphRuns, stack.glyphRuns, "glyph runs");

				// And in the same order, which shows where glyphs overlap: chunk by chunk, each chunk's colors and fonts in the
				// order they first come (a selection's foreground is a second color; right to left reorders nothing).
				var wholeGlyphs = whole.entries.Where(e => e.StartsWith("glyph ", StringComparison.Ordinal)).ToList();
				var stackGlyphs = stack.entries.Where(e => e.StartsWith("glyph ", StringComparison.Ordinal)).ToList();
				Assert.AreEqual(wholeGlyphs.Count, stackGlyphs.Count, "glyphs");
				var firstDifference = Enumerable.Range(0, wholeGlyphs.Count).FirstOrDefault(i => !SameUpToRounding(wholeGlyphs[i], stackGlyphs[i], DrawTolerance), -1);
				Assert.AreEqual(-1, firstDifference, firstDifference < 0 ? "" : $"glyph {firstDifference}: whole {wholeGlyphs[firstDifference]}; stack {stackGlyphs[firstDifference]}");
				var parsed = wholeBox.TextBoxView!.DisplayBlock.ParsedText;
				var lineTops = Enumerable.Range(0, parsed.VisualLineCount).Select(i => parsed.GetVisualLine(i).Bounds.Top).ToList();
				int ChunkOf(string glyph)
				{
					var y = double.Parse(glyph.Split(' ')[2].Split(',')[1], CultureInfo.InvariantCulture);
					var line = lineTops.FindLastIndex(top => top <= y);
					return Math.Max(0, line) / UnicodeText.LinesPerChunk;
				}
				var chunks = wholeGlyphs.Select(ChunkOf).ToList();
				Assert.IsGreaterThan(0, chunks.Max(), "the text spans several chunks");
				var back = Enumerable.Range(1, chunks.Count - 1).FirstOrDefault(i => chunks[i] < chunks[i - 1], -1);
				Assert.AreEqual(-1, back, back < 0 ? "" : $"glyph {back} goes back from chunk {chunks[back - 1]} to chunk {chunks[back]}: {wholeGlyphs[back]}");
			}
			finally
			{
				UnicodeText.SpellCheckingServiceOverrideForTesting = previousChecker;
				Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = previousHighContrast;
				WindowHelper.WindowContent = null;
			}
		}

		// The reader rule: a view never changes, so a reader holding one between a change and the next measure still gets its
		// geometry (a font that loads, a text scale or another input that changes the key).
		[TestMethod]
		[DataRow("a font loads")]
		[DataRow("the text scale changes")]
		[DataRow("the font size changes")]
		public async Task When_Inputs_Change_Then_Held_View_Answers_Until_Next_Layout(string change)
		{
			using var _ = BlockLength(64);
			var previousScale = CoreServices.Instance.FontScale;
			try
			{
				var box = await LoadMultiline(BlockStackText("short", 2000), whole: false);
				var block = box.TextBoxView!.DisplayBlock;
				var feed = (TextBoxBlockFeed)block.CustomTextLayout!;
				var view = block.ParsedText;
				var before = (view.GetRectForIndex(1500), view.GetIndexAt(new Point(20, 300), false, false), view.GetVisualLine(30), RecordDraw(block, 1500, (100, 1500), null, false).entries.Count);

				switch (change)
				{
					case "a font loads":
						feed.Stack.Invalidate();
						break;
					case "the text scale changes":
						CoreServices.Instance.UpdateFontScale(1.5);
						break;
					default:
						box.FontSize = 30;
						break;
				}

				var after = (view.GetRectForIndex(1500), view.GetIndexAt(new Point(20, 300), false, false), view.GetVisualLine(30), RecordDraw(block, 1500, (100, 1500), null, false).entries.Count);
				Assert.AreEqual(before, after);

				// The next layout lays out every block again.
				var laidOut = 0;
				using (BlockStack.ObserveLayoutsForTesting((_, report) => laidOut += report.BlocksLaidOut))
				{
					block.InvalidateMeasure();
					block.UpdateLayout();
				}

				Assert.IsTrue(laidOut >= feed.Stack.Table.Count, $"{laidOut} of {feed.Stack.Table.Count} blocks laid out again");
				Assert.AreNotSame(view, block.ParsedText);
			}
			finally
			{
				CoreServices.Instance.UpdateFontScale(previousScale);
				WindowHelper.WindowContent = null;
			}
		}

		// The key holds every input of a block's layout: changing any one, and changing it back, lays out every block again.
		[TestMethod]
		public async Task When_Any_Layout_Input_Changes_Then_Every_Block_Is_Laid_Out_Again()
		{
			using var _ = BlockLength(64);
			var previousChecker = UnicodeText.SpellCheckingServiceOverrideForTesting;
			var previousIgnore = Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor;
			var previousCulture = CultureInfo.CurrentUICulture;
			var previousScale = CoreServices.Instance.FontScale;
			var box = await LoadMultiline(BlockStackText("mixed", 3000), whole: false);
			var block = box.TextBoxView!.DisplayBlock;
			var stack = ((TextBoxBlockFeed)block.CustomTextLayout!).Stack;
			var otherChecker = new LetterLSpellChecker();

			// Each row: the key members and constructor parameters it covers, a change, and the change back.
			var rows = new (string[] covers, Action change, Action back)[]
			{
				(new[] { "FontFamily" }, () => box.FontFamily = new FontFamily("Courier New"), () => box.ClearValue(Control.FontFamilyProperty)),
				(new[] { "FontSize", "DefaultFontDetails", "DefaultFontSize", "defaultFontDetails" }, () => box.FontSize = 21, () => box.ClearValue(Control.FontSizeProperty)),
				(new[] { "FontWeight" }, () => box.FontWeight = FontWeights.Bold, () => box.ClearValue(Control.FontWeightProperty)),
				(new[] { "FontStyle" }, () => box.FontStyle = Windows.UI.Text.FontStyle.Italic, () => box.ClearValue(Control.FontStyleProperty)),
				(new[] { "FontStretch", "DefaultFontScaleX" }, () => box.FontStretch = Windows.UI.Text.FontStretch.Condensed, () => box.ClearValue(Control.FontStretchProperty)),
				(new[] { "CharacterSpacing" }, () => block.CharacterSpacing = 50, () => block.CharacterSpacing = 0),
				(new[] { "TextDecorations" }, () => block.TextDecorations = Windows.UI.Text.TextDecorations.Underline, () => block.TextDecorations = Windows.UI.Text.TextDecorations.None),
				(new[] { "IsTextScaleFactorEnabled" }, () => box.IsTextScaleFactorEnabled = false, () => box.IsTextScaleFactorEnabled = true),
				(new[] { "TextScale" }, () => CoreServices.Instance.UpdateFontScale(1.5), () => CoreServices.Instance.UpdateFontScale(previousScale)),
				(new[] { "IgnoreTextScaleFactor" }, () => { Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor = !previousIgnore; block.InvalidateMeasure(); }, () => { Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor = previousIgnore; block.InvalidateMeasure(); }),
				(new[] { "LineHeight", "lineHeight" }, () => block.LineHeight = 30, () => block.LineHeight = 0),
				(new[] { "LineStackingStrategy", "lineStackingStrategy" }, () => block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight, () => block.LineStackingStrategy = LineStackingStrategy.MaxHeight),
				(new[] { "TextLineBounds", "textLineBounds" }, () => block.TextLineBounds = TextLineBounds.Tight, () => block.TextLineBounds = TextLineBounds.Full),
				(new[] { "FlowDirection", "flowDirection" }, () => box.FlowDirection = FlowDirection.RightToLeft, () => box.FlowDirection = FlowDirection.LeftToRight),
				(new[] { "TextReadingOrder" }, () => box.TextReadingOrder = TextReadingOrder.UseFlowDirection, () => box.ClearValue(TextBox.TextReadingOrderProperty)),
				(new[] { "TextAlignment", "textAlignment" }, () => box.TextAlignment = TextAlignment.Right, () => box.ClearValue(TextBox.TextAlignmentProperty)),
				(new[] { "TextWrapping", "textWrapping" }, () => box.TextWrapping = TextWrapping.NoWrap, () => box.TextWrapping = TextWrapping.Wrap),
				(new[] { "IsSpellCheckEnabled", "isSpellCheckEnabled" }, () => box.IsSpellCheckEnabled = true, () => box.IsSpellCheckEnabled = false),
				(new[] { "SpellCheckingService" }, () => { UnicodeText.SpellCheckingServiceOverrideForTesting = otherChecker; block.InvalidateMeasure(); }, () => { UnicodeText.SpellCheckingServiceOverrideForTesting = previousChecker; block.InvalidateMeasure(); }),
				(new[] { "DefaultTabStop", "defaultTabStop" }, () => block.DefaultTabStop = 96, () => block.DefaultTabStop = 48),
				(new[] { "Foreground", "defaultForeground" }, () => box.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red), () => box.ClearValue(Control.ForegroundProperty)),
				(new[] { "AlignmentIncludesTrailingWhitespace", "alignmentIncludesTrailingWhitespace" }, () => block.AlignmentIncludesTrailingWhitespace = true, () => block.AlignmentIncludesTrailingWhitespace = false),
				(new[] { "IgnoreTrailingCharacterSpacing", "ignoreTrailingCharacterSpacing" }, () => block.IgnoreTrailingCharacterSpacing = true, () => block.IgnoreTrailingCharacterSpacing = false),
				(new[] { "FontGeneration", "fontListener" }, () => { stack.Invalidate(); block.InvalidateMeasure(); }, () => { stack.Invalidate(); block.InvalidateMeasure(); }),
				(new[] { "UICulture" }, () => { CultureInfo.CurrentUICulture = new CultureInfo("ja-JP"); block.InvalidateMeasure(); }, () => { CultureInfo.CurrentUICulture = previousCulture; block.InvalidateMeasure(); }),
			};

			// A block's inputs the stack decides, and constants for a text box's blocks. The width is the block's own: a width
			// that keeps its lines only places them (Given_TextBox.ArrangeOtherWidth).
			var decided = new[] { "availableSize", "inlines", "maxLines", "textTrimming", "includeTrailingWhitespaceInMeasurement", "endingParagraphLayout", "endingParagraphAlignment", "calculatedSize", "shapingCache", "suppressEndingNewLineLine", "includeLineGap", "options", "previousLayout" };
			var covered = rows.SelectMany(r => r.covers).Concat(decided).ToHashSet();
			var keyMembers = typeof(TextBoxBlockFeed.Key).GetProperties(BindingFlags.Instance | BindingFlags.Public).Select(p => p.Name);
			var parameters = typeof(UnicodeText).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single(c => c.GetParameters().Length > 20).GetParameters().Select(p => p.Name!);
			var missing = keyMembers.Concat(parameters).Where(name => !covered.Contains(name)).ToList();
			Assert.AreEqual(0, missing.Count, "inputs without a row: " + string.Join(", ", missing));

			try
			{
				foreach (var (covers, change, back) in rows)
				{
					foreach (var (step, action) in new[] { ("change", change), ("change back", back) })
					{
						var laidOut = 0;
						using (BlockStack.ObserveLayoutsForTesting((s, report) => laidOut += ReferenceEquals(s, stack) ? report.BlocksLaidOut : 0))
						{
							action();
							box.UpdateLayout();
							await WindowHelper.WaitForIdle();
						}

						Assert.IsTrue(laidOut >= stack.Table.Count, $"{covers[0]}, {step}: {laidOut} of {stack.Table.Count} blocks laid out again");
					}
				}
			}
			finally
			{
				UnicodeText.SpellCheckingServiceOverrideForTesting = previousChecker;
				Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor = previousIgnore;
				CultureInfo.CurrentUICulture = previousCulture;
				CoreServices.Instance.UpdateFontScale(previousScale);
				WindowHelper.WindowContent = null;
			}
		}

		// The feed's contract: every paragraph end it reports is after the position it was asked about, within the text, and
		// right after a line break or at the end.
		[TestMethod]
		public async Task When_Line_Breaks_Anywhere_Then_Feed_Paragraph_Ends_Advance()
		{
			try
			{
				foreach (var lineBreak in new[] { "\r", "\n", "\r\n" })
				{
					for (var at = 0; at <= 8; at++)
					{
						var text = "abcdefgh".Insert(at, lineBreak) + lineBreak + "ij";
						var box = await LoadMultiline(text, whole: false);
						var feed = (TextBoxBlockFeed)box.TextBoxView!.DisplayBlock.CustomTextLayout!;
						var shown = box.TextBoxView.DisplayBlock.Text;
						for (var i = 0; i < shown.Length; i++)
						{
							var end = feed.NextParagraphEnd(i);
							Assert.IsTrue(end > i && end <= shown.Length, $"{Escape(shown)}: {i} -> {end}");
							Assert.IsTrue(end == shown.Length || shown[end - 1] is '\r' or '\n' && !(shown[end - 1] == '\r' && end < shown.Length && shown[end] == '\n'), $"{Escape(shown)}: {i} -> {end} isn't a paragraph end");
						}
					}
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}

			static string Escape(string s) => s.Replace("\r", "\\r").Replace("\n", "\\n");
		}

		// A keystroke lays out one block, and allocates what a block costs, whatever the text's length.
		[TestMethod]
		public async Task When_Typing_Then_Layout_Does_Not_Grow_With_Text()
		{
			// At the block size a text box uses: a keystroke also copies the block table, a few bytes per block.
			using var _ = BlockLength(1024);
			try
			{
				var costs = new List<(int blocks, long bytes)>();
				foreach (var size in new[] { 2_000, 200_000 })
				{
					var box = await LoadMultiline(BlockStackText("short", size), whole: false);
					var mid = box.Text.Length / 2;
					(int blocks, long bytes) cost = (int.MaxValue, long.MaxValue);
					for (var round = 0; round < 3; round++)
					{
						var (blocks, bytes) = (0, 0L);
						using (BlockStack.ObserveLayoutsForTesting((_, report) => (blocks, bytes) = (blocks + report.BlocksLaidOut, bytes + report.AllocatedBytes)))
						{
							box.Select(mid, 0);
							box.SelectedText = "a";
							box.UpdateLayout();
						}

						cost = (Math.Min(cost.blocks, blocks), Math.Min(cost.bytes, bytes));
						box.Select(mid, 1);
						box.SelectedText = "";
						box.UpdateLayout();
					}

					costs.Add(cost);
				}

				Assert.AreEqual(1, costs[0].blocks, "blocks laid out per keystroke at 2,000 characters");
				Assert.AreEqual(1, costs[1].blocks, "blocks laid out per keystroke at 200,000 characters");
				Assert.IsTrue(costs[1].bytes < costs[0].bytes * 2, $"a keystroke's layout allocates {costs[0].bytes} B at 2,000 characters and {costs[1].bytes} B at 200,000");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A repaint of a long text reuses the draw buffers its first draw grew, laid out whole or per block, and a selection
		// costs the same however many blocks it covers.
		[TestMethod]
		[DataRow(true, false)]
		[DataRow(false, false)]
		[DataRow(true, true)]
		[DataRow(false, true)]
		public async Task When_Long_Text_Repainted_Then_Draw_Does_Not_Grow_With_Text(bool whole, bool allSelected)
		{
			try
			{
				var costs = new List<long>();
				foreach (var size in new[] { 2_000, 200_000 })
				{
					var box = await LoadMultiline(BlockStackText("short", size), whole);
					if (allSelected)
					{
						box.Focus(FocusState.Programmatic);
						box.SelectAll();
						await WindowHelper.WaitForIdle();
					}

					var block = box.TextBoxView!.DisplayBlock;
					var recorder = new DrawRecorder { Recording = false };
					// All of the text, as one recording: a long display block otherwise draws through its bands.
					var visual = new CallbackVisual(block.Visual.Compositor, (in Visual.PaintingSession session) => block.DrawText(session, 0, int.MaxValue, TextDrawLayers.All));
					visual.Size = new Vector2(1000, 10_000_000);
					var bytes = long.MaxValue;
					for (var round = 0; round < 3; round++)
					{
						recorder.GlyphCount = 0;
						var before = GC.GetAllocatedBytesForCurrentThread();
						visual.RenderRootVisual(recorder, offsetOverride: Vector2.Zero);
						var drawn = GC.GetAllocatedBytesForCurrentThread() - before;
						bytes = round == 0 ? bytes : Math.Min(bytes, drawn);
					}

					Assert.IsTrue(recorder.GlyphCount > size / 2, $"{recorder.GlyphCount} glyphs drawn of {size} characters");
					costs.Add(bytes);
				}

				Assert.IsTrue(costs[1] < costs[0] * 2 + 1024, $"a repaint allocates {costs[0]} B at 2,000 characters and {costs[1]} B at 200,000");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// One width per keystroke without wrapping, or aligned: a measure and an arrange that gave the layout two widths would
		// lay out every block twice.
		[TestMethod]
		[DataRow("nowrap")]
		[DataRow("nowrap center")]
		[DataRow("nowrap right")]
		[DataRow("nowrap rtl")]
		[DataRow("center")]
		[DataRow("right rtl")]
		public async Task When_Typing_Unwrapped_Or_Aligned_Then_One_Block_Laid_Out(string layout)
		{
			using var _ = BlockLength(64);
			try
			{
				var box = await LoadMultiline(BlockStackText("short", 20_000), whole: false, configure: Configure(layout));
				var mid = box.Text.Length / 2;
				for (var round = 0; round < 2; round++)
				{
					var blocks = 0;
					using (BlockStack.ObserveLayoutsForTesting((_, report) => blocks += report.BlocksLaidOut))
					{
						box.Select(mid, 0);
						box.SelectedText = "a";
						box.UpdateLayout();
						await WindowHelper.WaitForIdle();
					}

					Assert.AreEqual(1, blocks, $"blocks laid out by keystroke {round}");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// The condition of the row above: typing on a line wider than the box. The box arranges the text at its scroll extent,
		// which the keystroke widens. The width only places the lines of an unwrapped text, so the other blocks are placed at
		// the new width, not laid out again.
		[TestMethod]
		[DataRow("nowrap center")]
		[DataRow("nowrap right")]
		[DataRow("nowrap rtl")]
		public async Task When_Typing_On_A_Line_Wider_Than_The_Box_Unwrapped_And_Aligned_Then_Only_The_Edited_Block_Is_Laid_Out(string layout)
		{
			using var _ = BlockLength(64);
			try
			{
				var lines = BlockStackText("short", 20_000).Split('\r');
				var j = 0;
				lines[lines.Length / 2] = Words(ref j, 400);
				var box = await LoadMultiline(string.Join("\r", lines), whole: false, configure: Configure(layout));
				var blocks = ((TextBoxBlockFeed)box.TextBoxView!.DisplayBlock.CustomTextLayout!).Stack.Table.Count;
				var longLineEnd = string.Join("\r", lines.Take(lines.Length / 2 + 1)).Length;
				Assert.IsTrue(box.TextBoxView!.DisplayBlock.DesiredSize.Width > box.ActualWidth, "the long line is wider than the box");
				for (var round = 0; round < 2; round++)
				{
					var laidOut = 0;
					using (BlockStack.ObserveLayoutsForTesting((_, report) => laidOut += report.BlocksLaidOut))
					{
						box.Select(longLineEnd + round, 0);
						box.SelectedText = "w";
						box.UpdateLayout();
						await WindowHelper.WaitForIdle();
					}

					Assert.AreEqual(1, laidOut, $"blocks laid out by keystroke {round}, of {blocks}");
					AssertBlocksAsLaidOutAtTheirWidth(box);
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// Each block of a text box's stack, placed at the stack's width, against the same block laid out there.
		private static void AssertBlocksAsLaidOutAtTheirWidth(TextBox box)
		{
			var feed = (TextBoxBlockFeed)box.TextBoxView!.DisplayBlock.CustomTextLayout!;
			var stack = feed.Stack;
			var table = stack.Table;
			for (var i = 0; i < table.Count; i++)
			{
				var entry = table.Entries[i];
				var request = new BlockLayoutRequest(table.Width, i == 0 ? entry.Block!.Alignment : table.Alignment, i == 0 ? null : table.BaseRightToLeft, i == table.Count - 1, stack);
				var relaid = (UnicodeText)feed.LayOutBlock(entry.Start, entry.Length, request, out _);
				var placed = (UnicodeText)entry.Block!.Layout;
				Assert.AreEqual(relaid.LineCount, placed.LineCount, $"block {i}: line count");
				for (var line = 0; line < relaid.LineCount; line++)
				{
					Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents.Given_UnicodeTextOptions.AssertLinesEqual(relaid.GetLineForTests(line), placed.GetLineForTests(line), $"block {i}, line {line}");
				}
			}
		}

		[TestMethod]
		public async Task When_Single_Line_Or_Password_Then_Block_Stack_Not_Engaged()
		{
			try
			{
				var field = new TextBox { Width = 200, Text = "Hello world" };
				var noReturn = new TextBox { Width = 200, AcceptsReturn = false, Text = "Hello world" };
				var password = new PasswordBox { Width = 200, Password = "secret" };
				var multi = new TextBox { Width = 200, AcceptsReturn = true, Text = "Hello" };
				WindowHelper.WindowContent = new StackPanel { Children = { field, noReturn, password, multi } };
				await WindowHelper.WaitForLoaded(multi);

				Assert.IsNull(field.TextBoxView!.DisplayBlock.CustomTextLayout);
				Assert.IsNull(noReturn.TextBoxView!.DisplayBlock.CustomTextLayout);
				Assert.IsNull(password.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement")?.Content is TextBlock pb ? pb.CustomTextLayout : null);
				Assert.IsNull(multi.TextBoxView!.DisplayBlock.CustomTextLayout, "one line of a multi-line box");

				// The first line break engages the stack, the last one going drops it.
				multi.Text = "Hello\rworld";
				await WindowHelper.WaitForIdle();
				Assert.IsInstanceOfType<TextBoxBlockFeed>(multi.TextBoxView!.DisplayBlock.CustomTextLayout);
				multi.Text = "Hello world";
				await WindowHelper.WaitForIdle();
				Assert.IsNull(multi.TextBoxView!.DisplayBlock.CustomTextLayout);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// Keyboard navigation across block edges lands where it lands in a whole layout.
		[TestMethod]
		[DataRow(VirtualKey.Down, VirtualKeyModifiers.None, 12)]
		[DataRow(VirtualKey.Up, VirtualKeyModifiers.None, 12)]
		[DataRow(VirtualKey.Left, VirtualKeyModifiers.Control, 3)]
		[DataRow(VirtualKey.Right, VirtualKeyModifiers.Control, 3)]
		[DataRow(VirtualKey.End, VirtualKeyModifiers.Control, 1)]
		public async Task When_Navigating_Across_Block_Edges_Then_Caret_Lands_As_In_Whole_Text(VirtualKey key, VirtualKeyModifiers modifiers, int presses)
		{
			using var _ = BlockLength(64);
			try
			{
				var text = BlockStackText("mixed", 2000);
				var results = new List<int>();
				foreach (var whole in new[] { true, false })
				{
					var box = await LoadMultiline(text, whole);
					box.Focus(FocusState.Programmatic);
					await WindowHelper.WaitForIdle();
					var start = key == VirtualKey.Up ? 1500 : 300;
					box.Select(start, 0);
					for (var i = 0; i < presses; i++)
					{
						using (whole ? TextBoxView.DisableBlockStackForTesting() : null)
						{
							box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, key, modifiers));
							await WindowHelper.WaitForIdle();
						}

						results.Add(box.SelectionStart);
					}
				}

				CollectionAssert.AreEqual(results.Take(presses).ToList(), results.Skip(presses).ToList(), "caret positions, whole then stack");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// The proofing menu reads its correction from the block that holds the caret.
		[TestMethod]
		public async Task When_Misspelled_Word_In_Later_Block_Then_Correction_Is_Found()
		{
			using var _ = BlockLength(64);
			var previousChecker = UnicodeText.SpellCheckingServiceOverrideForTesting;
			UnicodeText.SpellCheckingServiceOverrideForTesting = new LetterLSpellChecker();
			try
			{
				var text = BlockStackText("short", 2000);
				var box = await LoadMultiline(text, whole: false, configure: b => b.IsSpellCheckEnabled = true);
				var block = box.TextBoxView!.DisplayBlock;
				var table = ((TextBoxBlockFeed)block.CustomTextLayout!).Stack.Table;
				var entry = table.Entries[3];
				var word = text.IndexOf(" l", entry.Start, entry.Length, StringComparison.Ordinal) + 1;
				var wordEnd = text.IndexOfAny(new[] { ' ', '\r' }, word);
				Assert.IsTrue(word > entry.Start, "block 3 has a word starting with 'l'");

				var reader = (ITextLayoutReader)block.ParsedText;
				var correction = reader.GetCorrectionAtIndex(word + 2);
				Assert.AreEqual((word, wordEnd), correction);
				var suggestions = reader.GetSpellCheckSuggestions(correction!.Value.correctionStart, correction.Value.correctionEnd);
				Assert.AreEqual("suggestion", suggestions!.Value.suggestions[0]);
			}
			finally
			{
				UnicodeText.SpellCheckingServiceOverrideForTesting = previousChecker;
				WindowHelper.WindowContent = null;
			}
		}
	}
}
