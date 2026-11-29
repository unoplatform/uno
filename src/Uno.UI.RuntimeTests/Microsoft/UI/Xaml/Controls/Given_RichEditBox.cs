using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

#if HAS_UNO
using DirectUI;
using Windows.System;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Extensions;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public partial class Given_RichEditBox
	{
		private static void GetTextWithoutFinalEop(RichEditTextDocument document, out string text)
			=> GetTextWithoutFinalEop(document, TextGetOptions.None, out text);

		private static void GetTextWithoutFinalEop(
			RichEditTextDocument document,
			TextGetOptions options,
			out string text)
		{
			document.GetText(options, out text);
			if (text.Length > 0 && text[^1] == '\r')
			{
				text = text[..^1];
			}
		}

		[TestMethod]
		public void When_Default_Properties_Match_WinUI()
		{
			var SUT = new RichEditBox();

			Assert.IsTrue(SUT.AcceptsReturn);
			Assert.IsTrue(SUT.IsColorFontEnabled);
			Assert.IsTrue(SUT.IsSpellCheckEnabled);
			Assert.IsTrue(SUT.IsTextPredictionEnabled);
			Assert.IsFalse(SUT.PreventKeyboardDisplayOnProgrammaticFocus);
			Assert.AreEqual(TextAlignment.DetectFromContent, SUT.TextAlignment);
			Assert.AreEqual(TextAlignment.DetectFromContent, SUT.HorizontalTextAlignment);
			Assert.AreEqual(TextReadingOrder.DetectFromContent, SUT.TextReadingOrder);
			Assert.AreEqual(TextWrapping.NoWrap, SUT.TextWrapping);
			Assert.IsNotNull(SUT.SelectionHighlightColorWhenNotFocused);
			Assert.AreEqual(global::Microsoft.UI.Colors.Transparent, SUT.SelectionHighlightColorWhenNotFocused.Color);
			Assert.ThrowsExactly<ArgumentException>(() => SUT.MaxLength = -1);
			SUT.TextWrapping = TextWrapping.WrapWholeWords;
			Assert.AreEqual(TextWrapping.WrapWholeWords, SUT.TextWrapping);
		}

		[TestMethod]
		public void When_Start_End_HorizontalTextAlignment_Match_WinUI()
		{
			var SUT = new RichEditBox();

			SUT.HorizontalTextAlignment = TextAlignment.Start;
			Assert.AreEqual(TextAlignment.Left, SUT.TextAlignment);

			SUT.HorizontalTextAlignment = TextAlignment.End;
			Assert.AreEqual(TextAlignment.Right, SUT.TextAlignment);
		}

		[TestMethod]
		public async Task When_Document_SetText_GetText_RoundTrips()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello RichEditBox");
			GetTextWithoutFinalEop(SUT.Document, out var text);

			Assert.AreEqual("Hello RichEditBox", text);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Tom_Input_Raises_Changing_Before_Changed()
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				var eventOrder = string.Empty;
				SUT.TextChanging += (_, _) => eventOrder += "changing;";
				SUT.TextChanged += (_, _) => eventOrder += "changed;";

				SUT.Document.Selection.TypeText("a");
				await WindowHelper.WaitForIdle();

				Assert.AreEqual("changing;changed;", eventOrder);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Document_And_TextDocument_Are_Available()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsNotNull(SUT.Document);
			Assert.IsNotNull(SUT.TextDocument);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26844")]
		public async Task When_Subclassed_Then_Default_Template_Is_Applied()
		{
			var SUT = new DerivedRichEditBox { Width = 300, Height = 120 };
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitFor(() => SUT.IsLoaded);
				await WindowHelper.WaitForIdle();

				Assert.IsInstanceOfType<ScrollViewer>(SUT.FindVisualChildByName("ContentElement"));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26844")]
		[DataRow(false, DisplayName = "Explicit style")]
		[DataRow(true, DisplayName = "Implicit style")]
		public async Task When_Style_Has_No_BasedOn_Then_Default_Template_Is_Applied(bool isImplicit)
		{
			var style = new Style(typeof(RichEditBox));
			style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 200d));
			var SUT = new RichEditBox { Width = 300, Height = 120 };
			var host = new Grid();
			if (isImplicit)
			{
				host.Resources[typeof(RichEditBox)] = style;
			}
			else
			{
				SUT.Style = style;
			}
			host.Children.Add(SUT);

			try
			{
				WindowHelper.WindowContent = host;
				await WindowHelper.WaitFor(() => SUT.IsLoaded);
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(200d, SUT.MinWidth);
				Assert.IsInstanceOfType<ScrollViewer>(SUT.FindVisualChildByName("ContentElement"));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		private sealed partial class DerivedRichEditBox : RichEditBox
		{
		}

#if HAS_UNO
		[TestMethod]
		public async Task When_SetText_Renders_In_DisplayBlock()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Rendered content");
			await WindowHelper.WaitForIdle();

			var contentElement = SUT.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement");
			Assert.IsNotNull(contentElement);

			var displayBlock = contentElement.Content as TextBlock;
			Assert.IsNotNull(displayBlock);
			Assert.AreEqual("Rendered content", SUT.GetRenderedTextForTesting());
		}

		[TestMethod]
		public async Task When_Placeholder_Reflects_Emptiness()
		{
			var SUT = new RichEditBox { PlaceholderText = "Type here" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var placeholder = SUT.FindFirstDescendant<TextBlock>(tb => tb.Name == "PlaceholderTextContentPresenter");
			Assert.IsNotNull(placeholder);
			Assert.AreEqual(Visibility.Visible, placeholder.Visibility);

			SUT.Document.SetText(TextSetOptions.None, "Not empty anymore");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(Visibility.Collapsed, placeholder.Visibility);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/3848")]
		public async Task When_Header_Presenter_Visibility_Follows_Header()
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();
				Assert.IsNull(SUT.FindFirstDescendant<ContentPresenter>(cp => cp.Name == "HeaderContentPresenter"));

				SUT.Header = "A header";
				await WindowHelper.WaitForIdle();
				var header = SUT.FindFirstDescendant<ContentPresenter>(cp => cp.Name == "HeaderContentPresenter");
				Assert.IsNotNull(header);
				Assert.AreEqual(Visibility.Visible, header.Visibility);
				Assert.AreEqual("A header", header.Content);

				SUT.Header = null;
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(Visibility.Collapsed, header.Visibility);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
#endif

		[TestMethod]
		public async Task When_IsReadOnly_Is_Reflected()
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();

				Assert.IsFalse(SUT.IsReadOnly);
				SUT.IsReadOnly = true;
				Assert.IsTrue(SUT.IsReadOnly);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Automation_Name_Matches_WinUI_Fallbacks()
		{
			var named = new RichEditBox { Header = "Header" };
			AutomationProperties.SetName(named, "Explicit");
			var header = new RichEditBox { Header = "Header" };
			var placeholder = new RichEditBox { PlaceholderText = "Placeholder" };
			var unnamed = new RichEditBox();
			var panel = new StackPanel();
			panel.Children.Add(named);
			panel.Children.Add(header);
			panel.Children.Add(placeholder);
			panel.Children.Add(unnamed);
			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);

				Assert.AreEqual("Explicit", FrameworkElementAutomationPeer.CreatePeerForElement(named)?.GetName());
				Assert.AreEqual("Header", FrameworkElementAutomationPeer.CreatePeerForElement(header)?.GetName());
				Assert.AreEqual("Placeholder", FrameworkElementAutomationPeer.CreatePeerForElement(placeholder)?.GetName());
				Assert.AreEqual(string.Empty, FrameworkElementAutomationPeer.CreatePeerForElement(unnamed)?.GetName());
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

#if HAS_UNO
		[TestMethod]
		public async Task When_Automation_Placeholder_Is_DescribedBy()
		{
			var SUT = new RichEditBox { PlaceholderText = "Placeholder" };
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();

				var peer = FrameworkElementAutomationPeer.CreatePeerForElement(SUT);
				Assert.IsNotNull(peer);
				var describedBy = peer.GetDescribedBy()?.ToArray();
				Assert.IsNotNull(describedBy);
				Assert.HasCount(1, describedBy);
				Assert.AreEqual(nameof(TextBlock), describedBy[0].GetClassName());
				Assert.AreEqual("Placeholder", describedBy[0].GetName());
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
#endif

		[TestMethod]
		public async Task When_Automation_Value_Pattern_Matches_WinUI()
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);

				var peer = FrameworkElementAutomationPeer.CreatePeerForElement(SUT);
				Assert.IsNotNull(peer);
				Assert.AreEqual(nameof(RichEditBox), peer.GetClassName());
				Assert.AreEqual(AutomationControlType.Edit, peer.GetAutomationControlType());
				Assert.IsNull(peer.GetPattern(PatternInterface.Value));
#if HAS_UNO
				Assert.AreSame(peer.GetPattern(PatternInterface.Text), peer.GetPattern(PatternInterface.TextEdit));
#else
				Assert.IsNull(peer.GetPattern(PatternInterface.TextEdit));
#endif
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Automation_Text_Provider_Uses_Tom_Units_And_Active_Caret()
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				SUT.Document.SetText(TextSetOptions.None, "Hello World");

				var peer = FrameworkElementAutomationPeer.CreatePeerForElement(SUT);
				Assert.IsNotNull(peer);
				var textProvider = peer.GetPattern(PatternInterface.Text) as ITextProvider;
				Assert.IsNotNull(textProvider);

				SUT.Document.Selection.SetRange(0, 0);
				var range = textProvider.GetSelection()[0];
				Assert.AreEqual(2, range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Word, 2));
				Assert.AreEqual("Hello World", range.GetText(-1));

				SUT.Document.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.On;
				SUT.Document.Selection.SetRange(2, 2);
				var formatRange = textProvider.GetSelection()[0];
				formatRange.ExpandToEnclosingUnit(TextUnit.Format);
				Assert.AreEqual("Hello", formatRange.GetText(-1));
				Assert.AreEqual(700, formatRange.GetAttributeValue((int)AutomationTextAttributesEnum.FontWeightAttribute));
				Assert.AreEqual(1, formatRange.Move(TextUnit.Format, 1));
				Assert.AreEqual(" World", formatRange.GetText(-1));
				Assert.AreEqual(400, formatRange.GetAttributeValue((int)AutomationTextAttributesEnum.FontWeightAttribute));

				var documentRange = textProvider.DocumentRange;
#if HAS_UNO
				Assert.AreEqual(
					TextAttributeValueSentinel.Mixed,
					documentRange.GetAttributeValue((int)AutomationTextAttributesEnum.FontWeightAttribute));
				Assert.AreEqual(
					0x00ffffff,
					documentRange.GetAttributeValue((int)AutomationTextAttributesEnum.BackgroundColorAttribute));
#endif
				var boldRange = documentRange.FindAttribute(
					(int)AutomationTextAttributesEnum.FontWeightAttribute,
					700,
					backward: false);
				Assert.IsNotNull(boldRange);
				Assert.AreEqual("Hello", boldRange.GetText(-1));

				var pageRange = textProvider.GetSelection()[0];
				pageRange.ExpandToEnclosingUnit(TextUnit.Page);
				Assert.AreEqual("Hello World", pageRange.GetText(-1));
				Assert.AreEqual(0, pageRange.Move(TextUnit.Page, 1));
				Assert.AreEqual(-1, pageRange.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Page, -1));
				Assert.AreEqual(string.Empty, pageRange.GetText(-1));

				SUT.Document.Selection.SetRange(2, 5);
				SUT.Document.Selection.Options = SelectionOptions.StartActive;
				var textProvider2 = peer.GetPattern(PatternInterface.Text2) as ITextProvider2;
				Assert.IsNotNull(textProvider2);
				var caret = textProvider2.GetCaretRange(out _);
				var selection = textProvider.GetSelection()[0];
				Assert.AreEqual(
					0,
					caret.CompareEndpoints(
						TextPatternRangeEndpoint.Start,
						selection,
						TextPatternRangeEndpoint.Start));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_GetRange_Returns_Positions_And_Text()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello World");

			var range = SUT.Document.GetRange(0, 5);
			Assert.AreEqual(0, range.StartPosition);
			Assert.AreEqual(5, range.EndPosition);
			Assert.AreEqual(5, range.Length);
			Assert.AreEqual("Hello", range.Text);
			Assert.AreEqual("Hello World".Length + 1, range.StoryLength);
		}

