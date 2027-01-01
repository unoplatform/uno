using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Controls;
using System.Drawing;
using Microsoft.UI.Xaml.Media;

namespace Uno.UI.Tests.Windows_UI_XAML_Controls.TextBlockTests
{
	[UITestClass]
	public class Given_TextBlock
	{
		private const double DefaultFontSize = 14.0;

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/3848")]
		public void When_Nested_Inline_Change_Publishes_Final_Tree()
		{
			var textBlock = new TextBlock();
			var span = new Span();
			textBlock.Inlines.Add(span);
			Assert.AreEqual(0, textBlock.Inlines.TraversedTree.leafTree.Length);
			var observedLeafCount = -1;
			textBlock.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
				observedLeafCount = textBlock.Inlines.TraversedTree.leafTree.Length);

			span.Inlines.Add(new Run { Text = "final tree" });

			Assert.AreEqual("final tree", textBlock.Text);
			Assert.AreEqual(1, observedLeafCount);
		}

		[TestMethod]
		public void When_Default_FontSize()
		{
			var tb = new TextBlock();
			Assert.AreEqual(DefaultFontSize, tb.FontSize);

			var ctrl = new MyControl();
			Assert.AreEqual(DefaultFontSize, ctrl.FontSize);

			var sp = new Span();
			Assert.AreEqual(DefaultFontSize, sp.FontSize);

			var cp = new ContentPresenter();
			Assert.AreEqual(DefaultFontSize, cp.FontSize);
		}

#if !NETFX_CORE
		[TestMethod]
		public void When_Changing_Foreground_Property()
		{
			var tb = new TextBlock();
			tb.Foreground = SolidColorBrushHelper.Red;
			Assert.IsInstanceOfType(tb.Foreground, typeof(SolidColorBrush));
			Assert.AreEqual(SolidColorBrushHelper.Red.Color, ((SolidColorBrush)tb.Foreground).Color);

			tb.Foreground = null;
			Assert.IsNull(tb.Foreground);

			tb.Foreground = SolidColorBrushHelper.AliceBlue;
			Assert.IsInstanceOfType(tb.Foreground, typeof(SolidColorBrush));
			Assert.AreEqual(SolidColorBrushHelper.AliceBlue.Color, ((SolidColorBrush)tb.Foreground).Color);
		}
#endif

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26417")]
		public void When_LineBreak_Is_Read_Through_Text()
		{
			var textBlock = new TextBlock();
			textBlock.Inlines.Add(new Run { Text = "first\nsecond" });
			var span = new Span();
			span.Inlines.Add(new LineBreak());
			span.Inlines.Add(new Run { Text = "third" });
			textBlock.Inlines.Add(span);

			Assert.AreEqual("first\nsecond\r\nthird", textBlock.Text);

			textBlock.Selection = new(13, 18);
			Assert.AreEqual("third", textBlock.SelectedText);

			textBlock.SelectAll();
			Assert.AreEqual(new TextBlock.Range(0, 18), textBlock.Selection);
			Assert.AreEqual("first\nsecond\r\nthird", textBlock.SelectedText);

			textBlock.Measure(new Windows.Foundation.Size(500, 500));
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(textBlock);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text);
			Assert.AreEqual("first\nsecond\r\nthird", textProvider.DocumentRange.GetText(-1));
			var word = textProvider.DocumentRange.FindText("th", backward: false, ignoreCase: false);
			word.ExpandToEnclosingUnit(TextUnit.Word);
			Assert.AreEqual("third", word.GetText(-1));

