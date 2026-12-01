#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_RichEditBox
{
	// The control's CharacterSpacing reaches every block of a document laid out in blocks, set before the document is
	// laid out or after, as it reaches a whole layout.
	[TestMethod]
	[DataRow("plain", false)]
	[DataRow("plain", true)]
	[DataRow("right to left", true)]
	public async Task When_CharacterSpacing_Then_Blocks_Answer_As_Whole(string kind, bool afterLayout)
	{
		var (text, configure) = BlockDocument(kind, 2600);
		await Windows_UI_Xaml_Documents.Given_UnicodeTextOptions.WaitForFonts(new Inline[] { new Run { Text = text } }, 480);
		try
		{
			await AssertBlocksAnswerAsWhole(
				$"{kind}, spacing set {(afterLayout ? "after" : "before")} layout",
				64,
				text,
				editor =>
				{
					configure?.Invoke(editor);
					if (!afterLayout)
					{
						editor.CharacterSpacing = 300;
					}
				},
				async (editor, entries) =>
				{
					var before = RebLayoutSnapshot(editor);
					if (afterLayout)
					{
						editor.CharacterSpacing = 300;
						await WindowHelper.WaitForIdle();
					}

					var values = RebLayoutSnapshot(editor);
					// 300/1000 em at 14 pixels: 4.2 pixels, 3.15 points.
					Assert.AreEqual(3.15f, editor.Document.GetRange(0, editor.Document.TextLength).CharacterFormat.Spacing, 0.0001f);
					if (afterLayout)
					{
						CollectionAssert.AreNotEqual(before, values, "the spacing moved the text");
					}

					values.AddRange(RebDrawSnapshot(editor, entries[1].Start, (entries[1].Start - 20, 60)));
					return values;
				});
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
