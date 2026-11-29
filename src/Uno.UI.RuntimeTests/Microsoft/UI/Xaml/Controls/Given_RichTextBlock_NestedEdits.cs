using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// Edits inside a span nested in a paragraph, after the paragraph was laid out.
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlock_NestedEdits
	{
		private static (RichTextBlock rtb, Span inner) Create()
		{
			var inner = new Italic();
			inner.Inlines.Add(new Run { Text = "ab" });
			var outer = new Bold();
			outer.Inlines.Add(inner);
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "x" });
			paragraph.Inlines.Add(outer);
			var rtb = new RichTextBlock();
			rtb.Blocks.Add(paragraph);
			return (rtb, inner);
		}

		[TestMethod]
		public async Task When_Run_Added_To_Nested_Span_Then_It_Is_Shown_And_Selected()
		{
			var (SUT, inner) = Create();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();
			var width = SUT.ActualWidth;

			inner.Inlines.Add(new Run { Text = "cdefgh" });
			// WinUI can lay the edit out only some frames later.
			await WindowHelper.WaitFor(() => SUT.ActualWidth > width + 10, timeoutMS: 5000, message: $"The added run widens the text from {width}");

			SUT.SelectAll();
			Assert.AreEqual("xabcdefgh", SUT.SelectedText);
		}

		[TestMethod]
		public async Task When_Run_Removed_From_Nested_Span_Then_It_Is_Gone()
		{
			var (SUT, inner) = Create();
			inner.Inlines.Add(new Run { Text = "cdefgh" });
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();
			var width = SUT.ActualWidth;

			inner.Inlines.RemoveAt(1);
			await WindowHelper.WaitFor(() => SUT.ActualWidth < width - 10, timeoutMS: 5000, message: $"The removed run narrows the text from {width}");

			SUT.SelectAll();
			Assert.AreEqual("xab", SUT.SelectedText);
		}

#if HAS_UNO
		// The positions a view maps follow the edit too.
		[TestMethod]
		public async Task When_Run_Added_To_Nested_Span_Then_Positions_Follow()
		{
			var (SUT, inner) = Create();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();
			var view = SUT._pTextView!;
			var length = view.GetContentLength();

			inner.Inlines.Add(new Run { Text = "cd" });
			await WindowHelper.WaitForIdle();
			view = SUT._pTextView!;

			Assert.AreEqual(length + 4, view.GetContentLength(), "A run of two characters adds four positions");
			var end = (int)(view.GetContentStartPosition() + view.GetContentLength());
			Assert.AreEqual(5, view.GetCharacterIndex(end), "The content ends after five characters");
			Assert.AreEqual("xabcd", SUT.GetPlainText().TrimEnd());
		}
#endif
	}
}