#if HAS_UNO
		[TestMethod]
		public async Task When_Range_Text_Set_Edits_Document_And_Renders()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello World");

			var range = SUT.Document.GetRange(0, 5);
			range.Text = "Howdy";

			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("Howdy World", text);
			Assert.AreEqual(0, range.StartPosition);
			Assert.AreEqual(5, range.EndPosition);

			await WindowHelper.WaitForIdle();
			var contentElement = SUT.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement");
			var displayBlock = contentElement?.Content as TextBlock;
			Assert.IsNotNull(displayBlock);
			Assert.AreEqual("Howdy World", SUT.GetRenderedTextForTesting());
		}
#endif

		[TestMethod]
		public async Task When_Range_SetRange_Normalizes_And_Collapses()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello");

			var range = SUT.Document.GetRange(0, 0);
			range.SetRange(4, 1);
			Assert.AreEqual(1, range.StartPosition);
			Assert.AreEqual(4, range.EndPosition);

			range.Collapse(true);
			Assert.AreEqual(1, range.StartPosition);
			Assert.AreEqual(1, range.EndPosition);

			range.SetRange(1, 4);
			range.Collapse(false);
			Assert.AreEqual(4, range.StartPosition);
			Assert.AreEqual(4, range.EndPosition);
		}

		[TestMethod]
		public async Task When_Range_FindText_Honors_Case()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "the quick brown fox");

			var range = SUT.Document.GetRange(0, 0);
			var found = range.FindText("quick", 100, FindOptions.None);
			Assert.AreEqual(5, found);
			Assert.AreEqual(4, range.StartPosition);
			Assert.AreEqual(9, range.EndPosition);

			// Case-insensitive by default.
			var ci = SUT.Document.GetRange(0, 0);
			Assert.AreEqual(3, ci.FindText("THE", 100, FindOptions.None));

			// Case-sensitive miss leaves the range untouched.
			var cs = SUT.Document.GetRange(0, 0);
			Assert.AreEqual(0, cs.FindText("THE", 100, FindOptions.Case));
			Assert.AreEqual(0, cs.StartPosition);
			Assert.AreEqual(0, cs.EndPosition);
		}

		[TestMethod]
		public async Task When_Range_FindText_Zero_Scan_Uses_Current_Range()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "one two one");

			var limited = SUT.Document.GetRange(4, 7);
			Assert.AreEqual(0, limited.FindText("one", 0, FindOptions.None));
			Assert.AreEqual(4, limited.StartPosition);
			Assert.AreEqual(7, limited.EndPosition);

			var remainder = SUT.Document.GetRange(4, 4);
			Assert.AreEqual(0, remainder.FindText("one", 0, FindOptions.None));
			Assert.AreEqual(4, remainder.StartPosition);
			Assert.AreEqual(4, remainder.EndPosition);
		}

		[TestMethod]
		public async Task When_Range_FindText_Repeated_Search_Advances()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "one one one");
			var forward = SUT.Document.GetRange(0, 0);
			Assert.AreEqual(3, forward.FindText("one", 11, FindOptions.None));
			Assert.AreEqual(0, forward.StartPosition);
			Assert.AreEqual(3, forward.FindText("one", 11, FindOptions.None));
			Assert.AreEqual(4, forward.StartPosition);

			var backward = SUT.Document.GetRange(11, 11);
			Assert.AreEqual(3, backward.FindText("one", -11, FindOptions.None));
			Assert.AreEqual(8, backward.StartPosition);
			Assert.AreEqual(3, backward.FindText("one", -11, FindOptions.None));
			Assert.AreEqual(4, backward.StartPosition);
		}

		[TestMethod]
		public async Task When_Range_FindText_Word_Requires_Whole_Word()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "concatenate cat cat2");
			var range = SUT.Document.GetRange(0, 0);

			Assert.AreEqual(3, range.FindText("cat", 20, FindOptions.Word));
			Assert.AreEqual(12, range.StartPosition);
			Assert.AreEqual(15, range.EndPosition);
			Assert.AreEqual(0, range.FindText("cat", 20, FindOptions.Word));
		}

		[TestMethod]
		public async Task When_Range_FindText_Word_Does_Not_Split_Combining_Sequence()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "cafe\u0301 cafe");
			var range = SUT.Document.GetRange(0, 0);

			Assert.AreEqual(4, range.FindText("cafe", 10, FindOptions.Word));
			Assert.AreEqual(6, range.StartPosition);
			Assert.AreEqual(10, range.EndPosition);
		}

		[TestMethod]
		public async Task When_Range_FindText_Match_Must_Fit_Scan_Window()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "abcde");
			var range = SUT.Document.GetRange(0, 0);

			Assert.AreEqual(0, range.FindText("cde", 4, FindOptions.None));
			Assert.AreEqual(3, range.FindText("cde", 5, FindOptions.None));
			Assert.AreEqual(2, range.StartPosition);
			Assert.AreEqual(5, range.EndPosition);
		}

		[TestMethod]
		public async Task When_Range_ChangeCase_Rewrites_Content()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "hello world");

			var range = SUT.Document.GetRange(0, 5);
			range.ChangeCase(LetterCase.Upper);

			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("HELLO world", text);
		}

		[TestMethod]
		public async Task When_Range_Delete_Removes_Selection_And_Characters()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello World");

			// A non-degenerate range deletes its own content.
			var range = SUT.Document.GetRange(5, 11);
			var removed = range.Delete(TextRangeUnit.Character, 1);
			Assert.AreEqual(1, removed);
			GetTextWithoutFinalEop(SUT.Document, out var afterSelection);
			Assert.AreEqual("Hello", afterSelection);
			Assert.AreEqual(5, range.StartPosition);
			Assert.AreEqual(5, range.EndPosition);

			// A degenerate range deletes forward by count.
			var caret = SUT.Document.GetRange(0, 0);
			Assert.AreEqual(2, caret.Delete(TextRangeUnit.Character, 2));
			GetTextWithoutFinalEop(SUT.Document, out var afterForward);
			Assert.AreEqual("llo", afterForward);
		}

		[TestMethod]
		public async Task When_Range_Delete_NonDegenerate_Count_Deletes_Additional_Units()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "abcdef");
			var range = SUT.Document.GetRange(1, 4);

			Assert.AreEqual(2, range.Delete(TextRangeUnit.Character, 2));
			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("af", text);
			Assert.AreEqual(1, range.StartPosition);
			Assert.AreEqual(1, range.EndPosition);
		}

		[TestMethod]
		public async Task When_Range_Delete_Large_Counts_Clamp()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "abcdef");
			var forward = SUT.Document.GetRange(2, 4);
			Assert.AreEqual(3, forward.Delete(TextRangeUnit.Character, 100));
			GetTextWithoutFinalEop(SUT.Document, out var afterForward);
			Assert.AreEqual("ab", afterForward);

			SUT.Document.SetText(TextSetOptions.None, "abcdef");
			var backward = SUT.Document.GetRange(2, 4);
			Assert.AreEqual(-3, backward.Delete(TextRangeUnit.Character, -100));
			GetTextWithoutFinalEop(SUT.Document, out var afterBackward);
			Assert.AreEqual("ef", afterBackward);
		}

		[TestMethod]
		public async Task When_Live_Range_Rebases_After_Another_Range_Edits()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "abcdef");
			var trackedCaret = SUT.Document.GetRange(4, 4);
			SUT.Document.GetRange(0, 0).Text = "X";

			Assert.AreEqual(5, trackedCaret.StartPosition);
			Assert.AreEqual(5, trackedCaret.EndPosition);
		}

		[TestMethod]
		public async Task When_NoOp_Replacement_Rebases_Live_Range()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "abcdef");
			var trackedRange = SUT.Document.GetRange(2, 4);
			SUT.Document.GetRange(1, 5).Text = "bcde";

			Assert.AreEqual(1, trackedRange.StartPosition);
			Assert.AreEqual(1, trackedRange.EndPosition);
			Assert.AreEqual(string.Empty, trackedRange.Text);
		}

		[TestMethod]
		public async Task When_InRange_Uses_Story_Identity()
		{
			var first = new RichEditBox();
			var second = new RichEditBox();
			var panel = new StackPanel();
			panel.Children.Add(first);
			panel.Children.Add(second);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel);

			first.Document.SetText(TextSetOptions.None, "abc");
			second.Document.SetText(TextSetOptions.None, "abc");

			Assert.IsFalse(first.Document.GetRange(1, 2).InRange(second.Document.GetRange(0, 3)));
		}

		[TestMethod]
		public async Task When_GetCharacterUtf32_Offset_Is_Relative_To_Range_End()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "abcdef");
			var range = SUT.Document.GetRange(1, 3);
			range.GetCharacterUtf32(out var atEnd, 0);
			range.GetCharacterUtf32(out var beforeEnd, -1);

			Assert.AreEqual((uint)'d', atEnd);
			Assert.AreEqual((uint)'c', beforeEnd);
		}

		[TestMethod]
		public async Task When_GetCharacterUtf32_Offset_Inside_Surrogate_Returns_CodePoint()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "A\U0001F600B");
			var backward = SUT.Document.GetRange(3, 3);
			backward.GetCharacterUtf32(out var backwardCodePoint, -1);
			var forward = SUT.Document.GetRange(1, 1);
			forward.GetCharacterUtf32(out var forwardCodePoint, 1);

			Assert.AreEqual(0x1F600u, backwardCodePoint);
			Assert.AreEqual((uint)'B', forwardCodePoint);
		}

		[TestMethod]
		public async Task When_MaxLength_Does_Not_Split_Surrogate_Pair()
		{
			var SUT = new RichEditBox { MaxLength = 1 };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.CheckTextLimit, "\U0001F600");
			GetTextWithoutFinalEop(SUT.Document, out var setText);
			Assert.AreEqual(string.Empty, setText);

			SUT.MaxLength = 2;
			SUT.Document.Selection.TypeText("\U0001F600X");
			GetTextWithoutFinalEop(SUT.Document, out var typed);
			Assert.AreEqual("\U0001F600", typed);
		}

		[TestMethod]
		public async Task When_Word_Navigation_Does_Not_Split_Combining_Sequence()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "a\u0301b c");
			var range = SUT.Document.GetRange(0, 0);

			Assert.AreEqual(1, range.Move(TextRangeUnit.Word, 1));
			Assert.AreEqual(4, range.StartPosition);
			Assert.AreEqual(4, range.EndPosition);
		}

		[TestMethod]
		public async Task When_Word_Navigation_Handles_Special_Text_Elements()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, " \uFE0F!\tA");
			var range = SUT.Document.GetRange(0, 0);

			Assert.AreEqual(1, range.Move(TextRangeUnit.Word, 1));
			Assert.AreEqual(2, range.StartPosition);
			Assert.AreEqual(1, range.Move(TextRangeUnit.Word, 1));
			Assert.AreEqual(3, range.StartPosition);
			Assert.AreEqual(1, range.Move(TextRangeUnit.Word, 1));
			Assert.AreEqual(4, range.StartPosition);
		}

		[TestMethod]
		public async Task When_Selection_TypeText_Adheres_To_MaxLength_And_Overtype()
		{
			var SUT = new RichEditBox { MaxLength = 3 };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.Selection.TypeText("abcd");
			GetTextWithoutFinalEop(SUT.Document, out var limited);
			Assert.AreEqual("abc", limited);

			SUT.MaxLength = 0;
			SUT.Document.Selection.SetRange(1, 1);
			SUT.Document.Selection.Options = SelectionOptions.Overtype;
			SUT.Document.Selection.TypeText("X");
			GetTextWithoutFinalEop(SUT.Document, out var overtyped);
			Assert.AreEqual("aXc", overtyped);
		}

		[TestMethod]
		public async Task When_Document_Text_Normalizes_And_Converts_Line_Endings()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "a\r\nb\nc");
			SUT.Document.GetText(TextGetOptions.None, out var normalized);
			SUT.Document.GetText(TextGetOptions.UseLf, out var lf);
			SUT.Document.GetText(TextGetOptions.UseCrlf, out var crlf);
			SUT.Document.GetText(TextGetOptions.UseLf | TextGetOptions.AllowFinalEop, out var lfWithEop);
			SUT.Document.GetText(TextGetOptions.UseCrlf | TextGetOptions.AllowFinalEop, out var crlfWithEop);

			Assert.AreEqual("a\rb\rc\r", normalized);
			Assert.AreEqual("a\nb\nc", lf);
			Assert.AreEqual("a\r\nb\r\nc", crlf);
			Assert.AreEqual("a\nb\nc\n", lfWithEop);
			Assert.AreEqual("a\r\nb\r\nc\r\n", crlfWithEop);
			Assert.ThrowsExactly<ArgumentException>(() =>
				SUT.Document.GetText(TextGetOptions.UseLf | TextGetOptions.UseCrlf, out _));
		}

		[TestMethod]
		public async Task When_Range_GetText_Converts_Line_Endings()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "a\rb\rc");
			var range = SUT.Document.GetRange(0, 3);
			range.GetText(TextGetOptions.None, out var raw);
			range.GetText(TextGetOptions.AdjustCrlf, out var adjusted);
			range.GetText(TextGetOptions.UseLf, out var lf);
			range.GetText(TextGetOptions.UseCrlf, out var crlf);
			range.GetText(TextGetOptions.AdjustCrlf | TextGetOptions.UseLf, out var adjustedLf);

			Assert.AreEqual("a\rb", raw);
			Assert.AreEqual("a\rb", adjusted);
			Assert.AreEqual("a\nb", lf);
			Assert.AreEqual("a\r\nb", crlf);
			Assert.AreEqual("a\nb", adjustedLf);
			Assert.ThrowsExactly<ArgumentException>(() =>
				range.GetText(TextGetOptions.UseLf | TextGetOptions.UseCrlf, out _));
		}

		[TestMethod]
		public async Task When_Range_GetText_AdjustCrlf_Moves_To_Text_Element_Start()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "A\U0001F600B");
			var range = SUT.Document.GetRange(2, 3);
			range.GetText(TextGetOptions.None, out var raw);
			range.GetText(TextGetOptions.AdjustCrlf, out var adjusted);

			Assert.AreEqual("\U0001F600", raw);
			Assert.AreEqual("\U0001F600", adjusted);
		}

		[TestMethod]
		public async Task When_Bound_Format_SetClone_Applies_To_Document()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Document.SetText(TextSetOptions.None, "abc");
			var sourceCharacterFormat = SUT.Document.GetRange(0, 3).CharacterFormat.GetClone();
			sourceCharacterFormat.Bold = FormatEffect.On;
			SUT.Document.GetRange(0, 3).CharacterFormat.SetClone(sourceCharacterFormat);

			var sourceParagraphFormat = SUT.Document.GetRange(0, 3).ParagraphFormat.GetClone();
			sourceParagraphFormat.Alignment = ParagraphAlignment.Right;
			SUT.Document.GetRange(0, 3).ParagraphFormat.SetClone(sourceParagraphFormat);

			Assert.AreEqual(FormatEffect.On, SUT.Document.GetRange(0, 3).CharacterFormat.Bold);
			Assert.AreEqual(ParagraphAlignment.Right, SUT.Document.GetRange(0, 3).ParagraphFormat.Alignment);
		}

		[TestMethod]
		public async Task When_Range_Delete_Word_Forward_Removes_Word()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello World");

			// TOM Delete(Word, 1) from a caret deletes one word forward (incl. trailing space) and
			// returns the count of units deleted.
			var caret = SUT.Document.GetRange(0, 0);
			var removed = caret.Delete(TextRangeUnit.Word, 1);

			Assert.AreEqual(1, removed);
			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("World", text);
		}

		[TestMethod]
		public async Task When_Range_Delete_Word_Backward_Removes_Previous_Word()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello World");

			// A negative count deletes toward the start of the story (like CTRL+BACKSPACE).
			var caret = SUT.Document.GetRange(11, 11);
			var removed = caret.Delete(TextRangeUnit.Word, -1);

			Assert.AreEqual(-1, removed);
			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("Hello ", text);
		}

		[TestMethod]
		public async Task When_Range_Delete_Paragraph_Removes_Paragraph()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "aa\rbb\rcc");

			// A paragraph includes its trailing break, so deleting one paragraph forward removes "aa\r".
			var caret = SUT.Document.GetRange(0, 0);
			var removed = caret.Delete(TextRangeUnit.Paragraph, 1);

			Assert.AreEqual(1, removed);
			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("bb\rcc", text);
		}

		[TestMethod]
		public async Task When_Range_MoveEnd_MoveStart_Word_Steps_By_Word()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello World");

			// MoveEnd(Word, 1) extends the end edge to the next word boundary (after "Hello ").
			var range = SUT.Document.GetRange(0, 0);
			Assert.AreEqual(1, range.MoveEnd(TextRangeUnit.Word, 1));
			Assert.AreEqual(0, range.StartPosition);
			Assert.AreEqual(6, range.EndPosition);

			// MoveStart(Word, 1) advances the start edge to the same boundary, collapsing the range.
			Assert.AreEqual(1, range.MoveStart(TextRangeUnit.Word, 1));
			Assert.AreEqual(6, range.StartPosition);
			Assert.AreEqual(6, range.EndPosition);
		}

		[TestMethod]
		public async Task When_Range_Move_Collapses_And_Clamps()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello");

			var range = SUT.Document.GetRange(0, 0);
			Assert.AreEqual(3, range.Move(TextRangeUnit.Character, 3));
			Assert.AreEqual(3, range.StartPosition);
			Assert.AreEqual(3, range.EndPosition);

			// Movement clamps at the end of the story.
			Assert.AreEqual(2, range.Move(TextRangeUnit.Character, 10));
			Assert.AreEqual(5, range.StartPosition);
			Assert.AreEqual(5, range.EndPosition);

			// MoveStart / MoveEnd adjust each edge independently.
			var edges = SUT.Document.GetRange(2, 2);
			Assert.AreEqual(2, edges.MoveEnd(TextRangeUnit.Character, 2));
			Assert.AreEqual(2, edges.StartPosition);
			Assert.AreEqual(4, edges.EndPosition);
			Assert.AreEqual(-1, edges.MoveStart(TextRangeUnit.Character, -1));
			Assert.AreEqual(1, edges.StartPosition);
		}

		[TestMethod]
		public async Task When_Range_Move_Count0_Leaves_Range_Unchanged()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello");

			// TOM ITextRange::Move: count 0 must leave even a non-degenerate range untouched.
			var range = SUT.Document.GetRange(1, 4);
			Assert.AreEqual(0, range.Move(TextRangeUnit.Character, 0));
			Assert.AreEqual(1, range.StartPosition);
			Assert.AreEqual(4, range.EndPosition);
		}

		[TestMethod]
		public async Task When_Range_Move_NonDegenerate_Collapse_Counts_As_Unit()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello");

			// [1,4].Move(+1): collapsing to the right edge (4) is the single unit moved.
			var right = SUT.Document.GetRange(1, 4);
			Assert.AreEqual(1, right.Move(TextRangeUnit.Character, 1));
			Assert.AreEqual(4, right.StartPosition);
			Assert.AreEqual(4, right.EndPosition);

			// [1,4].Move(-1): collapsing to the left edge (1) is the single unit moved.
			var left = SUT.Document.GetRange(1, 4);
			Assert.AreEqual(-1, left.Move(TextRangeUnit.Character, -1));
			Assert.AreEqual(1, left.StartPosition);
			Assert.AreEqual(1, left.EndPosition);

			// [1,4].Move(+2): collapse to 4 (unit 1) then one further character to 5.
			var right2 = SUT.Document.GetRange(1, 4);
			Assert.AreEqual(2, right2.Move(TextRangeUnit.Character, 2));
			Assert.AreEqual(5, right2.StartPosition);
			Assert.AreEqual(5, right2.EndPosition);
		}

		[TestMethod]
		public async Task When_Range_GetClone_And_Comparisons()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello World");

			var range = SUT.Document.GetRange(0, 5);
			var clone = range.GetClone();
			Assert.AreEqual(0, clone.StartPosition);
			Assert.AreEqual(5, clone.EndPosition);
			Assert.IsTrue(range.IsEqual(clone));

			var inner = SUT.Document.GetRange(1, 3);
			Assert.IsTrue(inner.InRange(range));
			Assert.IsFalse(range.InRange(inner));
			Assert.IsTrue(range.InStory(inner));
		}

