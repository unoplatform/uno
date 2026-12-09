#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Control.CharacterSpacing, in 1/1000 em, as native WinUI lays it out: the editors add it after every character, the
// last one included. A TextBlock draws an inherited value whichever way its text was given; WinUI draws none on Text
// content (microsoft/microsoft-ui-xaml#13035), so there those rows check that the width doesn't change.
[TestClass]
[RunsOnUIThread]
public class Given_Control_CharacterSpacing
{
	private const double FontSize = 20;
	// Native WinUI places these on its own pixel grid (and RichEdit on whole twips).
	private const double Tolerance = 1.5;

	private static double Gap(int characterSpacing) => characterSpacing / 1000.0 * FontSize;

	private static async Task<T> Load<T>(T element)
		where T : FrameworkElement
	{
		element.HorizontalAlignment = HorizontalAlignment.Left;
		WindowHelper.WindowContent = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { element } };
		await WindowHelper.WaitForLoaded(element);
		await WindowHelper.WaitForIdle();
#if !HAS_UNO
		// WinAppSDK's WaitForIdle can return before the layout pass.
		await UITestHelper.WaitForRender();
#endif
		element.UpdateLayout();
		return element;
	}

	// A TextBlock with the source's text and font, and its own spacing.
	private static async Task<double> LocalWidth(TextBlock source, int characterSpacing)
	{
		var twin = await Load(new TextBlock
		{
			Text = source.Text,
			FontSize = source.FontSize,
			FontFamily = source.FontFamily,
			FontWeight = source.FontWeight,
			FontStyle = source.FontStyle,
			FontStretch = source.FontStretch,
			OpticalMarginAlignment = source.OpticalMarginAlignment,
			FlowDirection = source.FlowDirection,
			CharacterSpacing = characterSpacing,
		});
		return twin.ActualWidth;
	}

	private static TextBlock[] TextBlocks(DependencyObject root)
	{
		var found = new System.Collections.Generic.List<TextBlock>();
		void Walk(DependencyObject parent)
		{
			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
			{
				var child = VisualTreeHelper.GetChild(parent, i);
				if (child is TextBlock block)
				{
					found.Add(block);
				}

				Walk(child);
			}
		}

		Walk(root);
		return found.ToArray();
	}

	[TestMethod]
	public async Task When_Set_On_A_Control_Then_Descendants_Inherit_It()
	{
		var block = new TextBlock { Text = "Hello" };
		var box = new TextBox { Text = "Hello" };
		var presenter = new ContentPresenter { Content = "Hello" };
		var outer = new UserControl { CharacterSpacing = 500, Content = new StackPanel { Children = { block, box, presenter } } };
		await Load(outer);

		Assert.AreEqual(500, block.CharacterSpacing);
		Assert.AreEqual(500, box.CharacterSpacing);
		Assert.AreEqual(500, presenter.CharacterSpacing);
		Assert.IsTrue(TextBlocks(presenter).All(t => t.CharacterSpacing == 500), "the presenter's text block inherits it");

		outer.CharacterSpacing = 0;
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(0, block.CharacterSpacing);
		Assert.AreEqual(0, box.CharacterSpacing);
	}

	[TestMethod]
	public async Task When_Set_On_A_ContentPresenter_Then_Its_Text_Block_Inherits_It()
	{
		var presenter = await Load(new ContentPresenter { Content = "Hello", CharacterSpacing = 300 });

		Assert.IsTrue(TextBlocks(presenter).Single().CharacterSpacing == 300);
	}

	[TestMethod]
	[DataRow(100)]
	[DataRow(500)]
	[DataRow(1000)]
	[DataRow(-100)]
	public async Task When_Set_On_A_TextBox_Then_Every_Character_Gets_It(int characterSpacing)
	{
		const string text = "abcde";
		var plain = await Load(new TextBox { Text = text, FontSize = FontSize, MinWidth = 0 });
		var plainWidth = plain.ActualWidth;
		var spaced = await Load(new TextBox { Text = text, FontSize = FontSize, MinWidth = 0, CharacterSpacing = characterSpacing });

		// After every character, the last one included (RichEdit's CHARFORMAT2 spacing).
		Assert.AreEqual(plainWidth + text.Length * Gap(characterSpacing), spaced.ActualWidth, Tolerance);
	}

	[TestMethod]
	public async Task When_Inherited_By_A_TextBox_Then_Its_Text_Gets_It()
	{
		const string text = "Hello";
		var box = new TextBox { Text = text, FontSize = FontSize, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Left };
		var outer = await Load(new UserControl { Content = box });
		var plainWidth = box.ActualWidth;

		outer.CharacterSpacing = 500;
		await WindowHelper.WaitForIdle();
		box.UpdateLayout();

		Assert.AreEqual(500, box.CharacterSpacing);
		Assert.AreEqual(plainWidth + text.Length * Gap(500), box.ActualWidth, Tolerance);
	}

	[TestMethod]
	public async Task When_Set_On_A_PasswordBox_Then_Every_Character_Gets_It()
	{
		// Long enough to be wider than the box's minimum width, whichever character a platform masks with.
		const string password = "abcdefghijkl";
		var empty = await Load(new PasswordBox { FontSize = FontSize, MinWidth = 0 });
		var emptyWidth = empty.ActualWidth;
		var plain = await Load(new PasswordBox { Password = password, FontSize = FontSize, MinWidth = 0 });
		var plainWidth = plain.ActualWidth;
		var spaced = await Load(new PasswordBox { Password = password, FontSize = FontSize, MinWidth = 0, CharacterSpacing = 500 });

		Assert.IsGreaterThan(emptyWidth, plainWidth, "the characters set the width, not the box's minimum");
		Assert.AreEqual(password.Length * Gap(500), spaced.ActualWidth - plainWidth, Tolerance);
	}

	[TestMethod]
	public async Task When_Inherited_By_Plain_Text_In_A_Template_Then_It_Is_Drawn()
	{
		var plainButton = await Load(new Button { Content = "Hello", FontSize = FontSize });
		var plainButtonWidth = plainButton.ActualWidth;
		var button = await Load(new Button { Content = "Hello", FontSize = FontSize, CharacterSpacing = 500 });
		var label = TextBlocks(button).Single();
		var (buttonWidth, labelWidth) = (button.ActualWidth, label.ActualWidth);
		Assert.AreEqual(500, label.CharacterSpacing, "the value is inherited");

		TextBlock Find(TextBox box, string text) => TextBlocks(box).First(t => t.Text == text);
		var plainBox = await Load(new TextBox { FontSize = FontSize, Header = "Header", PlaceholderText = "Placeholder" });
		var plainWidths = (Find(plainBox, "Header").ActualWidth, Find(plainBox, "Placeholder").ActualWidth);
		var box = await Load(new TextBox { FontSize = FontSize, Header = "Header", PlaceholderText = "Placeholder", CharacterSpacing = 500 });
		var widths = (Find(box, "Header").ActualWidth, Find(box, "Placeholder").ActualWidth);
		Assert.IsTrue(TextBlocks(box).All(t => t.CharacterSpacing == 500));

		var localLabelWidth = await LocalWidth(label, 500);
#if HAS_UNO
		Assert.AreEqual(localLabelWidth, labelWidth, 0.01, "the label is as wide as with a local value");
		Assert.IsGreaterThanOrEqualTo(plainButtonWidth + 4 * Gap(500) - Tolerance, buttonWidth, "the button");
		Assert.IsGreaterThanOrEqualTo(plainWidths.Item1 + 5 * Gap(500) - Tolerance, widths.Item1, "the header");
		Assert.IsGreaterThanOrEqualTo(plainWidths.Item2 + 10 * Gap(500) - Tolerance, widths.Item2, "the placeholder");
#else
		// WinUI draws no inherited spacing on Text content (microsoft/microsoft-ui-xaml#13035).
		Assert.IsLessThan(localLabelWidth - Gap(500), labelWidth, "the label, against a local value");
		Assert.AreEqual(plainButtonWidth, buttonWidth, 0.01, "the button");
		Assert.AreEqual(plainWidths.Item1, widths.Item1, 0.01, "the header");
		Assert.AreEqual(plainWidths.Item2, widths.Item2, 0.01, "the placeholder");
#endif
	}

	// The design's row: a string, a Text and a Run are as wide as the same text with a local value. WinUI draws no
	// inherited spacing on Text content, the TextBlock a ContentPresenter makes for a string included
	// (microsoft/microsoft-ui-xaml#13035), so there those rows are as wide as without it. Connected scripts stay unspaced in all.
	[TestMethod]
	[DataRow("String", "Save", false)]
	[DataRow("Text", "Save", false)]
	[DataRow("Run", "Save", false)]
	[DataRow("String", "\u05E9\u05DC\u05D5\u05DD", true)]
	[DataRow("Run", "\u05E9\u05DC\u05D5\u05DD", true)]
	[DataRow("String", "Save \u05E9\u05DC\u05D5\u05DD", true)]
	[DataRow("String", "\u0633\u0644\u0627\u0645", true)]
	[DataRow("Run", "\u0633\u0644\u0627\u0645", true)]
	[DataRow("String", "Save \u0633\u0644\u0627\u0645", false)]
	public async Task When_A_Control_Spaces_Its_Content_Then_Every_Form_Is_As_Wide_As_A_Local_Value(string form, string text, bool rightToLeft)
	{
		var flowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		async Task<TextBlock> Shown(int characterSpacing)
		{
			object content = form switch
			{
				"String" => text,
				"Text" => new TextBlock { Text = text },
				_ => new TextBlock { Inlines = { new Run { Text = text } } },
			};
			var control = await Load(new ContentControl { CharacterSpacing = characterSpacing, FlowDirection = flowDirection, Content = content });
			return TextBlocks(control).Single();
		}

		var plainWidth = (await Shown(0)).ActualWidth;
		var block = await Shown(200);
		var width = block.ActualWidth;
		Assert.AreEqual(200, block.CharacterSpacing, "inherited");
		var localWidth = await LocalWidth(block, 200);
#if !HAS_UNO
		if (form != "Run")
		{
			Assert.AreEqual(plainWidth, width, 0.01, $"as wide as without spacing (with a local value: {localWidth:F3})");
			return;
		}
#endif
		Assert.AreEqual(localWidth, width, 0.01, "as wide as with a local value");

		// One gap after each Latin or Hebrew character and the space, none in Arabic. WinUI adds none after the last
		// character, Uno one (#26394), hence the range; both widths are layout-rounded.
		var gap = 200 / 1000.0 * block.FontSize;
		var spaced = text.Count(c => c is (>= 'A' and <= 'z') or ' ' or (>= '\u05D0' and <= '\u05EA'));
		Assert.IsGreaterThanOrEqualTo(plainWidth + Math.Max(0, spaced - 1) * gap - 1, width, "the fewest gaps");
		Assert.IsLessThanOrEqualTo(plainWidth + spaced * gap + 1, width, "the most gaps");
	}

	[TestMethod]
	public async Task When_Set_On_A_TextBlock_In_A_Spaced_Control_Then_It_Is_Drawn()
	{
		var plain = new TextBlock { Text = "Hello", FontSize = FontSize };
		await Load(new ContentControl { Content = plain });
		var plainWidth = plain.ActualWidth;

		var block = new TextBlock { Text = "Hello", FontSize = FontSize };
		await Load(new ContentControl { CharacterSpacing = 500, Content = block });
#if HAS_UNO
		// WinUI draws none here (microsoft/microsoft-ui-xaml#13035).
		Assert.IsGreaterThanOrEqualTo(plainWidth + 4 * Gap(500) - Tolerance, block.ActualWidth, "inherited");
#endif

		block.CharacterSpacing = 700;
		await WindowHelper.WaitForIdle();
		block.UpdateLayout();
		Assert.IsGreaterThanOrEqualTo(plainWidth + 4 * Gap(700) - Tolerance, block.ActualWidth, "set on the TextBlock: a gap between each two characters");

		// Once set on the TextBlock, the spacing is drawn, the inherited one too after the local value is cleared.
		block.ClearValue(TextBlock.CharacterSpacingProperty);
		await WindowHelper.WaitForIdle();
		block.UpdateLayout();
		Assert.AreEqual(500, block.CharacterSpacing);
		Assert.IsGreaterThanOrEqualTo(plainWidth + 4 * Gap(500) - Tolerance, block.ActualWidth, "cleared");
	}

	[TestMethod]
	public async Task When_A_TextBlock_With_Inlines_Inherits_It_Then_It_Is_Drawn()
	{
		var plain = new TextBlock { FontSize = FontSize, Inlines = { new Run { Text = "Hello" } } };
		await Load(new ContentControl { Content = plain });
		var plainWidth = plain.ActualWidth;

		var block = new TextBlock { FontSize = FontSize, Inlines = { new Run { Text = "Hello" } } };
		await Load(new ContentControl { CharacterSpacing = 500, Content = block });

		Assert.IsGreaterThanOrEqualTo(plainWidth + 4 * Gap(500) - Tolerance, block.ActualWidth);
	}

	// A TextBlock draws an inherited spacing whichever way its content was given. WinUI draws it only on complex content
	// (inlines of the app's own, XAML content included, since a TextBlock's content property is Inlines) and not on content
	// last given as Text (microsoft/microsoft-ui-xaml#13035), so there the Text rows are as wide as without it.
	[TestMethod]
	public async Task When_A_TextBlock_Gets_Its_Content_From_Xaml_Then_The_Inherited_Spacing_Is_Drawn()
	{
		var plain = await Load(new CharacterSpacing_Content { CharacterSpacing = 0 });
		var widths = (plain.ContentText.ActualWidth, plain.AttributeText.ActualWidth, plain.RunText.ActualWidth, plain.ButtonWithContent.ActualWidth);
		var page = await Load(new CharacterSpacing_Content());

		Assert.AreEqual(500, page.ContentText.CharacterSpacing);
		Assert.IsGreaterThanOrEqualTo(widths.Item1 + 4 * Gap(500) - Tolerance, page.ContentText.ActualWidth, "<TextBlock>Hello</TextBlock>");
#if HAS_UNO
		Assert.IsGreaterThanOrEqualTo(widths.Item2 + 4 * Gap(500) - Tolerance, page.AttributeText.ActualWidth, "<TextBlock Text=\"Hello\"/>");
#else
		Assert.AreEqual(widths.Item2, page.AttributeText.ActualWidth, 0.01, "<TextBlock Text=\"Hello\"/>");
#endif
		Assert.IsGreaterThanOrEqualTo(widths.Item3 + 4 * Gap(500) - Tolerance, page.RunText.ActualWidth, "<TextBlock><Run/></TextBlock>");
		Assert.IsGreaterThanOrEqualTo(widths.Item4 + 4 * 0.5 * page.ButtonWithContent.FontSize - Tolerance, page.ButtonWithContent.ActualWidth, "a Button holding <TextBlock>Hello</TextBlock>, at the Button's own font size");
	}

	[TestMethod]
	[DataRow("Text", false)]
	[DataRow("Run", true)]
	[DataRow("Run and LineBreak", true)]
	[DataRow("Text after load", false)]
	[DataRow("Run, then Inlines.Clear and Text after load", false)]
	[DataRow("Text, then Inlines read after load", false)]
	[DataRow("Text, then a Run added after load", true)]
	[DataRow("Run, then Text set after load", false)]
	[DataRow("Run, then the same Text from a binding after load", false)]
	[DataRow("Text, then Clip trimming after load", true)]
	public async Task When_A_TextBlock_Gets_Its_Content_In_Code_Then_The_Inherited_Spacing_Is_Drawn(string form, bool drawnOnWinUI)
	{
		TextBlock Make() => form switch
		{
			"Run" or "Run, then Inlines.Clear and Text after load" or "Run, then Text set after load" or "Run, then the same Text from a binding after load" => new TextBlock { FontSize = FontSize, Inlines = { new Run { Text = "Hello" } } },
			"Run and LineBreak" => new TextBlock { FontSize = FontSize, Inlines = { new Run { Text = "Hello" }, new LineBreak() } },
			"Text after load" => new TextBlock { FontSize = FontSize },
			_ => new TextBlock { FontSize = FontSize, Text = "Hello" },
		};

		async Task<double> Width(int characterSpacing)
		{
			var block = Make();
			await Load(new UserControl { CharacterSpacing = characterSpacing, Content = block, MinWidth = 1 });
			switch (form)
			{
				case "Text after load":
					block.Text = "Hello";
					break;
				case "Run, then Inlines.Clear and Text after load":
					block.Inlines.Clear();
					block.Text = "Hello";
					break;
				case "Run, then the same Text from a binding after load":
					block.SetBinding(TextBlock.TextProperty, new Binding { Source = "Hello" });
					break;
				case "Run, then Text set after load":
					block.Text = "Hello";
					break;
				case "Text, then Inlines read after load":
					_ = block.Inlines.Count;
					break;
				case "Text, then a Run added after load":
					block.Inlines.Add(new Run { Text = "!" });
					break;
				case "Text, then Clip trimming after load":
					block.TextTrimming = TextTrimming.Clip;
					break;
			}

			await WindowHelper.WaitForIdle();
			block.UpdateLayout();
			return block.ActualWidth;
		}

		var plainWidth = await Width(0);
		var width = await Width(500);
#if !HAS_UNO
		if (!drawnOnWinUI)
		{
			Assert.AreEqual(plainWidth, width, 0.01, "WinUI draws no inherited spacing on Text content.");
			return;
		}
#endif
		Assert.IsGreaterThanOrEqualTo(plainWidth + 4 * Gap(500) - Tolerance, width);
	}

	// WinUI's TextBlock and RichTextBlock (DirectWrite) give no spacing to the scripts whose letters connect: cursive ones
	// such as Arabic and Syriac, and the headline scripts Devanagari, Bengali and Gurmukhi. They space the others.
	[TestMethod]
	[DataRow("TextBlock", "\u0628\u0628\u0628\u0628", false)]
	[DataRow("TextBlock", "\u0633\u0644\u0627\u0645", false)]
	[DataRow("TextBlock", "\u0928\u092E\u0938\u094D\u0924\u0947", false)]
	[DataRow("TextBlock", "\u05E9\u05DC\u05D5\u05DD", true)]
	[DataRow("TextBlock", "\u0E2A\u0E27\u0E31\u0E2A", true)]
	[DataRow("TextBlock", "\u0661\u0662\u0663\u0664", true)]
	[DataRow("TextBlock", "\u0967\u0968\u0969\u096A", true)]
	[DataRow("TextBlock", "\u07C1\u07C2\u07C3\u07C4", true)]
	[DataRow("RichTextBlock", "\u0628\u0628\u0628\u0628", false)]
	[DataRow("RichTextBlock", "\u05E9\u05DC\u05D5\u05DD", true)]
	public async Task When_A_Text_Block_Shows_A_Connected_Script_Then_It_Gets_No_Spacing(string control, string text, bool spaced)
	{
		FrameworkElement Make(int characterSpacing) => control == "TextBlock"
			? new TextBlock { Text = text, FontSize = FontSize, CharacterSpacing = characterSpacing }
			: new RichTextBlock { FontSize = FontSize, CharacterSpacing = characterSpacing, Blocks = { new Paragraph { Inlines = { new Run { Text = text } } } } };

		var plain = await Load(Make(0));
		var plainWidth = plain.ActualWidth;
		var block = await Load(Make(1000));

		if (spaced)
		{
			Assert.IsGreaterThanOrEqualTo(plainWidth + 2 * Gap(1000) - Tolerance, block.ActualWidth);
		}
		else
		{
			Assert.AreEqual(plainWidth, block.ActualWidth, Tolerance);
		}
	}

	private static async Task<RichEditBox> LoadRichEditBox(int characterSpacing, string text)
	{
		var box = await Load(new RichEditBox { FontSize = FontSize, MinWidth = 0, CharacterSpacing = characterSpacing });
		box.Document.SetText(TextSetOptions.None, text);
		await WindowHelper.WaitForIdle();
		box.UpdateLayout();
		return box;
	}

	private static double CharacterWidth(RichEditBox box, int index)
	{
		box.Document.GetRange(index, index + 1).GetRect(PointOptions.ClientCoordinates, out var rect, out _);
		return rect.Width;
	}

	[TestMethod]
	public async Task When_Set_On_A_RichEditBox_Then_It_Is_The_Documents_Spacing()
	{
		const string text = "abcdefghij";
		var plain = await LoadRichEditBox(0, text);
		var plainWidths = Enumerable.Range(0, text.Length).Select(i => CharacterWidth(plain, i)).ToArray();

		var box = await LoadRichEditBox(500, text);

		// 10 pixels at 20 pixels per em: 7.5 points.
		Assert.AreEqual(7.5f, box.Document.GetDefaultCharacterFormat().Spacing);
		Assert.AreEqual(7.5f, box.Document.GetRange(0, text.Length).CharacterFormat.Spacing);
		for (var i = 0; i < text.Length; i++)
		{
			Assert.AreEqual(plainWidths[i] + Gap(500), CharacterWidth(box, i), Tolerance, $"character {i}");
		}
	}

	[TestMethod]
	public async Task When_A_RichEditBox_Range_Sets_Spacing_Then_It_Wins_Until_The_Control_Changes()
	{
		const string text = "abcdefghij";
		var plain = await LoadRichEditBox(0, text);
		var plainWidths = Enumerable.Range(0, text.Length).Select(i => CharacterWidth(plain, i)).ToArray();

		var box = await LoadRichEditBox(500, text);
		box.Document.GetRange(0, 5).CharacterFormat.Spacing = 0;
		box.Document.GetRange(5, 10).CharacterFormat.Spacing = 3;
		await WindowHelper.WaitForIdle();
		box.UpdateLayout();

		Assert.AreEqual(plainWidths[0], CharacterWidth(box, 0), Tolerance, "an explicit 0 wins over the control's spacing");
		Assert.AreEqual(plainWidths[5] + 4, CharacterWidth(box, 5), Tolerance, "3 points");

		box.CharacterSpacing = 1000;
		await WindowHelper.WaitForIdle();
		box.UpdateLayout();

		// The control's spacing is written over the whole document.
		Assert.AreEqual(15f, box.Document.GetRange(0, 5).CharacterFormat.Spacing);
		Assert.AreEqual(15f, box.Document.GetRange(5, 10).CharacterFormat.Spacing);
		Assert.AreEqual(15f, box.Document.GetDefaultCharacterFormat().Spacing);
		Assert.AreEqual(plainWidths[0] + Gap(1000), CharacterWidth(box, 0), Tolerance);
		Assert.AreEqual(plainWidths[5] + Gap(1000), CharacterWidth(box, 5), Tolerance);
	}

	[TestMethod]
	public async Task When_A_RichEditBox_Gets_Its_Spacing_Before_Its_Font_Size_Then_The_Font_Size_Counts()
	{
		// The order XAML sets attributes in: the spacing reaches the document later, at the font size it then has.
		var box = await Load(new RichEditBox { CharacterSpacing = 500, FontSize = FontSize, MinWidth = 0 });
		box.Document.SetText(TextSetOptions.None, "abc");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(7.5f, box.Document.GetRange(0, 3).CharacterFormat.Spacing);
	}

	[TestMethod]
	[DataRow(14, 34, 0.35f)] // 0.357 points: 7.14 twips
	[DataRow(14, -34, -0.35f)]
	[DataRow(40, 33, 0.95f)] // 0.99 points: 19.8 twips
	public async Task When_Set_On_A_RichEditBox_Then_The_Spacing_Is_Truncated_To_Twips(double fontSize, int characterSpacing, float points)
	{
		var box = await Load(new RichEditBox { FontSize = fontSize, MinWidth = 0 });
		box.Document.SetText(TextSetOptions.None, "abc");
		box.CharacterSpacing = characterSpacing;
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(points, box.Document.GetRange(0, 3).CharacterFormat.Spacing, 0.0001f);
	}

	// The default PivotHeaderItem style sets CharacterSpacing to -25, which its string headers inherit. WinUI draws it on
	// none of them (microsoft/microsoft-ui-xaml#13035); Uno draws it.
	[TestMethod]
	public async Task When_A_Pivot_Header_Inherits_The_Styles_Spacing_Then_It_Is_Drawn()
	{
		var pivot = await Load(new Pivot { Items = { new PivotItem { Header = "Settings", Content = "Content" } } });
		var header = TextBlocks(pivot).First(t => t.Text == "Settings");
		var width = header.ActualWidth;
		Assert.AreEqual(-25, header.CharacterSpacing, "inherited from the style");

		var unspacedWidth = await LocalWidth(header, 0);
		var spacedWidth = await LocalWidth(header, -25);
#if HAS_UNO
		Assert.AreEqual(spacedWidth, width, 0.01, "as wide as with a local -25");
		Assert.IsLessThan(unspacedWidth - 0.5, width, "narrower than without spacing");
#else
		Assert.IsGreaterThan(spacedWidth + 0.5, width, $"wider than with a local -25 (with 0: {unspacedWidth:F3})");
#endif
	}
}
