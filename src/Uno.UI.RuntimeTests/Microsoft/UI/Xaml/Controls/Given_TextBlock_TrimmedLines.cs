using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// A TextBlock 200 wide, without wrapping, whose text has hard line breaks: IsTextTrimmed is true whenever any line is trimmed.
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextBlock_TrimmedLines
	{
		private const string Long = "This first line is much too long to fit in the block";
		private const string Short = "Short";

		[TestMethod]
		[DataRow("text, short then long")]
		[DataRow("text, long then long")]
		[DataRow("one Run with a line break")]
		[DataRow("Run, LineBreak, Run")]
		[DataRow("text, CharacterSpacing 1")]
		public Task When_A_Line_Is_Trimmed_Then_IsTextTrimmed_Is_True(string content) => AssertTrimmed(content);

		// Differs from WinUI on purpose: WinUI reports false when only a line before the last one is trimmed in a plain Text (its
		// DirectWrite path looks at the last line only), while it reports true for the same text as Inlines.
		// https://github.com/microsoft/microsoft-ui-xaml/issues/12973
		[TestMethod]
		[DataRow("text, long then short")]
		[DataRow("text with CRLF, long then short")]
		[DataRow("text, long then short, WordEllipsis")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public Task When_Only_A_Line_Before_The_Last_Is_Trimmed_Then_IsTextTrimmed_Is_True(string content) => AssertTrimmed(content);

		private static async Task AssertTrimmed(string content)
		{
			var textBlock = new TextBlock
			{
				Width = 200,
				FontSize = 14,
				TextWrapping = TextWrapping.NoWrap,
				TextTrimming = content.EndsWith("WordEllipsis") ? TextTrimming.WordEllipsis : TextTrimming.CharacterEllipsis,
				HorizontalAlignment = HorizontalAlignment.Left,
			};

			switch (content)
			{
				case "text, long then short":
				case "text, long then short, WordEllipsis":
					textBlock.Text = Long + "\n" + Short;
					break;
				case "text with CRLF, long then short":
					textBlock.Text = Long + "\r\n" + Short;
					break;
				case "text, short then long":
					textBlock.Text = Short + "\n" + Long;
					break;
				case "text, long then long":
					textBlock.Text = Long + "\n" + Long;
					break;
				case "one Run with a line break":
					textBlock.Inlines.Add(new Run { Text = Long + "\n" + Short });
					break;
				case "Run, LineBreak, Run":
					textBlock.Inlines.Add(new Run { Text = Long });
					textBlock.Inlines.Add(new LineBreak());
					textBlock.Inlines.Add(new Run { Text = Short });
					break;
				case "text, CharacterSpacing 1":
					textBlock.Text = Long + "\n" + Short;
					textBlock.CharacterSpacing = 1;
					break;
			}

			// Test setup: the long line is wider than the block, and the short one narrower.
			var longLine = new TextBlock { Text = Long, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Left };
			var shortLine = new TextBlock { Text = Short, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Left };
			await UITestHelper.Load(new StackPanel { Children = { textBlock, longLine, shortLine } });
			Assert.IsTrue(longLine.ActualWidth > 240 && shortLine.ActualWidth < 180, $"Test setup: long {longLine.ActualWidth}, short {shortLine.ActualWidth}");

			Assert.IsTrue(textBlock.IsTextTrimmed, $"{content}: IsTextTrimmed");
		}
	}
}