#if HAS_UNO
		[TestMethod]
		public async Task When_Selection_TypeText_Drives_Document_And_Renders()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var selection = SUT.Document.Selection;
			Assert.AreSame(selection, SUT.Document.Selection);
			Assert.AreEqual(SelectionType.InsertionPoint, selection.Type);

			selection.TypeText("Hi");
			Assert.AreEqual(2, selection.StartPosition);
			Assert.AreEqual(2, selection.EndPosition);

			selection.TypeText(" there");
			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("Hi there", text);

			await WindowHelper.WaitForIdle();
			var contentElement = SUT.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement");
			var displayBlock = contentElement?.Content as TextBlock;
			Assert.IsNotNull(displayBlock);
			Assert.AreEqual("Hi there", SUT.GetRenderedTextForTesting());
		}
#endif

		[TestMethod]
		public async Task When_Selection_MoveRight_Extends_And_TypeText_Replaces()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello");

			var selection = SUT.Document.Selection;
			selection.SetRange(0, 0);
			Assert.AreEqual(SelectionType.InsertionPoint, selection.Type);

			Assert.AreEqual(3, selection.MoveRight(TextRangeUnit.Character, 3, true));
			Assert.AreEqual(0, selection.StartPosition);
			Assert.AreEqual(3, selection.EndPosition);
			Assert.AreEqual(SelectionType.Normal, selection.Type);

			selection.TypeText("X");
			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("Xlo", text);
			Assert.AreEqual(1, selection.StartPosition);
			Assert.AreEqual(1, selection.EndPosition);
		}

		[TestMethod]
		public async Task When_Selection_MoveRight_NonExtend_Collapses_To_Edge()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello");
			var selection = SUT.Document.Selection;

			// Non-degenerate [2,5]: collapsing to the right edge already counts as the single unit moved.
			selection.SetRange(2, 5);
			Assert.AreEqual(1, selection.MoveRight(TextRangeUnit.Character, 1, false));
			Assert.AreEqual(5, selection.StartPosition);
			Assert.AreEqual(5, selection.EndPosition);

			// Non-degenerate [1,3] moving left collapses to the left edge (1) and counts as one unit.
			selection.SetRange(1, 3);
			Assert.AreEqual(1, selection.MoveLeft(TextRangeUnit.Character, 1, false));
			Assert.AreEqual(1, selection.StartPosition);
			Assert.AreEqual(1, selection.EndPosition);

			// A degenerate caret still moves the full count.
			selection.SetRange(1, 1);
			Assert.AreEqual(2, selection.MoveRight(TextRangeUnit.Character, 2, false));
			Assert.AreEqual(3, selection.StartPosition);
			Assert.AreEqual(3, selection.EndPosition);
		}

		[TestMethod]
		public async Task When_Selection_Word_Movement_Matches_WinUI()
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				SUT.Document.SetText(TextSetOptions.None, "one two three");

				var selection = SUT.Document.Selection;
				selection.SetRange(0, 0);
				Assert.AreEqual(1, selection.MoveRight(TextRangeUnit.Word, 1, false));
				Assert.AreEqual(4, selection.StartPosition);
				Assert.AreEqual(4, selection.EndPosition);

				Assert.AreEqual(1, selection.MoveRight(TextRangeUnit.Word, 1, true));
				Assert.AreEqual(4, selection.StartPosition);
				Assert.AreEqual(8, selection.EndPosition);

				Assert.AreEqual(1, selection.MoveLeft(TextRangeUnit.Word, 1, false));
				Assert.AreEqual(4, selection.StartPosition);
				Assert.AreEqual(4, selection.EndPosition);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Selection_HomeKey_EndKey_On_Story()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello");

			var selection = SUT.Document.Selection;
			selection.SetRange(2, 2);

			selection.EndKey(TextRangeUnit.Story, false);
			Assert.AreEqual(5, selection.StartPosition);
			Assert.AreEqual(5, selection.EndPosition);

			selection.HomeKey(TextRangeUnit.Story, false);
			Assert.AreEqual(0, selection.StartPosition);
			Assert.AreEqual(0, selection.EndPosition);
		}

		[TestMethod]
		public async Task When_Undo_Redo_RoundTrips()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(SUT.Document.CanUndo());
			Assert.IsFalse(SUT.Document.CanRedo());

			SUT.Document.SetText(TextSetOptions.None, "A");
			SUT.Document.SetText(TextSetOptions.None, "AB");
			Assert.IsTrue(SUT.Document.CanUndo());

			SUT.Document.Undo();
			GetTextWithoutFinalEop(SUT.Document, out var afterFirstUndo);
			Assert.AreEqual("A", afterFirstUndo);
			Assert.IsTrue(SUT.Document.CanRedo());

			SUT.Document.Undo();
			GetTextWithoutFinalEop(SUT.Document, out var afterSecondUndo);
			Assert.AreEqual("", afterSecondUndo);
			Assert.IsFalse(SUT.Document.CanUndo());

			SUT.Document.Redo();
			SUT.Document.Redo();
			GetTextWithoutFinalEop(SUT.Document, out var afterRedo);
			Assert.AreEqual("AB", afterRedo);
			Assert.IsFalse(SUT.Document.CanRedo());
		}

		[TestMethod]
		public async Task When_Edit_After_Undo_Clears_Redo()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "A");
			SUT.Document.SetText(TextSetOptions.None, "AB");
			SUT.Document.Undo();
			Assert.IsTrue(SUT.Document.CanRedo());

			SUT.Document.SetText(TextSetOptions.None, "AC");
			Assert.IsFalse(SUT.Document.CanRedo());
			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("AC", text);
		}

		[TestMethod]
		public async Task When_UndoLimit_Zero_Disables_History()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.UndoLimit = 0;
			SUT.Document.SetText(TextSetOptions.None, "A");
			SUT.Document.SetText(TextSetOptions.None, "B");

			Assert.IsFalse(SUT.Document.CanUndo());
			SUT.Document.Undo();
			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("B", text);
		}

		[TestMethod]
		public async Task When_UndoLimit_Caps_History()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.UndoLimit = 1;
			SUT.Document.SetText(TextSetOptions.None, "A");
			SUT.Document.SetText(TextSetOptions.None, "B");
			SUT.Document.SetText(TextSetOptions.None, "C");

			// Only the most recent action is retained.
			SUT.Document.Undo();
			GetTextWithoutFinalEop(SUT.Document, out var afterUndo);
			Assert.AreEqual("B", afterUndo);
			Assert.IsFalse(SUT.Document.CanUndo());
		}

