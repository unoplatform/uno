#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.ApplicationModel.DataTransfer;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_RichEditBox
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26853")]
	[DataRow("a\rb", TextGetOptions.None, "a\rb\r")]
	[DataRow("a\rb", TextGetOptions.AllowFinalEop, "a\rb\r")]
	[DataRow("a\rb", TextGetOptions.AdjustCrlf, "a\rb")]
	[DataRow("a\rb", TextGetOptions.AdjustCrlf | TextGetOptions.AllowFinalEop, "a\rb\r")]
	[DataRow("a\rb", TextGetOptions.UseObjectText, "a\rb")]
	[DataRow("a\rb", TextGetOptions.IncludeNumbering, "a\rb")]
	[DataRow("a\rb", TextGetOptions.NoHidden, "a\rb")]
	[DataRow("", TextGetOptions.None, "\r")]
	[DataRow("", TextGetOptions.AdjustCrlf, "")]
	[DataRow("a\vb", TextGetOptions.None, "a\vb\r")]
	[DataRow("a\vb", TextGetOptions.AdjustCrlf, "a\vb")]
	[DataRow("a\vb", TextGetOptions.UseCrlf, "a\r\nb")]
	[DataRow("a\vb", TextGetOptions.UseLf, "a\nb")]
	public void When_GetText_Has_Options_Then_Final_Eop_And_Line_Breaks_Match_WinUI(string text, TextGetOptions options, string expected)
	{
		var document = new RichEditBox().Document;
		document.SetText(TextSetOptions.None, text);

		Assert.AreEqual(expected, GetTomText(document, options));

		var story = document.GetRange(0, 0);
		story.SetRange(0, story.StoryLength);
		story.GetText(options, out var rangeText);
		Assert.AreEqual(expected, rangeText);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26853")]
	// \line is a line break (\v); \u10? after \par is kept as is, so later runs must stay aligned.
	[DataRow(@"{\rtf1 a\par\line{\b b}c}", "a\r\vbc\r", false)]
	[DataRow(@"{\rtf1 a\par\line{\b b}c}", "a\r\vbc\r", true)]
	[DataRow(@"{\rtf1 a\par\u10?{\b b}c}", "a\r\nbc\r", false)]
	[DataRow(@"{\rtf1 a\par\u10?{\b b}c}", "a\r\nbc\r", true)]
	public void When_Rtf_Has_Line_Breaks_Then_Text_And_Formatting_Match_WinUI(string rtf, string expected, bool useSelection)
	{
		var document = new RichEditBox().Document;
		if (useSelection)
		{
			document.Selection.SetText(TextSetOptions.FormatRtf, rtf);
		}
		else
		{
			document.SetText(TextSetOptions.FormatRtf, rtf);
		}

		var text = GetTomText(document, TextGetOptions.None);
		Assert.AreEqual(expected, text);
		var b = text.IndexOf('b');
		var c = text.IndexOf('c');
		Assert.AreEqual(FormatEffect.On, document.GetRange(b, b + 1).CharacterFormat.Bold);
		Assert.AreEqual(FormatEffect.Off, document.GetRange(c, c + 1).CharacterFormat.Bold);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26853")]
	public void When_Line_Break_Is_Exported_To_Rtf_Then_It_Is_A_Line_Control_Word()
	{
		var document = new RichEditBox().Document;
		document.SetText(TextSetOptions.None, "a\vb");

		var rtf = GetTomText(document, TextGetOptions.FormatRtf);
		Assert.Contains(@"\line", rtf);

		var target = new RichEditBox().Document;
		target.SetText(TextSetOptions.FormatRtf, rtf);
		Assert.StartsWith("a\vb", GetTomText(target, TextGetOptions.None));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26853")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm | RuntimeTestPlatforms.TvOS)]
	[PlatformSensitive]
	public async Task When_Copied_Then_Plain_Text_Uses_Crlf()
	{
		var SUT = new RichEditBox();
		try
		{
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			SUT.Document.SetText(TextSetOptions.None, "a\rb\vc");
			SUT.Document.Selection.SetRange(0, SUT.Document.Selection.StoryLength);

			SUT.Document.Selection.Copy();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("a\r\nb\r\nc", await Clipboard.GetContent().GetTextAsync());
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26853")]
	// CreateClipboardDataPackage is Uno-internal, and WinUI's copy of a final-EOP-only range is unmeasured.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_Only_Final_Paragraph_Mark_Is_Copied_Then_Nothing_Is_Copied()
	{
#if HAS_UNO
		var document = new RichEditBox().Document;
		document.SetText(TextSetOptions.None, string.Empty);

		Assert.IsNull(document.CreateClipboardDataPackage(0, document.Selection.StoryLength));
#endif
	}
}
