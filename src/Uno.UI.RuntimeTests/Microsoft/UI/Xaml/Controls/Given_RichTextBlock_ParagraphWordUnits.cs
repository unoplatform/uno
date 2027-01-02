using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// The Text pattern's word units in the paragraphs after the first, as native WinUI gives them.
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlock_ParagraphWordUnits
	{
		private static RichTextBlock Create(bool rightToLeft, params Inline[][] paragraphs)
		{
			var rtb = new RichTextBlock { Width = 300 };
			if (rightToLeft)
			{
				rtb.FlowDirection = FlowDirection.RightToLeft;
			}

			foreach (var inlines in paragraphs)
			{
				var paragraph = new Paragraph();
				foreach (var inline in inlines)
				{
					paragraph.Inlines.Add(inline);
				}

				rtb.Blocks.Add(paragraph);
			}

			return rtb;
		}

		private static async Task<string> GetWords(RichTextBlock rtb)
		{
			WindowHelper.WindowContent = rtb;
			await WindowHelper.WaitForLoaded(rtb);
			await WindowHelper.WaitForIdle();

			var provider = (ITextProvider)FrameworkElementAutomationPeer.CreatePeerForElement(rtb)!.GetPattern(PatternInterface.Text)!;
			var range = provider.DocumentRange;
			range.ExpandToEnclosingUnit(TextUnit.Word);
			var words = new List<string>();
			for (var i = 0; i < 10; i++)
			{
				words.Add(range.GetText(-1).Replace("\r\n", "|"));
				if (range.Move(TextUnit.Word, 1) == 0)
				{
					break;
				}
			}

			return string.Join(" ", words);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26923")]
		public async Task When_Words_Follow_Paragraphs()
		{
			try
			{
				var two = Create(false, new Inline[] { new Run { Text = "First" } }, new Inline[] { new Run { Text = "Wonderful sunny" } });
				Assert.AreEqual("First | Wonderful  sunny", await GetWords(two));

				var three = Create(false, new Inline[] { new Run { Text = "First" } }, new Inline[] { new Run { Text = "Middle" } }, new Inline[] { new Run { Text = "Wonderful sunny" } });
				Assert.AreEqual("First | Middle | Wonderful  sunny", await GetWords(three));

				var lineBreak = Create(false, new Inline[] { new Run { Text = "First" } }, new Inline[] { new LineBreak() }, new Inline[] { new Run { Text = "Wonderful sunny" } });
				Assert.AreEqual("First | | | Wonderful  sunny", await GetWords(lineBreak));

				var bold = new Bold();
				bold.Inlines.Add(new Run { Text = "Nested" });
				var span = new Span();
				span.Inlines.Add(bold);
				var nested = Create(false, new Inline[] { span, new Run { Text = " x" } }, new Inline[] { new Run { Text = "Wonderful sunny" } });
				Assert.AreEqual("Nested  x | Wonderful  sunny", await GetWords(nested));

				var rightToLeft = Create(true, new Inline[] { new Run { Text = "שלום" } }, new Inline[] { new Run { Text = "עולם יפה" } });
				Assert.AreEqual("שלום | עולם  יפה", await GetWords(rightToLeft));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
	}
}