#if HAS_UNO
		[TestMethod]
		public async Task When_Undo_Rerenders_DisplayBlock()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Document.SetText(TextSetOptions.None, "Hello");
			SUT.Document.SetText(TextSetOptions.None, "World");
			SUT.Document.Undo();
			await WindowHelper.WaitForIdle();

			var contentElement = SUT.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement");
			var displayBlock = contentElement?.Content as TextBlock;
			Assert.IsNotNull(displayBlock);
			Assert.AreEqual("Hello", SUT.GetRenderedTextForTesting());
		}
#endif

		[TestMethod]
		public async Task When_CharacterFormat_Bold_RoundTrips_And_Mixed_Is_Undefined()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello World");

			doc.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.On;

			Assert.AreEqual(FormatEffect.On, doc.GetRange(0, 5).CharacterFormat.Bold);
			Assert.AreEqual(FormatEffect.Off, doc.GetRange(6, 11).CharacterFormat.Bold);
			// A range that spans both bold and non-bold text reports Undefined.
			Assert.AreEqual(FormatEffect.Undefined, doc.GetRange(0, 11).CharacterFormat.Bold);
		}

		[TestMethod]
		public async Task When_CharacterFormat_Bold_Toggle_Flips_State()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");

			// Toggle on unformatted text turns Bold on...
			doc.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.Toggle;
			Assert.AreEqual(FormatEffect.On, doc.GetRange(0, 5).CharacterFormat.Bold);

			// ...and Toggle again flips it back off.
			doc.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.Toggle;
			Assert.AreEqual(FormatEffect.Off, doc.GetRange(0, 5).CharacterFormat.Bold);
		}

		[TestMethod]
		public async Task When_CharacterFormat_Toggle_Uses_Aggregate_Range_State()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");

			// Seed the first two characters bold, leave the rest not bold.
			doc.GetRange(0, 2).CharacterFormat.Bold = FormatEffect.On;

			// A mixed range reports Undefined; WinUI resolves Toggle to Off for the full range.
			doc.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.Toggle;

			Assert.AreEqual(FormatEffect.Off, doc.GetRange(0, 2).CharacterFormat.Bold);
			Assert.AreEqual(FormatEffect.Off, doc.GetRange(2, 5).CharacterFormat.Bold);
		}

		[TestMethod]
		public async Task When_ParagraphFormat_KeepTogether_Toggle_Flips_State()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");

			doc.GetRange(0, 5).ParagraphFormat.KeepTogether = FormatEffect.Toggle;
			Assert.AreEqual(FormatEffect.On, doc.GetRange(0, 5).ParagraphFormat.KeepTogether);

			doc.GetRange(0, 5).ParagraphFormat.KeepTogether = FormatEffect.Toggle;
			Assert.AreEqual(FormatEffect.Off, doc.GetRange(0, 5).ParagraphFormat.KeepTogether);
		}

		[TestMethod]
		public async Task When_CharacterFormat_Italic_Underline_Strikethrough_RoundTrip()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");

			var cf = doc.GetRange(0, 5).CharacterFormat;
			cf.Italic = FormatEffect.On;
			cf.Underline = UnderlineType.Single;
			cf.Strikethrough = FormatEffect.On;

			var read = doc.GetRange(0, 5).CharacterFormat;
			Assert.AreEqual(FormatEffect.On, read.Italic);
			Assert.AreEqual(UnderlineType.Single, read.Underline);
			Assert.AreEqual(FormatEffect.On, read.Strikethrough);
		}

		[TestMethod]
		public async Task When_CharacterFormat_Foreground_Size_Name_RoundTrip()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");

			var red = global::Windows.UI.Color.FromArgb(255, 255, 0, 0);
			var cf = doc.GetRange(0, 5).CharacterFormat;
			cf.ForegroundColor = red;
			cf.Size = 24f;
			cf.Name = "Comic Sans MS";

			var read = doc.GetRange(0, 5).CharacterFormat;
			Assert.AreEqual(red, read.ForegroundColor);
			Assert.AreEqual(24f, read.Size);
			Assert.AreEqual("Comic Sans MS", read.Name);
		}

		[TestMethod]
		public async Task When_CharacterFormat_Inserted_Text_Inherits_Left_Format()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");
			doc.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.On;

			var selection = doc.Selection;
			selection.SetRange(5, 5);
			selection.TypeText(" World");

			GetTextWithoutFinalEop(doc, out var text);
			Assert.AreEqual("Hello World", text);

			// Original characters keep their bold, and text typed after a bold character inherits it.
			Assert.AreEqual(FormatEffect.On, doc.GetRange(0, 5).CharacterFormat.Bold);
			Assert.AreEqual(FormatEffect.On, doc.GetRange(5, 11).CharacterFormat.Bold);
		}

		[TestMethod]
		public async Task When_CharacterFormat_Undo_Redo_Reverts_Formatting()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");

			doc.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.On;
			Assert.AreEqual(FormatEffect.On, doc.GetRange(0, 5).CharacterFormat.Bold);
			Assert.IsTrue(doc.CanUndo());

			doc.Undo();
			Assert.AreEqual(FormatEffect.Off, doc.GetRange(0, 5).CharacterFormat.Bold);

			doc.Redo();
			Assert.AreEqual(FormatEffect.On, doc.GetRange(0, 5).CharacterFormat.Bold);
		}

		[TestMethod]
		public async Task When_CharacterFormat_GetClone_Is_Unbound_And_IsEqual_Works()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");
			doc.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.On;

			var read = doc.GetRange(0, 5).CharacterFormat;
			var clone = read.GetClone();
			Assert.IsTrue(read.IsEqual(clone));

			// The clone is a detached value object: mutating it must not touch the document.
			clone.Bold = FormatEffect.Off;
			Assert.IsFalse(read.IsEqual(clone));
			Assert.AreEqual(FormatEffect.On, doc.GetRange(0, 5).CharacterFormat.Bold);
		}

		[TestMethod]
		public async Task When_CharacterFormat_Whole_Assignment_Applies_Defined_Properties()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");

			var fmt = doc.GetRange(0, 0).CharacterFormat.GetClone();
			fmt.Italic = FormatEffect.On;
			doc.GetRange(0, 5).CharacterFormat = fmt;

			Assert.AreEqual(FormatEffect.On, doc.GetRange(0, 5).CharacterFormat.Italic);
		}

		[TestMethod]
		public async Task When_CharacterFormat_Degenerate_Range_Reports_Basis()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");
			doc.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.On;

			// A caret (degenerate range) reports the formatting newly typed text would take.
			Assert.AreEqual(FormatEffect.On, doc.GetRange(3, 3).CharacterFormat.Bold);
			Assert.AreEqual(FormatEffect.On, doc.GetRange(0, 0).CharacterFormat.Bold);
		}