			textBlock.Text = "replacement";
			textBlock.SelectAll();
			Assert.AreEqual("replacement", textBlock.SelectedText);
		}

		[TestMethod]
		public void When_Finding_Text_Across_Explicit_And_Literal_LineBreaks()
		{
			var textBlock = new TextBlock();
			textBlock.Inlines.Add(new Run { Text = "a\nb\r\nc" });
			textBlock.Inlines.Add(new LineBreak());
			textBlock.Inlines.Add(new Run { Text = "c" });
			textBlock.Inlines.Add(new LineBreak());
			textBlock.Inlines.Add(new Run { Text = "c" });

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(textBlock);
			var document = ((ITextProvider)peer.GetPattern(PatternInterface.Text)).DocumentRange;
			var exportedText = document.GetText(-1);
			Assert.AreEqual("a\nb\r\nc\r\nc\r\nc", exportedText);
			Assert.IsTrue(document.Compare(document.FindText(exportedText, backward: false, ignoreCase: false)));

			Assert.IsNull(document.FindText("C\r\nC", backward: false, ignoreCase: false));
			var first = document.FindText("C\r\nC", backward: false, ignoreCase: true);
			var last = document.FindText("C\r\nC", backward: true, ignoreCase: true);
			Assert.AreEqual("c\r\nc", first?.GetText(-1));
			Assert.AreEqual("c\r\nc", last?.GetText(-1));
			Assert.IsTrue(first.Compare(new DirectUI.TextRangeAdapter(peer, textBlock, 5, 8)));
			Assert.IsTrue(last.Compare(new DirectUI.TextRangeAdapter(peer, textBlock, 7, 10)));

			Assert.AreEqual("a\nb\r\nc", document.FindText("a\nb\r\nc", backward: false, ignoreCase: false)?.GetText(-1));
			Assert.AreEqual("\n", document.FindText("\n", backward: true, ignoreCase: false)?.GetText(-1));

			var tail = document.Clone();
			tail.MoveEndpointByRange(TextPatternRangeEndpoint.Start, last, TextPatternRangeEndpoint.Start);
			Assert.IsTrue(last.Compare(tail.FindText(tail.GetText(-1), backward: false, ignoreCase: false)));
			var afterBreak = tail.FindText("c", backward: true, ignoreCase: false);
			Assert.IsTrue(afterBreak.Compare(new DirectUI.TextRangeAdapter(peer, textBlock, 9, 10)));
		}

		[TestMethod]
		[DataRow(false)]
		[DataRow(true)]
		public void When_Replacing_Literal_And_Explicit_LineBreaks(bool startsWithExplicitBreak)
		{
			const string text = "a\r\nb";
			var run = new Run { Text = text };
			var span = new Span { Inlines = { new Run { Text = "a" }, new LineBreak(), new Run { Text = "b" } } };
			var textBlock = new TextBlock();
			textBlock.Inlines.Add(startsWithExplicitBreak ? span : run);
			textBlock.Selection = startsWithExplicitBreak ? new(2, 3) : new(3, 4);
			Assert.AreEqual("b", textBlock.SelectedText);

			textBlock.Inlines[0] = startsWithExplicitBreak ? run : span;

			Assert.AreEqual(text, textBlock.Text);
			Assert.AreEqual(new TextBlock.Range(0, 0), textBlock.Selection);
			Assert.AreEqual(string.Empty, textBlock.SelectedText);
		}

		[TestMethod]
		public void When_Editing_Inlines_With_The_Same_Number_Of_LineBreaks()
		{
			var textBlock = new TextBlock();
			textBlock.Inlines.Add(new Span { Inlines = { new Run { Text = "a" }, new LineBreak(), new Run { Text = "b\r\nc" } } });
			var selection = new TextBlock.Range(2, 3);
			textBlock.Selection = selection;
			Assert.AreEqual("b", textBlock.SelectedText);

			textBlock.Inlines[0] = new Span { Inlines = { new Run { Text = "a" }, new LineBreak(), new Run { Text = "b" }, new Run { Text = "\r\nc" } } };
			Assert.AreEqual(selection, textBlock.Selection);
			Assert.AreEqual("b", textBlock.SelectedText);

			textBlock.Inlines[0] = new Span { Inlines = { new Run { Text = "a\r\nb" }, new LineBreak(), new Run { Text = "c" } } };
			Assert.AreEqual("a\r\nb\r\nc", textBlock.Text);
			Assert.AreEqual(new TextBlock.Range(0, 0), textBlock.Selection);
			Assert.AreEqual(string.Empty, textBlock.SelectedText);
		}

		[TestMethod]
		public void When_Selecting_Across_An_Explicit_LineBreak()
		{
			var textBlock = new TextBlock();
			textBlock.Inlines.Add(new Run { Text = "a" });
			textBlock.Inlines.Add(new LineBreak());
			textBlock.Inlines.Add(new Run { Text = "b\r\nc" });

			textBlock.Selection = new(1, 2);
			Assert.AreEqual("\r\n", textBlock.SelectedText);

			textBlock.Selection = new(0, 3);
			Assert.AreEqual("a\r\nb", textBlock.SelectedText);

			textBlock.Selection = new(3, 6);
			Assert.AreEqual("\r\nc", textBlock.SelectedText);

			textBlock.SelectAll();
			Assert.AreEqual(textBlock.Text, textBlock.SelectedText);
		}

		[TestMethod]
		public void When_Selection_Is_Past_The_End_With_An_Explicit_LineBreak()
		{
			var textBlock = new TextBlock();
			textBlock.Inlines.Add(new Run { Text = "a" });
			textBlock.Inlines.Add(new LineBreak());
			textBlock.Inlines.Add(new Run { Text = "b" });

			textBlock.Selection = new(4, 10);

			Assert.AreEqual("a\r\nb", textBlock.Text);
			Assert.AreEqual(new TextBlock.Range(3, 3), textBlock.Selection);
		}

		[TestMethod]
		public void When_Native_Accessibility_Steps_By_Word_After_An_Explicit_LineBreak()
		{
			var textBlock = new TextBlock();
			textBlock.Inlines.Add(new Run { Text = "a" });
			textBlock.Inlines.Add(new LineBreak());
			textBlock.Inlines.Add(new Run { Text = "bc" });
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(textBlock);

			Assert.IsTrue(Uno.UI.AccessibilityPeerHelper.TryGetText(peer, out var text, out _));
			Assert.AreEqual("a\nbc", text);

			Assert.IsTrue(Uno.UI.AccessibilityPeerHelper.TryGetTextSegment(peer, TextUnit.Word, 2, forward: true, out var start, out var end));
			Assert.AreEqual((2, 4), (start, end));
			Assert.IsTrue(Uno.UI.AccessibilityPeerHelper.TryGetTextSegment(peer, TextUnit.Word, 4, forward: false, out start, out end));
			Assert.AreEqual((2, 4), (start, end));
		}

		[TestMethod]
		public void When_LineBreak_SurroundingWhiteSpace()
		{
			var page = new LineBreak_Surrounding_WhiteSpace();
			var tbTrim = page.tbTrim;
			Assert.HasCount(5, tbTrim.Inlines);
			Assert.AreEqual("BeforeLineBreak", ((Run)tbTrim.Inlines[0]).Text);
			Assert.IsInstanceOfType(tbTrim.Inlines[1], typeof(LineBreak));
			Assert.AreEqual("You can construct URLs and access their parts. For URLs that represent local files, you can also manipulate properties of those files directly.", ((Run)tbTrim.Inlines[2]).Text);
			Assert.IsInstanceOfType(tbTrim.Inlines[3], typeof(LineBreak));
			Assert.AreEqual("AfterLineBreak", ((Run)tbTrim.Inlines[4]).Text);

			var tbPreserve = page.tbPreserve;
			Assert.HasCount(5, tbPreserve.Inlines);
			Assert.AreEqual("\n\t\t\t\t   BeforeLineBreak\n\t\t\t\t", ((Run)tbPreserve.Inlines[0]).Text);
			Assert.IsInstanceOfType(tbPreserve.Inlines[1], typeof(LineBreak));
			Assert.AreEqual("\n\t\t\t\t   You can construct URLs and access their parts. For URLs that represent local files, you can also manipulate properties of those files directly.\n\t\t\t\t", ((Run)tbPreserve.Inlines[2]).Text);
			Assert.IsInstanceOfType(tbPreserve.Inlines[3], typeof(LineBreak));
			Assert.AreEqual("\n\t\t\t\t   AfterLineBreak\n\t\t", ((Run)tbPreserve.Inlines[4]).Text);
		}

		[TestMethod]
		public void When_Space_In_TextBlock_Inlines()
		{
			var page = new WhiteSpace_In_TextBlock_Inlines();
			var tbDefault = page.tbDefault;
			Assert.AreEqual("Word1", tbDefault.Inlines[0].GetText());
			Assert.AreEqual(" ", tbDefault.Inlines[1].GetText());
			Assert.AreEqual("Word2", tbDefault.Inlines[2].GetText());
			Assert.AreEqual(" ", tbDefault.Inlines[3].GetText());
			Assert.AreEqual("Word3", tbDefault.Inlines[4].GetText());
			Assert.AreEqual(" LeftSpace", tbDefault.Inlines[5].GetText());
			Assert.AreEqual("Word4", tbDefault.Inlines[6].GetText());
			Assert.AreEqual("RightSpace ", tbDefault.Inlines[7].GetText());
			Assert.AreEqual("Word5", tbDefault.Inlines[8].GetText());
			Assert.AreEqual(" SurroundSpace ", tbDefault.Inlines[9].GetText());
			Assert.AreEqual("Word6", tbDefault.Inlines[10].GetText());
			Assert.AreEqual("Middle Space", tbDefault.Inlines[11].GetText());
			Assert.AreEqual("Word7", tbDefault.Inlines[12].GetText());
			Assert.AreEqual(" DoubleSpace", tbDefault.Inlines[13].GetText());

			var tbPreserve = page.tbPreserve;
			Assert.AreEqual("Word1", tbPreserve.Inlines[0].GetText());
			Assert.AreEqual(" ", tbPreserve.Inlines[1].GetText());
			Assert.AreEqual("Word2", tbPreserve.Inlines[2].GetText());
			Assert.AreEqual("  ", tbPreserve.Inlines[3].GetText());
			Assert.AreEqual("Word3", tbPreserve.Inlines[4].GetText());
			Assert.AreEqual(" LeftSpace", tbPreserve.Inlines[5].GetText());
			Assert.AreEqual("Word4", tbPreserve.Inlines[6].GetText());
			Assert.AreEqual("RightSpace ", tbPreserve.Inlines[7].GetText());
			Assert.AreEqual("Word5", tbPreserve.Inlines[8].GetText());
			Assert.AreEqual(" SurroundSpace ", tbPreserve.Inlines[9].GetText());
			Assert.AreEqual("Word6", tbPreserve.Inlines[10].GetText());
			Assert.AreEqual("Middle Space", tbPreserve.Inlines[11].GetText());
			Assert.AreEqual("Word7 ", tbPreserve.Inlines[12].GetText());
			Assert.AreEqual("  DoubleSpace  ", tbPreserve.Inlines[13].GetText());

			var tbFrontText = page.tbFrontText;
			Assert.AreEqual("Word0", tbFrontText.Inlines[0].GetText());
			Assert.AreEqual("Word1", tbFrontText.Inlines[1].GetText());
			Assert.AreEqual("Word2", tbFrontText.Inlines[2].GetText());
			Assert.AreEqual(" ", tbFrontText.Inlines[3].GetText());
			Assert.AreEqual("Word3", tbFrontText.Inlines[4].GetText());
			Assert.AreEqual(" LeftSpace", tbFrontText.Inlines[5].GetText());
			Assert.AreEqual("Word4", tbFrontText.Inlines[6].GetText());
			Assert.AreEqual("RightSpace ", tbFrontText.Inlines[7].GetText());
			Assert.AreEqual("Word5", tbFrontText.Inlines[8].GetText());
			Assert.AreEqual(" SurroundSpace ", tbFrontText.Inlines[9].GetText());
			Assert.AreEqual("Word6", tbFrontText.Inlines[10].GetText());
			Assert.AreEqual("Middle Space", tbFrontText.Inlines[11].GetText());
			Assert.AreEqual("Word7", tbFrontText.Inlines[12].GetText());
			Assert.AreEqual(" DoubleSpace", tbFrontText.Inlines[13].GetText());

			var tbFrontTextPreserve = page.tbFrontTextPreserve;
			Assert.AreEqual("Word0", tbFrontTextPreserve.Inlines[0].GetText());
			Assert.AreEqual("Word1", tbFrontTextPreserve.Inlines[1].GetText());
			Assert.AreEqual("Word2", tbFrontTextPreserve.Inlines[2].GetText());
			Assert.AreEqual("  ", tbFrontTextPreserve.Inlines[3].GetText());
			Assert.AreEqual("Word3", tbFrontTextPreserve.Inlines[4].GetText());
			Assert.AreEqual(" LeftSpace", tbFrontTextPreserve.Inlines[5].GetText());
			Assert.AreEqual("Word4", tbFrontTextPreserve.Inlines[6].GetText());
			Assert.AreEqual("RightSpace ", tbFrontTextPreserve.Inlines[7].GetText());
			Assert.AreEqual("Word5", tbFrontTextPreserve.Inlines[8].GetText());
			Assert.AreEqual(" SurroundSpace ", tbFrontTextPreserve.Inlines[9].GetText());
			Assert.AreEqual("Word6", tbFrontTextPreserve.Inlines[10].GetText());
			Assert.AreEqual("Middle Space", tbFrontTextPreserve.Inlines[11].GetText());
			Assert.AreEqual("Word7 ", tbFrontTextPreserve.Inlines[12].GetText());
			Assert.AreEqual("  DoubleSpace  ", tbFrontTextPreserve.Inlines[13].GetText());


			var tbInnerSpace = page.tbInnerSpace;
			Assert.AreEqual("Word0", tbInnerSpace.Inlines[0].GetText());
			Assert.AreEqual("", tbInnerSpace.Inlines[1].GetText());
			Assert.AreEqual("Word1", tbInnerSpace.Inlines[2].GetText());

			var tbInnerSpacePreserve = page.tbInnerSpacePreserve;
			Assert.AreEqual("Word0", tbInnerSpacePreserve.Inlines[0].GetText());
			Assert.AreEqual("   ", tbInnerSpacePreserve.Inlines[1].GetText());
			Assert.AreEqual("Word1", tbInnerSpacePreserve.Inlines[2].GetText());
		}
	}

	public partial class MyControl : Control { }
}
