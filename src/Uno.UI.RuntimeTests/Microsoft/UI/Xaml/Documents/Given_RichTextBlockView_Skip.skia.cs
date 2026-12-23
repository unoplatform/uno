using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Documents.RichTextServices;
using Windows.Foundation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents
{
	// The position walks skip whole paragraphs and spans by the totals their inline collections cache. Every lookup must
	// answer what the walk that visits every inline answers: Reference below is that walk, as it was before the skip.
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlockView_Skip
	{
		private static readonly MethodInfo ContainerToNode = typeof(RichTextBlockView).GetMethod("ContainerToNodePosition", BindingFlags.Instance | BindingFlags.NonPublic)!;
		private static readonly MethodInfo NodeToContainer = typeof(RichTextBlockView).GetMethod("NodeToContainerPosition", BindingFlags.Instance | BindingFlags.NonPublic)!;
		private static readonly MethodInfo SelectedText = typeof(RichTextBlock).GetMethod("GetSelectedText", BindingFlags.Instance | BindingFlags.NonPublic)!;
		private static readonly FieldInfo PageNodeField = typeof(RichTextBlockView).GetField("m_pPageNode", BindingFlags.Instance | BindingFlags.NonPublic)!;

		// Seeded documents: paragraphs (some empty) of runs (some empty), line breaks, InlineUIContainers, hyperlinks and
		// spans (some empty) nested up to 3 deep.
		private static RichTextBlock Generate(int seed, out List<Span> spans, out List<Run> runs)
		{
			var random = new Random(seed);
			var spanList = new List<Span>();
			var runList = new List<Run>();
			var rtb = new RichTextBlock { Width = 300, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };

			Run NewRun()
			{
				var run = new Run { Text = new string((char)('a' + random.Next(26)), random.Next(4) == 0 ? 0 : random.Next(1, 6)) };
				runList.Add(run);
				return run;
			}

			void Fill(InlineCollection inlines, int depth)
			{
				var count = random.Next(5);
				for (var i = 0; i < count; i++)
				{
					switch (random.Next(depth < 3 ? 7 : 4))
					{
						case 0:
						case 1:
							inlines.Add(NewRun());
							break;
						case 2:
							inlines.Add(new LineBreak());
							break;
						case 3:
							if (depth == 0)
							{
								inlines.Add(new InlineUIContainer { Child = new Border { Width = 6, Height = 6 } });
							}
							else
							{
								inlines.Add(NewRun());
							}
							break;
						case 4:
							var link = new Hyperlink();
							spanList.Add(link);
							for (var r = random.Next(3); r > 0; r--)
							{
								link.Inlines.Add(NewRun());
							}
							inlines.Add(link);
							break;
						default:
							Span span = random.Next(3) switch { 0 => new Bold(), 1 => new Italic(), _ => new Underline() };
							spanList.Add(span);
							Fill(span.Inlines, depth + 1);
							inlines.Add(span);
							break;
					}
				}
			}

			for (var p = random.Next(1, 12); p > 0; p--)
			{
				var paragraph = new Paragraph();
				if (random.Next(5) != 0)
				{
					Fill(paragraph.Inlines, 0);
				}
				rtb.Blocks.Add(paragraph);
			}

			spans = spanList;
			runs = runList;
			return rtb;
		}

		// Every lookup, at every position, character index and node position (and a few past each end), against the
		// reference; and the selected text of every range of positions in a few documents.
		private static void AssertSameAsReference(RichTextBlock rtb, string name, bool allRanges)
		{
			var view = rtb._pTextView!;
			var page = (PageNode)PageNodeField.GetValue(view)!;
			var reference = new Reference(rtb, page);
			uint C2N(uint position) => (uint)ContainerToNode.Invoke(view, new object[] { position })!;
			uint N2C(uint node, bool boundary, bool trailing) => (uint)NodeToContainer.Invoke(view, new object[] { node, boundary, trailing })!;

			var end = (int)(view.GetContentStartPosition() + view.GetContentLength());
			Assert.AreEqual(reference.ContentEnd(), end, $"[{name}] content end");
			for (var position = -2; position <= end + 3; position++)
			{
				Assert.AreEqual(reference.GetCharacterIndex(position), view.GetFlatCharacterIndex(position), $"[{name}] GetCharacterIndex({position})");
				if (position >= 0)
				{
					var p = (uint)position;
					Assert.AreEqual(reference.ContainerToNode(p), C2N(p), $"[{name}] ContainerToNode({position})");
					Assert.AreEqual(reference.IsAtInsertionPosition(p), view.IsAtInsertionPosition(p), $"[{name}] IsAtInsertionPosition({position})");
					foreach (var gravity in new[] { TextGravity.LineForwardCharacterForward, TextGravity.LineForwardCharacterBackward })
					{
						Assert.AreEqual(reference.ContainsPosition(p, gravity), view.ContainsPosition(p, gravity), $"[{name}] ContainsPosition({position}, {gravity})");
						Assert.AreEqual(reference.ContainsPosition(p, gravity) && reference.IsAtInsertionPosition(p), view.IsContainedInsertionPosition(p, gravity), $"[{name}] IsContainedInsertionPosition({position}, {gravity})");
						Assert.AreSame(reference.GetUIScopeForPosition(p, gravity), view.GetUIScopeForPosition(p, gravity), $"[{name}] GetUIScopeForPosition({position}, {gravity})");
						var expected = reference.TextPositionToPixelPosition(p, gravity);
						view.TextPositionToPixelPosition(p, gravity, out var pixelOffset, out _, out _, out var lineTop, out var lineHeight, out _, out _);
						Assert.AreEqual(expected, (pixelOffset, lineTop, lineHeight), $"[{name}] TextPositionToPixelPosition({position}, {gravity})");
					}
				}
			}

			// The public path to the same pixel positions: a TextPointer's character rectangle, at the content's ends and at
			// a sample of offsets.
			var pointers = new List<TextPointer> { rtb.ContentStart!, rtb.ContentEnd! };
			for (var offset = 0; offset <= end; offset += Math.Max(1, end / 8))
			{
				if (rtb.ContentStart!.GetPositionAtOffset(offset, LogicalDirection.Forward) is { } pointer)
				{
					pointers.Add(pointer);
				}
			}
			foreach (var pointer in pointers)
			{
				foreach (var (direction, gravity) in new[] { (LogicalDirection.Forward, TextGravity.LineForwardCharacterForward), (LogicalDirection.Backward, TextGravity.LineForwardCharacterBackward) })
				{
					var p = (uint)pointer.Offset;
					var expected = default(Rect);
					if (reference.ContainsPosition(p, gravity))
					{
						var (x, y, height) = reference.TextPositionToPixelPosition(p, gravity);
						expected = new Rect(x, y, 0, height);
					}
					Assert.AreEqual(expected, pointer.GetCharacterRect(direction), $"[{name}] GetCharacterRect at {pointer.Offset}, {direction}");
				}
			}

			var chars = rtb.GetPlainText().Length;
			for (var index = -2; index <= chars + 3; index++)
			{
				Assert.AreEqual(reference.GetAdjustedPosition(index), view.GetFlatAdjustedPosition(index), $"[{name}] GetAdjustedPosition({index})");
			}

			var nodeEnd = (int)(page.GetStartPosition() + page.GetContentLength());
			for (var node = 0; node <= nodeEnd + 3; node++)
			{
				foreach (var (boundary, trailing) in new[] { (false, false), (true, false), (false, true) })
				{
					Assert.AreEqual(reference.NodeToContainer((uint)node, boundary, trailing), N2C((uint)node, boundary, trailing), $"[{name}] NodeToContainer({node}, boundary {boundary}, trailing {trailing})");
				}
			}

			var step = allRanges ? 1 : Math.Max(1, chars / 6);
			for (var start = 0; start <= chars + 1; start += step)
			{
				for (var stop = start; stop <= chars + 2; stop++)
				{
					Assert.AreEqual(reference.GetSelectedText(start, stop), (string)SelectedText.Invoke(rtb, new object[] { start, stop })!, $"[{name}] GetSelectedText({start}, {stop})");
				}
			}
		}

		// Content that ends in a line break: the content's end then maps to the node before the page's end.
		[TestMethod]
		public async Task When_Content_Ends_In_A_Line_Break_Then_Lookups_Equal_The_Reference()
		{
			var shapes = new Func<Paragraph[]>[]
			{
				() => new[] { Make(new Run { Text = "a" }, new LineBreak()) },
				() => new[] { Make(new Run { Text = "ab" }), Make(new LineBreak()) },
				() => new[] { Make(new Run { Text = "a" }, new LineBreak(), new LineBreak()) },
				() => new[] { Make(new Run { Text = "a" }, new LineBreak(), new InlineUIContainer { Child = new Border { Width = 6, Height = 6 } }) },
				() => new[] { Make(new Run { Text = "a" }, Nest(new Run { Text = "b" }, new LineBreak())) },
				() => new[] { Make(new LineBreak()) },
			};

			static Paragraph Make(params Inline[] inlines)
			{
				var paragraph = new Paragraph();
				foreach (var inline in inlines)
				{
					paragraph.Inlines.Add(inline);
				}
				return paragraph;
			}

			static Span Nest(params Inline[] inlines)
			{
				var bold = new Bold();
				foreach (var inline in inlines)
				{
					bold.Inlines.Add(inline);
				}
				return bold;
			}

			for (var i = 0; i < shapes.Length; i++)
			{
				var SUT = new RichTextBlock { Width = 300 };
				foreach (var paragraph in shapes[i]())
				{
					SUT.Blocks.Add(paragraph);
				}
				await UITestHelper.Load(SUT, x => x.IsLoaded);
				AssertSameAsReference(SUT, $"shape {i}", allRanges: true);
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[Timeout(600_000)]
		public async Task When_Generated_Documents_Then_Lookups_Equal_The_Reference()
		{
			for (var seed = 0; seed < 60; seed++)
			{
				var SUT = Generate(seed, out _, out _);
				await UITestHelper.Load(SUT, x => x.IsLoaded);
				AssertSameAsReference(SUT, $"seed {seed}", allRanges: seed < 10);
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// After each kind of edit, at each depth, the totals the walks skip by follow.
		[TestMethod]
		[Timeout(600_000)]
		public async Task When_Edited_Then_Lookups_Equal_The_Reference()
		{
			for (var seed = 100; seed < 116; seed++)
			{
				var SUT = Generate(seed, out var spans, out var runs);
				await UITestHelper.Load(SUT, x => x.IsLoaded);
				AssertSameAsReference(SUT, $"seed {seed}", allRanges: false);
				var random = new Random(seed);

				var edits = new List<(string name, Action edit)>
				{
					("a run's text", () => { if (runs.Count > 0) { runs[random.Next(runs.Count)].Text = "edited text"; } }),
					("a run's text emptied", () => { if (runs.Count > 0) { runs[random.Next(runs.Count)].Text = ""; } }),
					("a run added to a span", () => { if (spans.Count > 0) { spans[random.Next(spans.Count)].Inlines.Add(new Run { Text = "added" }); } }),
					("a line break added to a span", () => { if (spans.Count > 0 && spans[random.Next(spans.Count)] is { } span && span is not Hyperlink) { span.Inlines.Insert(0, new LineBreak()); } }),
					("a span's first inline removed", () => { if (spans.Count > 0 && spans[random.Next(spans.Count)] is { Inlines.Count: > 0 } span) { span.Inlines.RemoveAt(0); } }),
					("a span's inline replaced", () => { if (spans.Count > 0 && spans[random.Next(spans.Count)] is { Inlines.Count: > 0 } span) { span.Inlines[0] = new Run { Text = "replacement" }; } }),
					("a span cleared", () => { if (spans.Count > 0) { spans[random.Next(spans.Count)].Inlines.Clear(); } }),
					("a nested span added", () => { if (spans.Count > 0 && spans[random.Next(spans.Count)] is { } span && span is not Hyperlink) { var bold = new Bold(); bold.Inlines.Add(new Run { Text = "nested" }); span.Inlines.Add(bold); spans.Add(bold); } }),
					("a paragraph's inline UI container added", () => { if (SUT.Blocks[random.Next(SUT.Blocks.Count)] is Paragraph p) { p.Inlines.Add(new InlineUIContainer { Child = new Border { Width = 6, Height = 6 } }); } }),
					("a paragraph's first inline removed", () => { if (SUT.Blocks[random.Next(SUT.Blocks.Count)] is Paragraph { Inlines.Count: > 0 } p) { p.Inlines.RemoveAt(0); } }),
					("a paragraph added", () => { var p = new Paragraph(); p.Inlines.Add(new Run { Text = "new paragraph" }); SUT.Blocks.Insert(random.Next(SUT.Blocks.Count + 1), p); }),
					("a paragraph removed", () => { if (SUT.Blocks.Count > 1) { SUT.Blocks.RemoveAt(random.Next(SUT.Blocks.Count)); } }),
				};

				foreach (var (name, edit) in edits)
				{
					edit();
					await WindowHelper.WaitForIdle();
					AssertSameAsReference(SUT, $"seed {seed}, after {name}", allRanges: false);
				}

				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// Through a chain of overflows the linked view asks each element's view in turn; the answers, and each
		// overflow's content bounds, equal the reference.
		[TestMethod]
		[Timeout(600_000)]
		public async Task When_Overflowing_Then_Lookups_Equal_The_Reference()
		{
			for (var seed = 200; seed < 206; seed++)
			{
				var SUT = Generate(seed, out _, out _);
				var probe = Generate(seed, out _, out _);
				await UITestHelper.Load(probe, x => x.IsLoaded);
				var height = Math.Max(20, Math.Ceiling(probe.ActualHeight / 4));
				WindowHelper.WindowContent = null;

				SUT.Height = height;
				var panel = new StackPanel();
				panel.Children.Add(SUT);
				var overflows = new List<RichTextBlockOverflow>();
				for (var i = 0; i < 4; i++)
				{
					var overflow = new RichTextBlockOverflow { Width = 300, Height = i == 3 ? double.NaN : height };
					if (i == 0)
					{
						SUT.OverflowContentTarget = overflow;
					}
					else
					{
						overflows[i - 1].OverflowContentTarget = overflow;
					}
					overflows.Add(overflow);
					panel.Children.Add(overflow);
				}
				await UITestHelper.Load(panel, x => x.IsLoaded);
				await WindowHelper.WaitForIdle();

				var views = new List<RichTextBlockView> { SUT._pTextView! };
				foreach (var overflow in overflows)
				{
					if (overflow.GetSingleElementTextView() is { } view)
					{
						views.Add(view);
					}
				}
				var references = views.ConvertAll(view => new Reference(SUT, (PageNode)PageNodeField.GetValue(view)!));
				var linked = SUT.GetTextView()!;
				var name = $"seed {seed}, {views.Count} views";

				foreach (var overflow in overflows)
				{
					Assert.AreEqual(overflow.GetContentStartPosition() + overflow.GetContentLength(), overflow.GetContentEndPosition(), $"[{name}] an overflow's content end");
				}

				var end = (int)(views[0].GetContentStartPosition() + linked.GetContentLength());
				for (var position = 0; position <= end + 3; position++)
				{
					var p = (uint)position;
					foreach (var gravity in new[] { TextGravity.LineForwardCharacterForward, TextGravity.LineForwardCharacterBackward })
					{
						var contains = references.Exists(r => r.ContainsPosition(p, gravity));
						Assert.AreEqual(contains, linked.ContainsPosition(p, gravity), $"[{name}] ContainsPosition({position}, {gravity})");
						var holder = references.Find(r => r.ContainsPosition(p, gravity));
						Assert.AreSame(holder?.GetUIScopeForPosition(p, gravity), linked.GetUIScopeForPosition(p, gravity), $"[{name}] GetUIScopeForPosition({position}, {gravity})");
						var insertionHolder = references.Find(r => r.ContainsPosition(p, TextGravity.LineForwardCharacterForward));
						var atInsertion = insertionHolder?.IsAtInsertionPosition(p) ?? false;
						Assert.AreEqual(atInsertion, linked.IsAtInsertionPosition(p), $"[{name}] IsAtInsertionPosition({position})");
						Assert.AreEqual(contains && atInsertion, linked.IsContainedInsertionPosition(p, gravity), $"[{name}] IsContainedInsertionPosition({position}, {gravity})");
					}
				}

				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// A lookup at the end of 2,000 paragraphs visits the inlines of the last paragraph only.
		[TestMethod]
		public async Task When_Looking_Up_The_End_Then_Only_The_Last_Paragraph_Is_Visited()
		{
			var SUT = new RichTextBlock { Width = 400, TextWrapping = TextWrapping.Wrap };
			for (var i = 0; i < 2_000; i++)
			{
				var paragraph = new Paragraph();
				var bold = new Bold();
				bold.Inlines.Add(new Run { Text = "bold" });
				paragraph.Inlines.Add(bold);
				paragraph.Inlines.Add(new Run { Text = $" paragraph {i}" });
				paragraph.Inlines.Add(new LineBreak());
				paragraph.Inlines.Add(new Run { Text = "end" });
				SUT.Blocks.Add(paragraph);
			}
			await UITestHelper.Load(new ScrollViewer { Height = 300, Content = SUT });
			var view = SUT._pTextView!;
			var end = (int)(view.GetContentStartPosition() + view.GetContentLength());
			var chars = SUT.GetPlainText().Length;

			foreach (var (name, lookup) in new (string, Action)[]
			{
				("GetCharacterIndex", () => view.GetCharacterIndex(end - 3)),
				("GetAdjustedPosition", () => view.GetAdjustedPosition(chars - 4)),
				("ContainsPosition", () => view.ContainsPosition((uint)end - 3, TextGravity.LineForwardCharacterForward)),
			})
			{
				var before = TextBlockViewHelpers.InlinesVisited;
				lookup();
				var visited = TextBlockViewHelpers.InlinesVisited - before;
				// The last paragraph has 5 inlines (the bold span's run included); a lookup may visit it a few times.
				Assert.IsTrue(visited <= 20, $"{name} at the end visits {visited} inlines");
			}
		}

		// The walks as they were before they skipped by totals: every inline before the target is visited.
		private sealed class Reference
		{
			private const int PlaceHolder = 2;
			private readonly RichTextBlock _owner;
			private readonly PageNode _page;

			public Reference(RichTextBlock owner, PageNode page)
			{
				_owner = owner;
				_page = page;
			}

			private static int Positions(Inline inline)
			{
				inline.GetPositionCount(out var count);
				return (int)count;
			}

			private static int TextLength(InlineCollection inlines)
			{
				var length = 0;
				for (var i = 0; i < inlines.Count; i++)
				{
					length += inlines[i] switch
					{
						Run run => (run.Text ?? "").Length,
						LineBreak => 1,
						Span span => TextLength(span.Inlines),
						_ => 0,
					};
				}
				return length;
			}

			private static bool EndsWithLineBreak(InlineCollection inlines, ref int charCount, out bool found)
			{
				for (var i = 0; i < inlines.Count; i++)
				{
					switch (inlines[i])
					{
						case Run run:
							var length = (run.Text ?? "").Length;
							if (charCount <= length)
							{
								found = true;
								return false;
							}
							charCount -= length;
							break;
						case LineBreak:
							if (charCount <= 1)
							{
								found = true;
								return true;
							}
							charCount -= 1;
							break;
						case InlineUIContainer:
							if (charCount <= 0)
							{
								found = true;
								return false;
							}
							break;
						case Span span:
							var result = EndsWithLineBreak(span.Inlines, ref charCount, out found);
							if (found)
							{
								return result;
							}
							break;
					}
				}
				found = false;
				return false;
			}

			private static bool AdjustPositionByCharacterCount(InlineCollection inlines, ref int charCount, ref int adjustedPosition)
			{
				for (var index = 0; index < inlines.Count; index++)
				{
					var inl = inlines[index];
					var length = Positions(inl);
					if (inl is Run or LineBreak)
					{
						if (charCount == 0)
						{
							adjustedPosition += PlaceHolder;
							return true;
						}
						else if (charCount < length - PlaceHolder)
						{
							adjustedPosition += charCount + PlaceHolder;
							return true;
						}
						else
						{
							charCount -= length - PlaceHolder;
							if (inl is LineBreak)
							{
								charCount -= 1;
							}
							adjustedPosition += length;
						}
					}
					else if (inl is InlineUIContainer)
					{
						adjustedPosition += length;
					}
					else
					{
						adjustedPosition += 1;
						if (AdjustPositionByCharacterCount(((Span)inl).Inlines, ref charCount, ref adjustedPosition))
						{
							return true;
						}
						adjustedPosition += 1;
					}
				}

				inlines.GetPositionCount(out var total);
				return charCount == 0 && adjustedPosition == (int)total - PlaceHolder;
			}

			private static bool AdjustCharacterIndexByPosition(InlineCollection inlines, ref int charCount, ref int position)
			{
				for (var index = 0; index < inlines.Count; index++)
				{
					var inl = inlines[index];
					var length = Positions(inl);
					if (inl is Run or LineBreak)
					{
						if (position <= PlaceHolder)
						{
							return true;
						}
						else if (position <= length)
						{
							charCount += position - PlaceHolder;
							return true;
						}
						else
						{
							position -= length;
							charCount += length - PlaceHolder;
							if (inl is LineBreak)
							{
								charCount += 1;
							}
						}
					}
					else if (inl is InlineUIContainer)
					{
						position -= length;
					}
					else
					{
						position -= 1;
						if (AdjustCharacterIndexByPosition(((Span)inl).Inlines, ref charCount, ref position))
						{
							return true;
						}
						position -= 1;
					}
				}
				return false;
			}

			private bool TransformPositionToPage(uint position, out uint local)
			{
				var node = ContainerToNode(position);
				var start = _page.GetStartPosition();
				if (node >= start && node - start < _page.GetContentLength())
				{
					local = node - start;
					return true;
				}
				local = 0;
				return false;
			}

			private TextGravity AtTheEnd(uint position, TextGravity gravity)
				=> position == ContentEnd() && _page.GetBreak() == null && !gravity.HasFlag(TextGravity.CharacterBackward)
					? TextGravity.LineForwardCharacterBackward
					: gravity;

			private static uint Before(uint position, TextGravity gravity)
				=> gravity.HasFlag(TextGravity.CharacterBackward) && position > 0 ? position - 1 : position;

			private bool IsLaidOut => !_page.IsMeasureDirty() && !_page.IsArrangeDirty();

			public bool ContainsPosition(uint position, TextGravity gravity)
				=> IsLaidOut && TransformPositionToPage(Before(position, AtTheEnd(position, gravity)), out _);

			public bool IsAtInsertionPosition(uint position)
				=> IsLaidOut && TransformPositionToPage(position, out var local) && _page.IsAtInsertionPosition(local);

			public FrameworkElement? GetUIScopeForPosition(uint position, TextGravity gravity)
				=> IsLaidOut && TransformPositionToPage(Before(position, AtTheEnd(position, gravity)), out _) ? _page.GetPageOwner() : null;

			public (float pixelOffset, float lineTop, float lineHeight) TextPositionToPixelPosition(uint position, TextGravity eGravity)
			{
				var gravity = AtTheEnd(position, eGravity);
				var bounds = new List<TextBounds>();
				if (IsLaidOut && TransformPositionToPage(Before(position, gravity), out var local))
				{
					_page.GetTextBounds(local, 1, bounds);
					if (bounds.Count > 0)
					{
						var x = (float)bounds[0].Rect.X;
						var backward = gravity.HasFlag(TextGravity.CharacterBackward);
						if ((backward && bounds[0].FlowDirection == _page.GetFlowDirection()) || (!backward && bounds[0].FlowDirection != _page.GetFlowDirection()))
						{
							x += (float)bounds[0].Rect.Width;
						}
						return (x, (float)bounds[0].Rect.Y, (float)bounds[0].Rect.Height);
					}
				}
				return (0, 0, 0);
			}

			public int ContentEnd() => (int)NodeToContainer(_page.GetStartPosition() + _page.GetContentLength(), true);

			public int GetAdjustedPosition(int charIndex)
			{
				var charCount = charIndex;
				var adjusted = 0;
				var blockStart = (int)NodeToContainer(_page.GetStartPosition(), true);
				var blockEnd = ContentEnd();
				if (charIndex < 0)
				{
					adjusted = PlaceHolder;
				}
				else
				{
					var previous = false;
					foreach (var block in _owner.Blocks)
					{
						if (block is not Paragraph paragraph)
						{
							continue;
						}
						if (previous)
						{
							adjusted += PlaceHolder;
							charCount -= RichTextBlockView.InterParagraphSeparatorLength;
						}
						if (AdjustPositionByCharacterCount(paragraph.Inlines, ref charCount, ref adjusted))
						{
							break;
						}
						previous = true;
					}
				}
				return Math.Min(Math.Max(adjusted, blockStart), blockEnd);
			}

			public int GetCharacterIndex(int position)
			{
				var adjusted = position;
				var charIndex = 0;
				if (position >= 0)
				{
					var previous = false;
					foreach (var block in _owner.Blocks)
					{
						if (block is not Paragraph paragraph)
						{
							continue;
						}
						if (previous)
						{
							adjusted -= PlaceHolder;
							charIndex += RichTextBlockView.InterParagraphSeparatorLength;
						}
						if (AdjustCharacterIndexByPosition(paragraph.Inlines, ref charIndex, ref adjusted))
						{
							break;
						}
						previous = true;
					}
				}
				return charIndex;
			}

			public uint ContainerToNode(uint position)
			{
				var remaining = (int)position;
				var node = 0;
				var previous = false;
				foreach (var block in _owner.Blocks)
				{
					if (block is not Paragraph paragraph)
					{
						continue;
					}
					if (previous)
					{
						remaining -= PlaceHolder;
					}
					var charCount = 0;
					if (AdjustCharacterIndexByPosition(paragraph.Inlines, ref charCount, ref remaining))
					{
						return (uint)(node + charCount);
					}
					node += Math.Max(charCount, 1);
					previous = true;
				}
				return (uint)node;
			}

			public uint NodeToContainer(uint nodePosition, bool isPageBoundary, bool trailing = false)
			{
				var blocks = _owner.Blocks;
				var remaining = (int)nodePosition;
				var paragraphStart = 0;
				for (var i = 0; i < blocks.Count; i++)
				{
					if (blocks[i] is not Paragraph paragraph)
					{
						continue;
					}
					if (remaining == 0 && isPageBoundary)
					{
						return (uint)paragraphStart;
					}
					var textLength = TextLength(paragraph.Inlines);
					var nodeLength = Math.Max(textLength, 1);
					if (remaining < nodeLength || (remaining == nodeLength && (trailing || i == blocks.Count - 1)))
					{
						var charCount = Math.Min(remaining, textLength);
						var position = 0;
						var lineBreakCount = charCount;
						if (trailing && charCount > 0 && !EndsWithLineBreak(paragraph.Inlines, ref lineBreakCount, out _))
						{
							charCount--;
							AdjustPositionByCharacterCount(paragraph.Inlines, ref charCount, ref position);
							return (uint)(paragraphStart + position + 1);
						}
						AdjustPositionByCharacterCount(paragraph.Inlines, ref charCount, ref position);
						return (uint)(paragraphStart + position);
					}
					remaining -= nodeLength;
					paragraph.GetPositionCount(out var paragraphPositions);
					paragraphStart += (int)paragraphPositions;
				}
				return (uint)paragraphStart;
			}

			public string GetSelectedText(int start, int end)
			{
				var builder = new StringBuilder();
				var flatIndex = 0;

				void AppendText(string text, int flatLength)
				{
					if (flatLength == text.Length)
					{
						var from = Math.Max(start, flatIndex) - flatIndex;
						var to = Math.Min(end, flatIndex + flatLength) - flatIndex;
						if (from < to)
						{
							builder.Append(text, from, to - from);
						}
					}
					else if (start <= flatIndex && flatIndex < end)
					{
						builder.Append(text);
					}
					flatIndex += flatLength;
				}

				void AppendInline(Inline inline)
				{
					switch (inline)
					{
						case Run run:
							var text = run.Text ?? string.Empty;
							AppendText(text, text.Length);
							break;
						case LineBreak:
							AppendText("\r\n", 1);
							break;
						case Span span:
							foreach (var child in span.Inlines)
							{
								AppendInline(child);
							}
							break;
					}
				}

				foreach (var block in _owner.Blocks)
				{
					if (block is Paragraph paragraph)
					{
						foreach (var inline in paragraph.Inlines)
						{
							AppendInline(inline);
						}
						AppendText("\r\n", 2);
					}
				}
				return builder.ToString();
			}
		}
	}
}