#if HAS_UNO
		[TestMethod]
		public async Task When_CharacterFormat_Renders_As_Inline_Runs()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello World");
			doc.GetRange(0, 5).CharacterFormat.Bold = FormatEffect.On;
			await WindowHelper.WaitForIdle();

			var contentElement = SUT.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement");
			var displayBlock = contentElement?.Content as TextBlock;
			Assert.IsNotNull(displayBlock);
			Assert.AreEqual("Hello World", SUT.GetRenderedTextForTesting());

			// The bold prefix and the plain remainder become two distinct inline runs.
			var runs = SUT.GetRenderedRunsForTesting();
			Assert.HasCount(2, runs);
			var first = runs[0];
			var second = runs[1];
			Assert.IsNotNull(first);
			Assert.IsNotNull(second);
			Assert.AreEqual("Hello", first.Text);
			Assert.AreEqual(700, first.FontWeight.Weight);
			Assert.AreEqual(" World", second.Text);
			Assert.AreEqual(400, second.FontWeight.Weight);
		}

		[TestMethod]
		public async Task When_CharacterFormat_Removed_Falls_Back_To_Plain_Text()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");
			var range = doc.GetRange(0, 5);
			range.CharacterFormat.Bold = FormatEffect.On;
			await WindowHelper.WaitForIdle();

			range.CharacterFormat.Bold = FormatEffect.Off;
			await WindowHelper.WaitForIdle();

			var contentElement = SUT.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement");
			var displayBlock = contentElement?.Content as TextBlock;
			Assert.IsNotNull(displayBlock);
			Assert.AreEqual("Hello", SUT.GetRenderedTextForTesting());

			// No inline should carry bold once the formatting is removed.
			foreach (var inline in SUT.GetRenderedRunsForTesting())
			{
				if (inline is Run run)
				{
					Assert.AreEqual(400, run.FontWeight.Weight);
				}
			}
		}

		[TestMethod]
		public async Task When_CharacterFormat_Underline_Foreground_Size_Render()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var doc = SUT.Document;
			doc.SetText(TextSetOptions.None, "Hello");

			var red = global::Windows.UI.Color.FromArgb(255, 255, 0, 0);
			var cf = doc.GetRange(0, 5).CharacterFormat;
			cf.Underline = UnderlineType.Single;
			cf.ForegroundColor = red;
			cf.Size = 30f;
			await WindowHelper.WaitForIdle();

			var contentElement = SUT.FindFirstDescendant<ScrollViewer>(sv => sv.Name == "ContentElement");
			var displayBlock = contentElement?.Content as TextBlock;
			Assert.IsNotNull(displayBlock);

			var run = SUT.GetRenderedRunsForTesting()[0];
			Assert.IsNotNull(run);
			Assert.AreEqual("Hello", run.Text);
			Assert.IsTrue(run.TextDecorations.HasFlag(global::Windows.UI.Text.TextDecorations.Underline));
			Assert.AreEqual(40d, run.FontSize);
			var brush = run.Foreground as SolidColorBrush;
			Assert.IsNotNull(brush);
			Assert.AreEqual(red, brush.Color);
		}
#endif

#if HAS_UNO
		#region Interactive keyboard editing (IE-4)

		private static void RaiseKey(RichEditBox sut, VirtualKey key, VirtualKeyModifiers modifiers = VirtualKeyModifiers.None, char unicodeKey = '\0')
			=> _ = RaiseKeyForResult(sut, key, modifiers, unicodeKey);

		private static KeyRoutedEventArgs RaiseKeyForResult(
			RichEditBox sut,
			VirtualKey key,
			VirtualKeyModifiers modifiers = VirtualKeyModifiers.None,
			char unicodeKey = '\0')
		{
			if (modifiers.HasFlag(VirtualKeyModifiers.Control)
				&& Uno.UI.Helpers.DeviceTargetHelper.UsesAppleKeyboardLayout)
			{
				modifiers = (modifiers & ~VirtualKeyModifiers.Control) | VirtualKeyModifiers.Windows;
			}

			var args = unicodeKey != '\0'
				? new KeyRoutedEventArgs(sut, key, modifiers, unicodeKey: unicodeKey)
				: new KeyRoutedEventArgs(sut, key, modifiers);
			sut.SafeRaiseEvent(UIElement.KeyDownEvent, args);
			return args;
		}

		private static async Task TypeAsync(RichEditBox sut, string text)
		{
			foreach (var c in text)
			{
				RaiseKey(sut, VirtualKey.None, VirtualKeyModifiers.None, c);
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Typing_Inserts_At_Caret()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "abc");

			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("abc", text);
			Assert.AreEqual(3, SUT.Document.Selection.StartPosition);
			Assert.AreEqual(3, SUT.Document.Selection.EndPosition);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Backspace_Deletes_Before_Caret()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "abc");
			RaiseKey(SUT, VirtualKey.Back);
			await WindowHelper.WaitForIdle();

			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("ab", text);
			Assert.AreEqual(2, SUT.Document.Selection.StartPosition);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Delete_Removes_After_Caret()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "abc");
			RaiseKey(SUT, VirtualKey.Home);
			await WindowHelper.WaitForIdle();
			RaiseKey(SUT, VirtualKey.Delete);
			await WindowHelper.WaitForIdle();

			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("bc", text);
			Assert.AreEqual(0, SUT.Document.Selection.StartPosition);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Left_Right_Arrows_Move_Caret()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "abc");

			RaiseKey(SUT, VirtualKey.Left);
			await WindowHelper.WaitForIdle();
			RaiseKey(SUT, VirtualKey.Left);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, SUT.Document.Selection.StartPosition);
			Assert.AreEqual(1, SUT.Document.Selection.EndPosition);

			RaiseKey(SUT, VirtualKey.Right);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, SUT.Document.Selection.StartPosition);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Shift_Left_Extends_Selection()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "abc");
			RaiseKey(SUT, VirtualKey.Left, VirtualKeyModifiers.Shift);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(2, SUT.Document.Selection.StartPosition);
			Assert.AreEqual(3, SUT.Document.Selection.EndPosition);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Home_And_End_Move_Caret()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "abc");

			RaiseKey(SUT, VirtualKey.Home);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, SUT.Document.Selection.StartPosition);

			RaiseKey(SUT, VirtualKey.End);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(3, SUT.Document.Selection.StartPosition);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_CtrlA_Selects_All()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "abc");
			RaiseKey(SUT, VirtualKey.A, VirtualKeyModifiers.Control);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, SUT.Document.Selection.StartPosition);
			Assert.AreEqual(3, SUT.Document.Selection.EndPosition);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Typing_Replaces_Selection()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "abc");
			RaiseKey(SUT, VirtualKey.A, VirtualKeyModifiers.Control);
			await WindowHelper.WaitForIdle();
			await TypeAsync(SUT, "X");

			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("X", text);
			Assert.AreEqual(1, SUT.Document.Selection.StartPosition);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Ctrl_Z_And_Y_Undo_Redo()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "ab");

			RaiseKey(SUT, VirtualKey.Z, VirtualKeyModifiers.Control);
			await WindowHelper.WaitForIdle();
			GetTextWithoutFinalEop(SUT.Document, out var afterUndo);
			Assert.AreEqual(string.Empty, afterUndo);

			RaiseKey(SUT, VirtualKey.Y, VirtualKeyModifiers.Control);
			await WindowHelper.WaitForIdle();
			GetTextWithoutFinalEop(SUT.Document, out var afterRedo);
			Assert.AreEqual("ab", afterRedo);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.UIKit)] // Apple keyboard layouts have no AltGr; WinAppSDK: #27020
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26845")]
		// Characters from the Polish (Programmer) and Hungarian layouts.
		[DataRow(VirtualKey.Z, 'ż')]
		[DataRow(VirtualKey.Y, '>')]
		[DataRow(VirtualKey.X, 'ź')]
		[DataRow(VirtualKey.C, 'ć')]
		[DataRow(VirtualKey.V, '@')]
		[DataRow(VirtualKey.B, '{')]
		[DataRow(VirtualKey.I, 'Í')]
		[DataRow(VirtualKey.U, '€')]
		public async Task When_AltGr_Character_Shares_Shortcut_Key_Then_It_Is_Typed(VirtualKey key, char character)
		{
			if (Uno.UI.Helpers.DeviceTargetHelper.UsesAppleKeyboardLayout)
			{
				// WASM in a browser on an Apple device reports as Wasm, so the attribute can't exclude it.
				Assert.Inconclusive("Apple keyboard layouts have no AltGr.");
			}

			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				await TypeAsync(SUT, "abc");
				// AltGr is reported as Ctrl+Alt.
				RaiseKey(SUT, key, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu, character);
				await WindowHelper.WaitForIdle();

				GetTextWithoutFinalEop(SUT.Document, out var text);
				Assert.AreEqual("abc" + character, text);
				Assert.AreEqual(4, SUT.Document.Selection.StartPosition);
				var format = SUT.Document.GetRange(3, 4).CharacterFormat;
				Assert.AreEqual(FormatEffect.Off, format.Bold);
				Assert.AreEqual(FormatEffect.Off, format.Italic);
				Assert.AreEqual(UnderlineType.None, format.Underline);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.UIKit)] // Apple keyboard layouts have no AltGr; WinAppSDK: #27020
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26845")]
		public async Task When_Ctrl_Alt_Z_Has_No_Character_Then_It_Does_Not_Undo()
		{
			if (Uno.UI.Helpers.DeviceTargetHelper.UsesAppleKeyboardLayout)
			{
				// WASM in a browser on an Apple device reports as Wasm, so the attribute can't exclude it.
				Assert.Inconclusive("Apple keyboard layouts have no AltGr.");
			}

			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				await TypeAsync(SUT, "abc");
				RaiseKey(SUT, VirtualKey.Z, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu);
				await WindowHelper.WaitForIdle();

				GetTextWithoutFinalEop(SUT.Document, out var text);
				Assert.AreEqual("abc", text);
				Assert.IsTrue(SUT.Document.CanUndo());
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Enter_Inserts_Paragraph_Break()
		{
			var SUT = new RichEditBox();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "a");
			RaiseKey(SUT, VirtualKey.Enter, VirtualKeyModifiers.None, '\r');
			await WindowHelper.WaitForIdle();
			await TypeAsync(SUT, "b");

			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual("a\rb", text);
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Discrete_CrLf_Input_Inserts_One_Paragraph_Break()
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();

				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				await TypeAsync(SUT, "a");
				RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\r');
				await WindowHelper.WaitForIdle();
				var lineFeedArgs = RaiseKeyForResult(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\n');
				await WindowHelper.WaitForIdle();
				await TypeAsync(SUT, "b");

				GetTextWithoutFinalEop(SUT.Document, out var text);
				Assert.AreEqual("a\rb", text);
				Assert.IsTrue(lineFeedArgs.Handled);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow("key", "a\r\rb")]
		[DataRow("selection", "a\r\rb")]
		[DataRow("text", "A\r\rb")]
		public async Task When_Intervening_State_Invalidates_CrLf_Coalescing(string scenario, string expected)
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				await TypeAsync(SUT, "a");
				RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\r');
				await WindowHelper.WaitForIdle();

				switch (scenario)
				{
					case "key":
						RaiseKey(SUT, VirtualKey.Escape);
						break;
					case "selection":
						SUT.Document.Selection.SetRange(0, 0);
						SUT.Document.Selection.SetRange(2, 2);
						break;
					case "text":
						SUT.Document.GetRange(0, 1).Text = "A";
						break;
				}

				RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\n');
				await WindowHelper.WaitForIdle();
				await TypeAsync(SUT, "b");

				GetTextWithoutFinalEop(SUT.Document, out var text);
				Assert.AreEqual(expected, text);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/3848")]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Cr_TextChanging_State_Transition_Does_Not_Arm_Lf_Coalescing(bool precedingFormatNotification)
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();
				await TypeAsync(SUT, "a");

				var transitionOnNextChange = true;
				string transitionText = null;
				SUT.TextChanging += (_, args) =>
				{
					if (transitionOnNextChange && args.IsContentChanging)
					{
						transitionOnNextChange = false;
						GetTextWithoutFinalEop(SUT.Document, out transitionText);
						SUT.AcceptsReturn = false;
						SUT.AcceptsReturn = true;
					}
				};

				if (precedingFormatNotification)
				{
					SUT.Document.GetRange(0, 1).CharacterFormat.Bold = FormatEffect.On;
				}
				RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\r');
				await WindowHelper.WaitForIdle();
				Assert.IsFalse(transitionOnNextChange, "The CR insertion must synchronously raise TextChanging.");
				Assert.AreEqual("a\r", transitionText, "The input-state transitions must occur during the CR content change, not a preceding format notification.");
				Assert.IsTrue(SUT.AcceptsReturn, "The TextChanging handler must complete both input-state transitions.");
				GetTextWithoutFinalEop(SUT.Document, out var afterCarriageReturn);
				Assert.AreEqual("a\r", afterCarriageReturn);
				RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\n');
				await WindowHelper.WaitForIdle();
				GetTextWithoutFinalEop(SUT.Document, out var afterLineFeed);
				Assert.AreEqual("a\r\r", afterLineFeed);
				await TypeAsync(SUT, "b");

				GetTextWithoutFinalEop(SUT.Document, out var text);
				Assert.AreEqual("a\r\rb", text);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_MaxLength_Transition_Invalidates_CrLf_Coalescing(bool transitionDuringTextChanging)
		{
			var SUT = new RichEditBox { MaxLength = 2 };
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();
				await TypeAsync(SUT, "a");

				if (transitionDuringTextChanging)
				{
					var transitionOnNextChange = true;
					SUT.TextChanging += (_, _) =>
					{
						if (transitionOnNextChange)
						{
							transitionOnNextChange = false;
							SUT.MaxLength = 3;
						}
					};
				}

				RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\r');
				await WindowHelper.WaitForIdle();
				if (!transitionDuringTextChanging)
				{
					SUT.MaxLength = 3;
				}
				RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\n');
				await WindowHelper.WaitForIdle();

				GetTextWithoutFinalEop(SUT.Document, out var text);
				Assert.AreEqual("a\r\r", text);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Focus_Transition_Invalidates_CrLf_Coalescing()
		{
			var SUT = new RichEditBox();
			var other = new Button();
			var panel = new StackPanel
			{
				Children =
				{
					SUT,
					other,
				},
			};
			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();
				await TypeAsync(SUT, "a");
				RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\r');
				await WindowHelper.WaitForIdle();

				other.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();
				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, '\n');
				await WindowHelper.WaitForIdle();
				await TypeAsync(SUT, "b");

				GetTextWithoutFinalEop(SUT.Document, out var text);
				Assert.AreEqual("a\r\rb", text);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Repeated_Cr_Or_Lf_Input_Preserves_Two_Paragraph_Breaks()
		{
			var SUT = new RichEditBox();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();

				SUT.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				foreach (var lineEnding in new[] { '\r', '\n' })
				{
					SUT.Document.SetText(TextSetOptions.None, "a");
					SUT.Document.Selection.SetRange(1, 1);
					RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, lineEnding);
					await WindowHelper.WaitForIdle();
					RaiseKey(SUT, VirtualKey.None, VirtualKeyModifiers.None, lineEnding);
					await WindowHelper.WaitForIdle();
					await TypeAsync(SUT, "b");

					GetTextWithoutFinalEop(SUT.Document, out var text);
					Assert.AreEqual("a\r\rb", text);
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on RichEditBox focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ReadOnly_Ignores_Typing()
		{
			var SUT = new RichEditBox { IsReadOnly = true };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await TypeAsync(SUT, "abc");

			GetTextWithoutFinalEop(SUT.Document, out var text);
			Assert.AreEqual(string.Empty, text);
		}

		#endregion
#endif
	}
}
