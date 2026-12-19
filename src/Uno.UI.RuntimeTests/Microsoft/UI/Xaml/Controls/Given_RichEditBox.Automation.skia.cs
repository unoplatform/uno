#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DirectUI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_RichEditBox
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/3848")]
	[DataRow(false)]
	[DataRow(true)]
	public void When_Public_And_Editor_TextEdit_Events_Share_One_Listener(bool listening)
	{
		var peer = new RichEditBoxAutomationPeer(new RichEditBox());
		var listener = new TextEditAutomationListener { IsListening = listening };
		var previous = AutomationPeer.TestAutomationPeerListener;
		try
		{
			AutomationPeer.TestAutomationPeerListener = listener;
			peer.RaiseTextEditTextChangedEvent(AutomationTextEditChangeType.AutoCorrect, new[] { "public" });
			peer.RaisePlatformTextEditTextChangedEvent(AutomationTextEditChangeType.Composition, new[] { "editor" });
			peer.RaiseStructureChangedEvent(AutomationStructureChangeType.ChildrenInvalidated, null);

			Assert.HasCount(listening ? 2 : 1, listener.TextEditChanges);
			Assert.AreEqual(AutomationTextEditChangeType.AutoCorrect, listener.TextEditChanges[0].ChangeType);
			CollectionAssert.AreEqual(new[] { "public" }, listener.TextEditChanges[0].ChangedData);
			if (listening)
			{
				Assert.AreEqual(AutomationTextEditChangeType.Composition, listener.TextEditChanges[1].ChangeType);
				CollectionAssert.AreEqual(new[] { "editor" }, listener.TextEditChanges[1].ChangedData);
			}
			CollectionAssert.AreEqual(new[] { AutomationEvents.StructureChanged }, listener.Events);
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
		}
	}

	[TestMethod]
	public void When_Accessibility_Text_Input_Exceeds_Source_Limit_Is_Rejected()
	{
		var editor = new RichEditBox { MaxLength = 4 };
		editor.Document.SetText(TextSetOptions.None, "ab");
		editor.Document.Selection.SetRange(1, 1);

		Assert.IsFalse(editor.ApplyAccessibilityTextInput("a123456789b", 10, 10));
		Assert.AreEqual("ab", editor.Document.GetTextInRange(0, editor.Document.TextLength));
	}

	[TestMethod]
	public async Task When_Automation_TextEdit_Uses_Active_IME_Ranges_And_Events()
	{
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = RichEditBox.SetImeExtensionForTesting(fake);
		var listener = new TextEditAutomationListener();
		var sut = new RichEditBox();
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "AB");
			sut.Document.Selection.SetRange(1, 1);
			sut.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			Assert.IsNotNull(peer);
			var textEditProvider = peer.GetPattern(PatternInterface.TextEdit) as ITextEditProvider;
			Assert.IsNotNull(textEditProvider);
			Assert.AreSame(peer.GetPattern(PatternInterface.Text), textEditProvider);
			var provider = textEditProvider!;

			AutomationPeer.TestAutomationPeerListener = listener;
			fake.SimulateCompositionStart();
			fake.SimulateCompositionUpdate("nihao", cursorPosition: 2, resolvedLength: 2);

			Assert.AreEqual("nihao", provider.GetActiveComposition().GetText(-1));
			Assert.AreEqual("hao", provider.GetConversionTarget().GetText(-1));
			Assert.AreEqual(AutomationTextEditChangeType.Composition, listener.TextEditChanges[0].ChangeType);
			CollectionAssert.AreEqual(new[] { "nihao" }, listener.TextEditChanges[0].ChangedData);
			Assert.AreEqual(1, listener.Events.Count(eventId => eventId == AutomationEvents.ConversionTargetChanged));

			fake.SimulateCompositionComplete("你好");

			Assert.IsNull(provider.GetActiveComposition());
			Assert.IsNull(provider.GetConversionTarget());
			Assert.AreEqual(AutomationTextEditChangeType.CompositionFinalized, listener.TextEditChanges[1].ChangeType);
			CollectionAssert.AreEqual(new[] { "你好" }, listener.TextEditChanges[1].ChangedData);
			Assert.AreEqual(2, listener.Events.Count(eventId => eventId == AutomationEvents.ConversionTargetChanged));
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Automation_Range_Contains_Link_And_Image_Children()
	{
		var sut = new RichEditBox { Width = 320, Height = 140 };
		var confirmationCount = 0;
		sut.LinkConfirmationForTesting = _ =>
		{
			confirmationCount++;
			return Task.FromResult(false);
		};
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "prefix link suffix");
			sut.Document.GetRange(7, 11).Link = "\"javascript:alert(1)\"";
			sut.Document.GetRange(sut.Document.TextLength, sut.Document.TextLength)
				.InsertImage(20, 14, 10, VerticalCharacterAlignment.Baseline, "logo", CreateImageStream(Microsoft.UI.Colors.Red));
			await WindowHelper.WaitForIdle();

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = peer?.GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(peer);
			Assert.IsNotNull(textProvider);
			var provider = textProvider!;

			var firstChildren = provider.DocumentRange.GetChildren();
			var secondChildren = provider.DocumentRange.GetChildren();
			Assert.HasCount(2, firstChildren);
			Assert.HasCount(2, secondChildren);

			var linkProvider = firstChildren.Single(child =>
				child.AutomationPeer?.GetAutomationControlType() == AutomationControlType.Hyperlink);
			var imageProvider = firstChildren.Single(child =>
				child.AutomationPeer?.GetAutomationControlType() == AutomationControlType.Image);
			var secondLink = secondChildren.Single(child =>
				child.AutomationPeer?.GetAutomationControlType() == AutomationControlType.Hyperlink);
			var secondImage = secondChildren.Single(child =>
				child.AutomationPeer?.GetAutomationControlType() == AutomationControlType.Image);

			Assert.AreSame(linkProvider.AutomationPeer, secondLink.AutomationPeer);
			Assert.AreSame(imageProvider.AutomationPeer, secondImage.AutomationPeer);
			Assert.AreEqual("link", linkProvider.AutomationPeer?.GetName());
			Assert.AreEqual("logo", imageProvider.AutomationPeer?.GetName());
			var linkRange = provider.RangeFromChild(linkProvider);
			var imageRange = provider.RangeFromChild(imageProvider);
			var linkTextChild = linkProvider.AutomationPeer?.GetPattern(PatternInterface.TextChild) as ITextChildProvider;
			var imageTextChild = imageProvider.AutomationPeer?.GetPattern(PatternInterface.TextChild) as ITextChildProvider;
			Assert.AreEqual("link", linkRange.GetText(-1));
			Assert.AreEqual("logo", imageRange.GetText(-1));
			Assert.IsNotNull(linkTextChild);
			Assert.IsNotNull(imageTextChild);
			var linkChild = linkTextChild!;
			var imageChild = imageTextChild!;
			Assert.AreSame(peer, linkChild.TextContainer.AutomationPeer);
			Assert.AreSame(peer, imageChild.TextContainer.AutomationPeer);
			Assert.IsTrue(linkChild.TextRange.Compare(linkRange));
			Assert.IsTrue(imageChild.TextRange.Compare(imageRange));
			var movedTextChildRange = linkChild.TextRange;
			movedTextChildRange.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, 1);
			Assert.AreEqual("link", provider.RangeFromChild(linkProvider).GetText(-1));
			Assert.AreEqual("link", linkChild.TextRange.GetText(-1));
			Assert.IsInstanceOfType<IInvokeProvider>(linkProvider.AutomationPeer?.GetPattern(PatternInterface.Invoke));
			Assert.IsNull(imageProvider.AutomationPeer?.GetPattern(PatternInterface.Invoke));

			((IInvokeProvider)linkProvider.AutomationPeer!.GetPattern(PatternInterface.Invoke)!).Invoke();
			Assert.AreEqual(1, confirmationCount);

			sut.Document.GetRange(0, 0).SetText(TextSetOptions.None, "X");
			await WindowHelper.WaitForIdle();

			var rebasedChildren = provider.DocumentRange.GetChildren();
			var rebasedLink = rebasedChildren.Single(child =>
				child.AutomationPeer?.GetAutomationControlType() == AutomationControlType.Hyperlink);
			Assert.AreSame(linkProvider.AutomationPeer, rebasedLink.AutomationPeer);
			Assert.AreEqual("link", provider.RangeFromChild(rebasedLink).GetText(-1));
			Assert.AreEqual("link", linkChild.TextRange.GetText(-1));
			Assert.AreEqual("logo", imageChild.TextRange.GetText(-1));

			sut.Document.GetRange(8, 12).Link = string.Empty;
			await WindowHelper.WaitForIdle();

			Assert.HasCount(1, provider.DocumentRange.GetChildren());
			Assert.IsNull(provider.RangeFromChild(linkProvider));
			Assert.AreEqual("link", linkChild.TextRange.GetText(-1));
			Assert.AreEqual("logo", imageChild.TextRange.GetText(-1));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Automation_Range_Enclosing_Element_Uses_Innermost_Text_Object()
	{
		var sut = new RichEditBox { Width = 320, Height = 140 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "prefix link suffix ");
			sut.Document.GetRange(7, 11).Link = "\"https://example.com\"";
			sut.Document.GetRange(sut.Document.TextLength, sut.Document.TextLength)
				.InsertImage(20, 14, 10, VerticalCharacterAlignment.Baseline, "logo", CreateImageStream(Microsoft.UI.Colors.Red));
			await WindowHelper.WaitForIdle();

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = peer?.GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(peer);
			Assert.IsNotNull(textProvider);
			var provider = textProvider!;
			var children = provider.DocumentRange.GetChildren();
			var linkProvider = children.Single(child =>
				child.AutomationPeer?.GetAutomationControlType() == AutomationControlType.Hyperlink);
			var imageProvider = children.Single(child =>
				child.AutomationPeer?.GetAutomationControlType() == AutomationControlType.Image);
			var linkRange = provider.RangeFromChild(linkProvider);
			var imageRange = provider.RangeFromChild(imageProvider);

			Assert.AreSame(linkProvider.AutomationPeer, linkRange.GetEnclosingElement().AutomationPeer);
			var interior = linkRange.Clone();
			interior.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, 1);
			interior.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, -1);
			Assert.AreSame(linkProvider.AutomationPeer, interior.GetEnclosingElement().AutomationPeer);

			var partial = linkRange.Clone();
			partial.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
			Assert.AreSame(peer, partial.GetEnclosingElement().AutomationPeer);

			var caret = linkRange.Clone();
			caret.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, 1);
			caret.MoveEndpointByRange(
				TextPatternRangeEndpoint.End,
				caret,
				TextPatternRangeEndpoint.Start);
			Assert.AreSame(linkProvider.AutomationPeer, caret.GetEnclosingElement().AutomationPeer);

			Assert.AreSame(imageProvider.AutomationPeer, imageRange.GetEnclosingElement().AutomationPeer);
			var imageInterior = imageRange.Clone();
			imageInterior.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, 1);
			imageInterior.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, -1);
			Assert.AreSame(imageProvider.AutomationPeer, imageInterior.GetEnclosingElement().AutomationPeer);

			var imagePartial = imageRange.Clone();
			imagePartial.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
			Assert.AreSame(peer, imagePartial.GetEnclosingElement().AutomationPeer);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Automation_TextRange2_Shows_Available_RichEditBox_Flyouts()
	{
		var contextFlyout = new MenuFlyout();
		contextFlyout.Items.Add(new MenuFlyoutItem { Text = "Context" });
		var selectionFlyout = new MenuFlyout();
		selectionFlyout.Items.Add(new MenuFlyoutItem { Text = "Selection" });
		var sut = new RichEditBox
		{
			Width = 320,
			Height = 140,
			ContextFlyout = contextFlyout,
			SelectionFlyout = selectionFlyout,
		};
		var contextOpened = 0;
		var selectionOpened = 0;
		var contextMenuOpening = 0;
		contextFlyout.Opened += (_, _) => contextOpened++;
		selectionFlyout.Opened += (_, _) => selectionOpened++;
		sut.ContextMenuOpening += (_, args) =>
		{
			contextMenuOpening++;
			Assert.IsGreaterThanOrEqualTo(0, args.CursorLeft);
			Assert.IsGreaterThanOrEqualTo(0, args.CursorTop);
		};

		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "context menu");
			sut.Document.Selection.SetRange(0, 0);
			await WindowHelper.WaitForIdle();

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = peer?.GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(textProvider);
			var provider = textProvider!;
			var range = provider.DocumentRange.FindText("context", backward: false, ignoreCase: false);
			var range2 = range as ITextRangeProvider2;
			Assert.IsNotNull(range2);
			var provider2 = range2!;

			provider2.ShowContextMenu();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, contextOpened);
			Assert.AreEqual(1, contextMenuOpening);
			Assert.AreEqual(0, sut.Document.Selection.StartPosition);
			Assert.AreEqual(0, sut.Document.Selection.EndPosition);
			contextFlyout.Hide();
			await WindowHelper.WaitForIdle();

			sut.ContextFlyout = null;
			provider2.ShowContextMenu();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, selectionOpened);
			selectionFlyout.Hide();
			await WindowHelper.WaitForIdle();

			sut.SelectionFlyout = null!;
			sut.IsSpellCheckEnabled = false;
			var proofingFlyout = (MenuFlyout)sut.ProofingMenuFlyout;
			var proofingOpened = 0;
			proofingFlyout.Items.Add(new MenuFlyoutItem { Text = "Proofing" });
			proofingFlyout.Opened += (_, _) => proofingOpened++;
			var caret = range.Clone();
			caret.MoveEndpointByRange(
				TextPatternRangeEndpoint.End,
				caret,
				TextPatternRangeEndpoint.Start);

			((ITextRangeProvider2)caret).ShowContextMenu();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, proofingOpened);
			proofingFlyout.Hide();
			await WindowHelper.WaitForIdle();
			proofingFlyout.Items.Clear();

			((ITextRangeProvider2)caret).ShowContextMenu();
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(TextUnit.Line)]
	[DataRow(TextUnit.Paragraph)]
	public async Task When_Automation_Range_Reaches_The_Final_Paragraph_Mark(TextUnit unit)
	{
		var sut = new RichEditBox { Width = 300, Height = 100 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "first\rlast");
			await WindowHelper.WaitForIdle();

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = peer?.GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(textProvider);
			var documentRange = textProvider.DocumentRange;

			ITextRangeProvider CaretAt(int offset)
			{
				var caret = documentRange.Clone();
				caret.MoveEndpointByRange(TextPatternRangeEndpoint.End, caret, TextPatternRangeEndpoint.Start);
				caret.Move(TextUnit.Character, offset);
				return caret;
			}

			foreach (var offset in new[] { 6, 8, 10 })
			{
				var range = CaretAt(offset);
				range.ExpandToEnclosingUnit(unit);
				Assert.AreEqual("last", range.GetText(-1), $"caret at {offset}");
				Assert.AreEqual(0, range.CompareEndpoints(TextPatternRangeEndpoint.End, documentRange, TextPatternRangeEndpoint.End));
			}

			var first = CaretAt(1);
			first.ExpandToEnclosingUnit(unit);
			Assert.AreEqual("first\r", first.GetText(-1));

			var extended = CaretAt(0);
			Assert.AreEqual(10, extended.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 50));
			Assert.AreEqual("first\rlast", extended.GetText(-1));
			Assert.AreEqual(0, extended.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 1));
			Assert.AreEqual(0, extended.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Paragraph, 1));
			Assert.AreEqual(0, extended.CompareEndpoints(TextPatternRangeEndpoint.End, documentRange, TextPatternRangeEndpoint.End));

			var moved = CaretAt(10);
			Assert.AreEqual(0, moved.Move(TextUnit.Character, 1));
			Assert.AreEqual(string.Empty, moved.GetText(-1));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26849")]
	public async Task When_Automation_Range_Moves_It_Spans_The_Next_Unit()
	{
		// Port of WinUI's RichEditBoxAutomationIntegrationTests::TextRangeMove.
		var sut = new RichEditBox { Width = 400, Height = 200, FontSize = 30 };
		try
		{
			sut.Document.SetText(TextSetOptions.None, "01 23\r 456 7 \r8 9");
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await WindowHelper.WaitForIdle();

			var textProvider = FrameworkElementAutomationPeer.CreatePeerForElement(sut).GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(textProvider);
			var range = textProvider.DocumentRange;
			range.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
			Assert.AreEqual(1, range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 1));
			Assert.AreEqual("0", range.GetText(-1));

			void Move(TextUnit unit, int count, int expectedMoved, string expectedText)
			{
				Assert.AreEqual(expectedMoved, range.Move(unit, count), $"Move({unit}, {count})");
				Assert.AreEqual(expectedText, range.GetText(-1), $"Move({unit}, {count})");
			}

			Move(TextUnit.Character, 1, 1, "1");
			Move(TextUnit.Word, 1, 1, "23");
			Move(TextUnit.Word, 1, 1, "\r");
			Move(TextUnit.Line, 1, 1, " 456 7 \r");
			Move(TextUnit.Line, 1, 1, "8 9");
			Move(TextUnit.Word, 1, 1, "9");
			// No unit follows, so the range stays where it is.
			Move(TextUnit.Word, 1, 0, "9");
			Move(TextUnit.Character, 1, 0, "9");
			Move(TextUnit.Character, -2, -2, "8");
			Move(TextUnit.Word, -3, -3, "456 ");
			Move(TextUnit.Line, -1, -1, "01 23\r");
			Move(TextUnit.Word, -1, 0, "01 23\r");
			Move(TextUnit.Character, -1, 0, "01 23\r");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Automation_Ranges_Are_Retained_They_Rebase_With_The_Document()
	{
		const string firstLinkText = "first-link";
		const string secondLinkText = "second-link";
		var sut = new RichEditBox { Width = 420, Height = 140, TextWrapping = TextWrapping.NoWrap };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			var text = $"prefix {firstLinkText} middle {secondLinkText} suffix";
			var firstLinkStart = text.IndexOf(firstLinkText, StringComparison.Ordinal);
			var secondLinkStart = text.IndexOf(secondLinkText, StringComparison.Ordinal);
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(firstLinkStart, firstLinkStart + firstLinkText.Length).Link = "\"https://contoso.example/shared\"";
			sut.Document.GetRange(secondLinkStart, secondLinkStart + secondLinkText.Length).Link = "\"https://contoso.example/shared\"";
			using (var stream = CreateImageStream(Microsoft.UI.Colors.Red))
			{
				sut.Document.GetRange(sut.Document.TextLength, sut.Document.TextLength)
					.InsertImage(20, 14, 10, VerticalCharacterAlignment.Baseline, "retained image", stream);
			}
			await WindowHelper.WaitForIdle();

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = peer?.GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(textProvider);

			var documentRange = textProvider.DocumentRange;
			var secondRange = documentRange.FindText(secondLinkText, backward: false, ignoreCase: false);
			var secondClone = secondRange?.Clone();
			var children = documentRange.GetChildren();
			var firstLink = children.Single(child => child.AutomationPeer?.GetName() == firstLinkText);
			var secondLink = children.Single(child => child.AutomationPeer?.GetName() == secondLinkText);
			var firstChildRange = textProvider.RangeFromChild(firstLink);
			var secondChildRange = textProvider.RangeFromChild(secondLink);
			Assert.IsNotNull(secondRange);
			Assert.IsNotNull(secondClone);
			Assert.AreEqual(secondLinkText, secondChildRange.GetText(-1));

			sut.Document.GetRange(0, 0).Text = "head ";
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(secondLinkText, secondRange.GetText(-1));
			Assert.AreEqual(secondLinkText, secondClone.GetText(-1));
			Assert.IsTrue(secondRange.Compare(secondClone));
			Assert.AreEqual(
				0,
				secondRange.CompareEndpoints(
					TextPatternRangeEndpoint.Start,
					secondClone,
					TextPatternRangeEndpoint.Start));
			Assert.AreEqual(true, secondRange.GetAttributeValue((int)AutomationTextAttributesEnum.LinkAttribute));
			Assert.AreEqual(secondLinkText, secondChildRange.GetText(-1));
			Assert.AreEqual(
				secondLinkText,
				documentRange.FindAttribute(
					(int)AutomationTextAttributesEnum.LinkAttribute,
					true,
					backward: true)?.GetText(-1));
			secondRange.GetBoundingRectangles(out var rectangles);
			Assert.IsGreaterThanOrEqualTo(4, rectangles.Length);

			sut.Document.GetText(TextGetOptions.None, out var currentText);
			var currentSecondStart = currentText.IndexOf(secondLinkText, StringComparison.Ordinal);
			sut.Document.GetRange(currentSecondStart - 1, currentSecondStart - 1).Text = "inserted ";
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(secondLinkText, secondRange.GetText(-1));
			Assert.AreEqual(secondLinkText, secondChildRange.GetText(-1));
			Assert.AreEqual(secondLinkText, documentRange.FindText(secondLinkText, false, false)?.GetText(-1));

			sut.Document.GetText(TextGetOptions.None, out currentText);
			var currentFirstStart = currentText.IndexOf(firstLinkText, StringComparison.Ordinal);
			sut.Document.GetRange(currentFirstStart, currentFirstStart + firstLinkText.Length + 1).Text = string.Empty;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(string.Empty, firstChildRange.GetText(-1));
			Assert.AreEqual(secondLinkText, secondRange.GetText(-1));
			Assert.AreEqual(secondLinkText, secondChildRange.GetText(-1));
			Assert.HasCount(2, documentRange.GetChildren());
			Assert.IsNull(textProvider.RangeFromChild(firstLink));

			sut.Document.Undo();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(secondLinkText, secondRange.GetText(-1));
			Assert.AreEqual(secondLinkText, secondClone.GetText(-1));
			Assert.HasCount(3, documentRange.GetChildren());

			var moved = secondRange.Clone();
			Assert.AreEqual(1, moved.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, 1));
			Assert.AreEqual("econd-link", moved.GetText(-1));
			moved.MoveEndpointByRange(
				TextPatternRangeEndpoint.Start,
				secondRange,
				TextPatternRangeEndpoint.Start);
			Assert.IsTrue(moved.Compare(secondRange));
			Assert.AreEqual(1, moved.Move(TextUnit.Character, 1));
			Assert.IsFalse(moved.Compare(secondRange));

			var expanded = secondRange.Clone();
			expanded.ExpandToEnclosingUnit(TextUnit.Format);
			Assert.AreEqual(secondLinkText, expanded.GetText(-1));
			secondRange.Select();
			Assert.AreEqual(secondLinkText, sut.Document.Selection.Text);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Automation_Text_Object_Scrolls_Into_View()
	{
		var sut = new RichEditBox
		{
			Width = 180,
			Height = 60,
			TextWrapping = TextWrapping.NoWrap,
		};
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			var prefix = string.Join('\r', Enumerable.Range(0, 20).Select(index => $"Line {index:D2}")) + "\r";
			sut.Document.SetText(TextSetOptions.None, prefix + "link");
			sut.Document.GetRange(prefix.Length, prefix.Length + 4).Link = "\"javascript:alert(1)\"";
			await WindowHelper.WaitForIdle();

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = peer?.GetPattern(PatternInterface.Text) as ITextProvider;
			var linkProvider = textProvider?.DocumentRange.GetChildren().Single();
			var linkPeer = linkProvider?.AutomationPeer;
			Assert.IsNotNull(textProvider);
			Assert.IsNotNull(linkProvider);
			Assert.IsNotNull(linkPeer);
			Assert.IsTrue(linkPeer.IsOffscreen());

			var linkRange = textProvider.RangeFromChild(linkProvider);
			linkRange.ScrollIntoView(alignToTop: false);
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(linkPeer.IsOffscreen());
			var bounds = linkPeer.GetBoundingRectangle();
			Assert.IsGreaterThan(0, bounds.Width);
			Assert.IsGreaterThan(0, bounds.Height);

			linkPeer.SetFocus();
			Assert.AreEqual(prefix.Length, sut.Document.Selection.StartPosition);
			Assert.AreEqual(prefix.Length + 4, sut.Document.Selection.EndPosition);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "No automation client listening")]
	[DataRow(true, DisplayName = "An automation client listening")]
	public async Task When_Edited_Then_Spelling_Suggestions_Are_Computed_Only_When_Read(bool listening)
	{
		var service = new CountingSpellCheckingService();
		UnicodeText.SpellCheckingServiceOverrideForTesting = service;
		var previous = AutomationPeer.TestAutomationPeerListener;
		AutomationPeer.TestAutomationPeerListener = new TextEditAutomationListener { IsListening = listening };
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "typo one typo two typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;

			for (var i = 0; i < 3; i++)
			{
				sut.Document.Selection.SetRange(8, 8);
				sut.Document.Selection.SetText(TextSetOptions.None, "x");
				await WindowHelper.WaitForIdle();
			}

			var annotations = (IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!;
			Assert.HasCount(3, annotations);
			Assert.AreEqual(0, service.SuggestionCalls, "Edits and annotation queries compute no suggestions.");

			Assert.AreEqual("type, typo-fix", annotations[1].AutomationPeer!.GetHelpText());
			Assert.AreEqual("type, typo-fix", annotations[1].AutomationPeer!.GetHelpText());
			Assert.AreEqual(1, service.SuggestionCalls, "Reading a help text computes that word's suggestions, once.");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Text_Before_A_Flagged_Word_Changes_Then_Its_Annotation_Is_Kept()
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		var listener = new TextEditAutomationListener { IsListening = true };
		AutomationPeer.TestAutomationPeerListener = listener;
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "abc typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;
			var textProvider2 = (ITextProvider2)textProvider;
			IRawElementProviderSimple[] Annotations() => (IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!;
			var before = Annotations().Single().AutomationPeer;
			listener.Events.Clear();

			// Two edits before the word: the second one's refresh sees the layout of the first.
			for (var i = 0; i < 2; i++)
			{
				sut.Document.Selection.SetRange(0, 0);
				sut.Document.Selection.SetText(TextSetOptions.None, "x");
				await WindowHelper.WaitForIdle();
			}

			var after = Annotations().Single();
			Assert.AreSame(before, after.AutomationPeer, "The moved word keeps its annotation.");
			Assert.AreEqual("typo", textProvider2.RangeFromAnnotation(after)!.GetText(-1));
			Assert.IsFalse(listener.Events.Contains(AutomationEvents.StructureChanged), "No flagged word appeared or went away.");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Flagged_Word_Corrected_Without_A_Listener_Then_Its_Annotation_Is_Gone()
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		AutomationPeer.TestAutomationPeerListener = new TextEditAutomationListener { IsListening = false };
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "abc typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;
			IRawElementProviderSimple[] Annotations() => (IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!;
			Assert.HasCount(1, Annotations());

			sut.Document.Selection.SetRange(4, 8);
			sut.Document.Selection.SetText(TextSetOptions.None, "type");
			await WindowHelper.WaitForIdle();

			Assert.HasCount(0, Annotations(), "A client asking after the edit sees the current text.");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("fix first", false, "1,2")]
	[DataRow("fix middle", false, "0,2")]
	[DataRow("fix last", false, "0,1")]
	[DataRow("delete first", false, "1,2")]
	[DataRow("insert before", false, "N,0,1,2")]
	[DataRow("paste over two", false, "2")]
	[DataRow("undo a fix", false, "N,1,2")]
	[DataRow("enter in the middle", false, "N,N,N")]
	[DataRow("fix first", true, "1,2")]
	[DataRow("insert before", true, "N,0,1,2")]
	[DataRow("paste over two", true, "2")]
	public async Task When_Edited_Then_Each_Spelling_Error_Keeps_Its_Own_Annotation(string edit, bool listening, string expected)
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		AutomationPeer.TestAutomationPeerListener = new TextEditAutomationListener { IsListening = listening };
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			// Three identical misspellings, at 0, 7 and 14.
			sut.Document.SetText(TextSetOptions.None, "typo a typo b typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;
			AutomationPeer[] Annotations() => ((IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!).Select(a => a.AutomationPeer!).ToArray();
			var before = Annotations();
			Assert.HasCount(3, before);

			void Replace(int start, int end, string text)
			{
				sut.Document.Selection.SetRange(start, end);
				sut.Document.Selection.SetText(TextSetOptions.None, text);
			}

			switch (edit)
			{
				case "fix first": Replace(0, 4, "type"); break;
				case "fix middle": Replace(7, 11, "type"); break;
				case "fix last": Replace(14, 18, "type"); break;
				case "delete first": Replace(0, 5, ""); break;
				case "insert before": Replace(0, 0, "typo "); break;
				case "paste over two": Replace(0, 11, "x"); break;
				// A paragraph break re-renders, and so drops the peers of, the whole paragraph.
				case "enter in the middle": Replace(6, 6, "\r"); break;
				case "undo a fix":
					Replace(0, 4, "type");
					await WindowHelper.WaitForIdle();
					Annotations();
					sut.Document.Undo();
					break;
			}
			await WindowHelper.WaitForIdle();

			var after = Annotations();
			var tokens = expected.Split(',');
			Assert.HasCount(tokens.Length, after, $"{edit}: the annotations after the edit");
			for (var i = 0; i < tokens.Length; i++)
			{
				if (tokens[i] == "N")
				{
					CollectionAssert.DoesNotContain(before, after[i], $"{edit}: annotation {i} is a new one");
				}
				else
				{
					Assert.AreSame(before[int.Parse(tokens[i], System.Globalization.CultureInfo.InvariantCulture)], after[i], $"{edit}: annotation {i} is the word's own");
				}
			}
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("fix first", "1,2")]
	[DataRow("fix middle", "0,2")]
	[DataRow("delete first", "1,2")]
	[DataRow("insert before", "0,1,2")]
	[DataRow("paste over two", "2")]
	public async Task When_Queried_Right_After_An_Edit_Then_No_Dropped_Peer_Is_Handed_Out(string edit, string expected)
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		AutomationPeer.TestAutomationPeerListener = new TextEditAutomationListener { IsListening = false };
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "typo a typo b typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;
			AutomationPeer[] Annotations() => ((IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!).Select(a => a.AutomationPeer!).ToArray();
			AutomationPeer[] SpellingChildren() => peer.GetChildren()!.OfType<RichEditBoxSpellingErrorAutomationPeer>().ToArray<AutomationPeer>();
			var before = Annotations();
			Assert.HasCount(3, before);

			var (start, end, text) = edit switch
			{
				"fix first" => (0, 4, "type"),
				"fix middle" => (7, 11, "type"),
				"delete first" => (0, 5, ""),
				"insert before" => (0, 0, "typo "),
				_ => (0, 11, "x"),
			};
			sut.Document.Selection.SetRange(start, end);
			sut.Document.Selection.SetText(TextSetOptions.None, text);

			// No layout in between: what a client reacting to the text change gets.
			var expectedPeers = expected.Split(',').Select(i => before[int.Parse(i, System.Globalization.CultureInfo.InvariantCulture)]).ToArray();
			CollectionAssert.AreEqual(expectedPeers, Annotations(), $"{edit}: the annotations right after the edit");
			CollectionAssert.AreEqual(expectedPeers, SpellingChildren(), $"{edit}: the children right after the edit");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "Edit, then the draw")]
	[DataRow(true, DisplayName = "Edit, a layout and a query, then the draw")]
	public async Task When_A_Flagged_Word_Appears_Then_StructureChanged_Is_Raised_Once(bool queryBeforeDraw)
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		var listener = new TextEditAutomationListener { IsListening = true };
		AutomationPeer.TestAutomationPeerListener = listener;
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "abc typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;
			int AnnotationCount() => ((IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!).Length;
			Assert.AreEqual(1, AnnotationCount());
			listener.Events.Clear();

			sut.Document.Selection.SetRange(8, 8);
			sut.Document.Selection.SetText(TextSetOptions.None, " typo");
			if (queryBeforeDraw)
			{
				// The refresh this query makes from the new layout must not use the change up.
				sut.UpdateLayout();
				Assert.AreEqual(2, AnnotationCount());
			}
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(2, AnnotationCount());
			Assert.AreEqual(1, listener.Events.Count(e => e == AutomationEvents.StructureChanged), "One StructureChanged for the new flagged word.");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Box_Is_Not_Drawn_Then_StructureChanged_Is_Still_Raised()
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		var listener = new TextEditAutomationListener { IsListening = true };
		AutomationPeer.TestAutomationPeerListener = listener;
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			// A parent with Opacity 0 isn't drawn, nor is anything under it; it is still laid out.
			WindowHelper.WindowContent = new Grid { Opacity = 0, Children = { sut } };
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "abc typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;
			int AnnotationCount() => ((IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!).Length;
			Assert.AreEqual(1, AnnotationCount());
			listener.Events.Clear();

			// An edit by code (or by a UI Automation client): the box is laid out but never drawn.
			sut.Document.Selection.SetRange(8, 8);
			sut.Document.Selection.SetText(TextSetOptions.None, " typo");
			await WindowHelper.WaitForIdle();
			await global::Uno.UI.RuntimeTests.Helpers.UITestHelper.WaitForRender(2);

			Assert.AreEqual(1, listener.Events.Count(e => e == AutomationEvents.StructureChanged), "One StructureChanged for the new flagged word.");
			Assert.AreEqual(2, AnnotationCount());
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Template_Is_Applied_Again_Between_An_Edit_And_Its_Draw_Then_Peers_Still_Follow()
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		var listener = new TextEditAutomationListener { IsListening = true };
		AutomationPeer.TestAutomationPeerListener = listener;
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "abc typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;
			int AnnotationCount() => ((IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!).Length;
			Assert.AreEqual(1, AnnotationCount());
			var oldBlock = ((IImeSessionHost)sut).TextBoxView!.DisplayBlock;
			listener.Events.Clear();

			sut.Document.Selection.SetRange(8, 8);
			sut.Document.Selection.SetText(TextSetOptions.None, " typo");
			var template = sut.Template;
			sut.Template = null;
			sut.Template = template;
			await WindowHelper.WaitForIdle();
			Assert.AreNotSame(oldBlock, ((IImeSessionHost)sut).TextBoxView!.DisplayBlock, "The template made a new display block.");

			Assert.AreEqual(2, AnnotationCount(), "The new block's layout is read.");
			Assert.IsTrue(listener.Events.Contains(AutomationEvents.StructureChanged), "The change is raised once the new block is laid out.");

			listener.Events.Clear();
			sut.Document.Selection.SetRange(13, 13);
			sut.Document.Selection.SetText(TextSetOptions.None, " typo");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(3, AnnotationCount(), "A later edit is followed.");
			Assert.IsTrue(listener.Events.Contains(AutomationEvents.StructureChanged), "A later edit still raises it.");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Spell_Check_Is_Toggled_Then_StructureChanged_Is_Raised()
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		var listener = new TextEditAutomationListener { IsListening = true };
		AutomationPeer.TestAutomationPeerListener = listener;
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "abc typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;
			int AnnotationCount() => ((IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!).Length;
			Assert.AreEqual(1, AnnotationCount());
			listener.Events.Clear();

			// No edit to lay out: the change mustn't wait for a layout pass that may not come.
			sut.IsSpellCheckEnabled = false;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, listener.Events.Count(e => e == AutomationEvents.StructureChanged), "One StructureChanged when spell check is turned off.");
			Assert.AreEqual(0, AnnotationCount());

			listener.Events.Clear();
			sut.IsSpellCheckEnabled = true;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, listener.Events.Count(e => e == AutomationEvents.StructureChanged), "One StructureChanged when spell check is turned on.");
			Assert.AreEqual(1, AnnotationCount());
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Box_Leaves_The_Tree_Before_An_Edit_Is_Laid_Out_Then_StructureChanged_Is_Raised_When_It_Is_Back()
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		var listener = new TextEditAutomationListener { IsListening = true };
		AutomationPeer.TestAutomationPeerListener = listener;
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "abc typo");
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;
			int AnnotationCount() => ((IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!).Length;
			Assert.AreEqual(1, AnnotationCount());
			listener.Events.Clear();

			sut.Document.Selection.SetRange(8, 8);
			sut.Document.Selection.SetText(TextSetOptions.None, " typo");
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, listener.Events.Count(e => e == AutomationEvents.StructureChanged), "One StructureChanged once the edit is laid out.");
			Assert.AreEqual(2, AnnotationCount());
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "No edit waiting")]
	[DataRow(true, DisplayName = "An edit waiting for its layout")]
	public async Task When_Box_Is_Dropped_Before_An_Edit_Is_Laid_Out_Then_It_Is_Collected(bool edit)
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		var listener = new TextEditAutomationListener { IsListening = true };
		AutomationPeer.TestAutomationPeerListener = listener;
		try
		{
			var references = await EditThenDropRichEditBox(edit);
			// The test listener keeps the peers it was notified about.
			listener.PropertyChanges.Clear();
			await global::Uno.UI.RuntimeTests.Helpers.LeakTestHelper.CollectAsync(references);
			Assert.AreEqual(
				"",
				string.Join(", ", references.Where(r => r.IsAlive).Select(r => r.Target?.GetType().Name)),
				"The box, its peer and its display block are collected.");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static async Task<List<WeakReference>> EditThenDropRichEditBox(bool edit)
	{
		var sut = new RichEditBox { Width = 320, Height = 120 };
		WindowHelper.WindowContent = sut;
		await WindowHelper.WaitForLoaded(sut);
		sut.Document.SetText(TextSetOptions.None, "abc typo");
		await WindowHelper.WaitForIdle();
		var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
		_ = ((ITextProvider)peer.GetPattern(PatternInterface.Text)!).DocumentRange!.GetAttributeValue(
			(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute);

		if (edit)
		{
			sut.Document.Selection.SetRange(8, 8);
			sut.Document.Selection.SetText(TextSetOptions.None, " typo");
		}
		WindowHelper.WindowContent = new Button();
		var references = new List<WeakReference>
		{
			new(sut),
			new(peer),
			new(((IImeSessionHost)sut).TextBoxView!.DisplayBlock),
		};
		await WindowHelper.WaitForIdle();
		return references;
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Reads Uno's display block and its layout
	public async Task When_Flagged_Words_Are_Typed_With_A_Listener_Then_No_Old_Layout_Is_Kept()
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var previous = AutomationPeer.TestAutomationPeerListener;
		AutomationPeer.TestAutomationPeerListener = new TextEditAutomationListener { IsListening = true };
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			// ~20,000 characters: one layout of it is several megabytes.
			sut.Document.SetText(TextSetOptions.None, string.Join("\r", Enumerable.Repeat("lorem ipsum dolor sit amet consectetur", 500)));
			await WindowHelper.WaitForIdle();
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = (ITextProvider)peer.GetPattern(PatternInterface.Text)!;

			var displayBlock = ((IImeSessionHost)sut).TextBoxView!.DisplayBlock;
			var annotations = 0;
			async Task TypeFlaggedWord()
			{
				sut.Document.Selection.SetRange(0, 0);
				sut.Document.Selection.SetText(TextSetOptions.None, "typo ");
				await WindowHelper.WaitForIdle();
				// A client reads the annotations, so a peer exists for every flagged word, none of them read.
				annotations = ((IRawElementProviderSimple[])textProvider.DocumentRange!.GetAttributeValue((int)AutomationTextAttributesEnum.AnnotationObjectsAttribute)!).Length;
			}

			await TypeFlaggedWord();
			// Each keystroke's layout, while its new peer exists; one more keystroke makes none of them the current one.
			var layouts = new List<WeakReference>();
			const int Tracked = 12;
			for (var i = 0; i < Tracked; i++)
			{
				await TypeFlaggedWord();
				// The layout is a struct, boxed in ParsedText: what a holder would keep alive is what it references.
				layouts.Add(new WeakReference(typeof(UnicodeText).GetField("_lines", global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Instance)!.GetValue(displayBlock.ParsedText)));
			}
			await TypeFlaggedWord();

			// The peers under test exist: one per flagged word.
			Assert.AreEqual(2 + Tracked, annotations, "Annotations after the last keystroke.");
			await global::Uno.UI.RuntimeTests.Helpers.LeakTestHelper.CollectAsync(layouts, until: () => layouts.Count(l => l.IsAlive) <= 2);
			var alive = layouts.Count(l => l.IsAlive);
			Console.WriteLine($"{alive} of {Tracked} old layouts still alive.");
			// The peers hold no layout: allow one or two kept by the runtime (a conservative stack scan), not one per peer.
			Assert.IsLessThanOrEqualTo(2, alive, $"{alive} of {Tracked} old layouts are still alive.");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = previous;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Automation_Spelling_Annotations_Are_Exposed()
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new DeterministicSpellCheckingService();
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "correct typo");
			await WindowHelper.WaitForIdle();

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = peer?.GetPattern(PatternInterface.Text) as ITextProvider;
			var textProvider2 = textProvider as ITextProvider2;
			Assert.IsNotNull(textProvider);
			Assert.IsNotNull(textProvider2);

			var annotationTypes = textProvider.DocumentRange.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationTypesAttribute) as int[];
			var annotationObjects = textProvider.DocumentRange.GetAttributeValue(
				(int)AutomationTextAttributesEnum.AnnotationObjectsAttribute) as IRawElementProviderSimple[];
			Assert.IsNotNull(annotationTypes);
			Assert.IsNotNull(annotationObjects);
			CollectionAssert.AreEqual(new[] { (int)AnnotationType.SpellingError }, annotationTypes);
			Assert.HasCount(1, annotationObjects);

			var annotationPeer = annotationObjects[0].AutomationPeer;
			var annotationProvider = annotationPeer?.GetPattern(PatternInterface.Annotation) as IAnnotationProvider;
			Assert.IsNotNull(annotationPeer);
			Assert.IsNotNull(annotationProvider);
			Assert.AreEqual("typo", annotationPeer.GetName());
			Assert.AreEqual("type, typo-fix", annotationPeer.GetHelpText());
			Assert.AreEqual((int)AnnotationType.SpellingError, annotationProvider.AnnotationTypeId);
			Assert.AreEqual("Spelling error", annotationProvider.AnnotationTypeName);
			Assert.AreSame(peer, annotationProvider.Target.AutomationPeer);
			Assert.AreEqual("typo", textProvider2.RangeFromAnnotation(annotationObjects[0]).GetText(-1));

			var correctRange = textProvider.DocumentRange.FindText("correct", backward: false, ignoreCase: false);
			Assert.IsNotNull(correctRange);
			Assert.HasCount(
				0,
				(int[])correctRange.GetAttributeValue((int)AutomationTextAttributesEnum.AnnotationTypesAttribute));
			Assert.HasCount(
				0,
				(IRawElementProviderSimple[])correctRange.GetAttributeValue((int)AutomationTextAttributesEnum.AnnotationObjectsAttribute));
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(
		ConditionMode.Include,
		RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.Android)]
	public void When_Native_Accessibility_Text_Actions_Preserve_Direction_And_Validate_Ranges()
	{
		var sut = new RichEditBox();
		sut.Document.SetText(TextSetOptions.None, "abcdef");
		sut.Document.Selection.SetRange(5, 1);
		var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);

		Assert.IsNotNull(peer);
		Assert.IsNull(peer.GetPattern(PatternInterface.Value));
		sut.GetAccessibilitySelection(out var start, out var end, out var isBackward);

		Assert.AreEqual(1, start);
		Assert.AreEqual(5, end);
		Assert.IsTrue(isBackward);
		Assert.IsTrue(sut.ApplyAccessibilitySelection(2, 4, isBackward: true));
		Assert.AreEqual(2, sut.Document.Selection.StartPosition);
		Assert.AreEqual(4, sut.Document.Selection.EndPosition);
		Assert.IsTrue(sut.Document.Selection.Options.HasFlag(SelectionOptions.StartActive));

		Assert.IsTrue(sut.ApplyAccessibilityTextInput("xyz", 0, 2, isBackward: true));
		Assert.AreEqual("xyz", sut.GetAccessibilityText());
		Assert.AreEqual(0, sut.Document.Selection.StartPosition);
		Assert.AreEqual(2, sut.Document.Selection.EndPosition);
		Assert.IsTrue(sut.Document.Selection.Options.HasFlag(SelectionOptions.StartActive));

		sut.IsReadOnly = true;
		Assert.IsTrue(sut.ApplyAccessibilitySelection(0, 1));
		Assert.IsFalse(sut.ApplyAccessibilityTextInput("blocked", 0, 0));
		Assert.AreEqual("xyz", sut.GetAccessibilityText());
		Assert.AreEqual(0, sut.Document.Selection.StartPosition);
		Assert.AreEqual(1, sut.Document.Selection.EndPosition);

		Assert.IsFalse(sut.ApplyAccessibilitySelection(-1, 1));
		Assert.IsFalse(sut.ApplyAccessibilitySelection(2, 1));
		Assert.IsFalse(sut.ApplyAccessibilitySelection(0, 4));
		Assert.IsFalse(sut.ApplyAccessibilityTextInput("abc", -1, 1));
		Assert.IsFalse(sut.ApplyAccessibilityTextInput("abc", 2, 1));
		Assert.IsFalse(sut.ApplyAccessibilityTextInput("abc", 0, 4));
		Assert.AreEqual(0, sut.Document.Selection.StartPosition);
		Assert.AreEqual(1, sut.Document.Selection.EndPosition);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(
		ConditionMode.Include,
		RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.Android)]
	public async Task When_Native_Accessibility_Text_Actions_Respect_Protection_And_Raise_Events()
	{
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "abcdef");
			sut.Document.GetRange(2, 3).CharacterFormat.ProtectedText = FormatEffect.On;
			await WindowHelper.WaitForIdle();

			var textChanging = 0;
			var textChanged = 0;
			var selectionChanged = 0;
			sut.TextChanging += (_, _) => textChanging++;
			sut.TextChanged += (_, _) => textChanged++;
			sut.SelectionChanged += (_, _) => selectionChanged++;

			Assert.IsFalse(sut.ApplyAccessibilityTextInput("abXdef", 3, 3));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("abcdef", sut.GetAccessibilityText());
			Assert.AreEqual(0, textChanging);
			Assert.AreEqual(0, textChanged);

			Assert.IsTrue(sut.ApplyAccessibilitySelection(2, 3));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, selectionChanged);

			sut.Document.GetRange(2, 3).CharacterFormat.ProtectedText = FormatEffect.Off;
			await WindowHelper.WaitForIdle();
			textChanging = 0;
			textChanged = 0;
			Assert.IsTrue(sut.ApplyAccessibilityTextInput("abXdef", 3, 3));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("abXdef", sut.GetAccessibilityText());
			Assert.AreEqual(1, textChanging);
			Assert.AreEqual(1, textChanged);
			Assert.IsGreaterThanOrEqualTo(2, selectionChanged);

			sut.IsEnabled = false;
			Assert.IsFalse(sut.ApplyAccessibilitySelection(0, 1));
			Assert.IsFalse(sut.ApplyAccessibilityTextInput("blocked", 0, 0));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public void When_Automation_Range_Queries_Additional_Formatting_Attributes()
	{
		var sut = new RichEditBox
		{
			Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White),
		};
		sut.Document.SetText(TextSetOptions.None, "one\rtwo");
		sut.Document.GetRange(0, 3).CharacterFormat.BackgroundColor = Microsoft.UI.Colors.Red;
		var paragraph = sut.Document.GetRange(0, 3).ParagraphFormat;
		paragraph.SetIndents(3, 9, 12);
		paragraph.ListType = MarkerType.Bullet;
		paragraph.ListStyle = MarkerStyle.Minus;
		paragraph.AddTab(24, TabAlignment.Left, TabLeader.Spaces);
		paragraph.AddTab(48, TabAlignment.Right, TabLeader.Dashes);
		paragraph.RightToLeft = FormatEffect.On;

		var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
		var textProvider = peer?.GetPattern(PatternInterface.Text) as ITextProvider;
		Assert.IsNotNull(textProvider);
		var first = textProvider.DocumentRange.FindText("one", backward: false, ignoreCase: false);
		Assert.IsNotNull(first);

		Assert.AreEqual(255, first.GetAttributeValue((int)AutomationTextAttributesEnum.BackgroundColorAttribute));
		Assert.AreEqual(
			AutomationBulletStyle.DashBullet,
			first.GetAttributeValue((int)AutomationTextAttributesEnum.BulletStyleAttribute));
		Assert.AreEqual(9f, first.GetAttributeValue((int)AutomationTextAttributesEnum.IndentationLeadingAttribute));
		Assert.AreEqual(12f, first.GetAttributeValue((int)AutomationTextAttributesEnum.IndentationTrailingAttribute));
		CollectionAssert.AreEqual(
			new[] { 24d, 48d },
			(double[])first.GetAttributeValue((int)AutomationTextAttributesEnum.TabsAttribute));
		Assert.AreEqual(
			AutomationFlowDirections.RightToLeft,
			first.GetAttributeValue((int)AutomationTextAttributesEnum.TextFlowDirectionsAttribute));
		Assert.AreEqual(
			TextAttributeValueSentinel.Mixed,
			textProvider.DocumentRange.GetAttributeValue((int)AutomationTextAttributesEnum.BackgroundColorAttribute));
		Assert.AreEqual(
			TextAttributeValueSentinel.Mixed,
			textProvider.DocumentRange.GetAttributeValue((int)AutomationTextAttributesEnum.BulletStyleAttribute));

		sut.Document.Selection.SetRange(3, 0);
		var selection = textProvider.GetSelection()[0];
		Assert.AreEqual(
			AutomationActiveEnd.Start,
			selection.GetAttributeValue((int)AutomationTextAttributesEnum.SelectionActiveEndAttribute));
		sut.Document.Selection.SetRange(0, 3);
		selection = textProvider.GetSelection()[0];
		Assert.AreEqual(
			AutomationActiveEnd.End,
			selection.GetAttributeValue((int)AutomationTextAttributesEnum.SelectionActiveEndAttribute));
		Assert.AreEqual(
			AutomationActiveEnd.None,
			textProvider.DocumentRange.GetAttributeValue((int)AutomationTextAttributesEnum.SelectionActiveEndAttribute));
	}

	[TestMethod]
	public async Task When_Structure_Changes_Before_Child_Enumeration_And_Existing_Child_Name_Changes()
	{
		var sut = new RichEditBox { Width = 320, Height = 120 };
		var listener = new TextEditAutomationListener();
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, "one");
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			Assert.IsNotNull(peer);
			AutomationPeer.TestAutomationPeerListener = listener;

			sut.Document.GetRange(0, 3).Link = "\"https://example.com\"";
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(listener.Events.Contains(AutomationEvents.StructureChanged));
			var textProvider = peer.GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(textProvider);
			var child = textProvider.DocumentRange.GetChildren().Single();
			Assert.IsNotNull(child);
			var originalPeer = child.AutomationPeer;
			var originalBounds = originalPeer?.GetBoundingRectangle();

			sut.Document.GetRange(0, 3).Text = "two";
			await WindowHelper.WaitForIdle();

			var current = textProvider.DocumentRange.GetChildren().Single();
			Assert.AreSame(originalPeer, current.AutomationPeer);
			Assert.AreEqual("two", current.AutomationPeer?.GetName());
			Assert.IsTrue(listener.PropertyChanges.Any(change =>
				ReferenceEquals(change.Peer, originalPeer)
				&& change.Property == AutomationElementIdentifiers.NameProperty
				&& Equals(change.OldValue, "one")
				&& Equals(change.NewValue, "two")));

			sut.Document.GetRange(0, 0).SetText(
				TextSetOptions.FormatRtf,
				@"{\rtf1 a much longer prefix }");
			await WindowHelper.WaitForIdle();

			current = textProvider.DocumentRange.GetChildren().Single();
			Assert.AreSame(originalPeer, current.AutomationPeer);
			Assert.AreNotEqual(originalBounds, current.AutomationPeer?.GetBoundingRectangle());
			Assert.IsTrue(listener.PropertyChanges.Any(change =>
				ReferenceEquals(change.Peer, originalPeer)
				&& change.Property == AutomationElementIdentifiers.BoundingRectangleProperty));
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = null;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Duplicate_Image_Identity_Is_Repaired_The_Survivor_Keeps_Its_Peer()
	{
		var sut = new RichEditBox { Width = 320, Height = 120 };
		try
		{
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			using var stream = CreateImageStream(Microsoft.UI.Colors.Red);
			var image = InlineImageState.CreateFromStream(
				stream,
				width: 20,
				height: 14,
				ascent: 10,
				VerticalCharacterAlignment.Baseline,
				"duplicate image");
			var fragment = sut.Document.CreateInlineImageFragment(0, image);
			sut.Document.ReplaceRangeWithFragment(0, 0, fragment, sourceRange: null);
			sut.Document.ReplaceRangeWithFragment(1, 1, fragment, sourceRange: null);
			await WindowHelper.WaitForIdle();

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var textProvider = peer?.GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(textProvider);
			var initial = textProvider.DocumentRange.GetChildren();
			Assert.HasCount(2, initial);
			var removed = initial[0];
			var survivor = initial[1];
			Assert.AreNotSame(removed.AutomationPeer, survivor.AutomationPeer);

			sut.Document.GetRange(0, 1).Text = string.Empty;
			await WindowHelper.WaitForIdle();

			var current = textProvider.DocumentRange.GetChildren().Single();
			Assert.AreSame(survivor.AutomationPeer, current.AutomationPeer);
			Assert.AreNotSame(removed.AutomationPeer, current.AutomationPeer);
			Assert.IsNull(textProvider.RangeFromChild(removed));
			Assert.AreEqual("duplicate image", textProvider.RangeFromChild(survivor).GetText(-1));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24753")]
	public async Task When_Automation_Bounding_Rectangles_Follow_Internal_Scroll()
	{
		var (sut, scrollViewer, displayBlock, text) = await LoadScrolledAutomationEditor();
		try
		{
			var lineStart = text.IndexOf("Row10", StringComparison.Ordinal);
			var expected = GetRenderedRootRect(displayBlock, lineStart, lineStart + "Row10".Length);
			var viewport = scrollViewer.TransformToVisual(null).TransformBounds(
				new Rect(0, 0, scrollViewer.ViewportWidth, scrollViewer.ViewportHeight));
			Assert.IsTrue(
				expected.Top >= viewport.Top - 1 && expected.Bottom <= viewport.Bottom + 1,
				$"The rendered word {expected} must be inside the scrolled viewport {viewport}.");

			var range = GetAutomationTextProvider(sut).DocumentRange.FindText("Row10", backward: false, ignoreCase: false);
			Assert.IsNotNull(range);
			range.GetBoundingRectangles(out var rectangles);

			Assert.HasCount(4, rectangles);
			Assert.AreEqual(expected.X, rectangles[0], 1, "X must match the rendered text.");
			Assert.AreEqual(expected.Y, rectangles[1], 1, $"Y must match the rendered text (VerticalOffset {scrollViewer.VerticalOffset}).");
			Assert.AreEqual(expected.Width, rectangles[2], 1);
			Assert.AreEqual(expected.Height, rectangles[3], 1);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24753")]
	public async Task When_Automation_RangeFromPoint_Follows_Internal_Scroll()
	{
		var (sut, scrollViewer, displayBlock, text) = await LoadScrolledAutomationEditor();
		try
		{
			var lineStart = text.IndexOf("Row11", StringComparison.Ordinal);
			var rendered = GetRenderedRootRect(displayBlock, lineStart, lineStart + "Row11".Length);
			var point = new Point(rendered.X + rendered.Width / 2, rendered.Y + rendered.Height / 2);

			var range = GetAutomationTextProvider(sut).RangeFromPoint(point);
			range.ExpandToEnclosingUnit(TextUnit.Word);

			Assert.AreEqual(
				"Row11",
				range.GetText(-1).Trim(),
				$"The point {point} over the rendered word must hit it (VerticalOffset {scrollViewer.VerticalOffset}).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static async Task<(RichEditBox Editor, ScrollViewer ScrollViewer, TextBlock DisplayBlock, string Text)> LoadScrolledAutomationEditor()
	{
		var text = string.Join('\r', Enumerable.Range(0, 30).Select(value => $"Row{value:D2} words"));
		var sut = new RichEditBox
		{
			Width = 200,
			Height = 100,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		await UITestHelper.Load(new Grid
		{
			Padding = new Thickness(60, 40, 0, 0),
			Children = { sut },
		});
		sut.Document.SetText(TextSetOptions.None, text);
		await WindowHelper.WaitForIdle();

		var scrollViewer = GetGeometryScrollViewer(sut);
		var displayBlock = scrollViewer.Content as TextBlock
			?? throw new AssertFailedException("The RichEditBox display block was not found.");
		var lineTop = displayBlock.ParsedText.GetRectForIndex(text.IndexOf("Row10", StringComparison.Ordinal)).Top;
		scrollViewer.ChangeView(null, lineTop, null, disableAnimation: true);
		await WindowHelper.WaitForIdle();
		Assert.IsGreaterThan(20, scrollViewer.VerticalOffset, "The content must be scrolled for this scenario.");

		return (sut, scrollViewer, displayBlock, text);
	}

	private static ITextProvider GetAutomationTextProvider(RichEditBox editor)
		=> FrameworkElementAutomationPeer.CreatePeerForElement(editor)?.GetPattern(PatternInterface.Text) as ITextProvider
			?? throw new AssertFailedException("The RichEditBox text provider was not found.");

	// Where the text is drawn, in root coordinates: independent of the TOM and UIA coordinate mapping.
	private static Rect GetRenderedRootRect(TextBlock displayBlock, int start, int end)
	{
		var startRect = displayBlock.ParsedText.GetRectForIndex(start);
		var endRect = displayBlock.ParsedText.GetRectForIndex(end);
		return displayBlock.TransformToVisual(null).TransformBounds(
			new Rect(startRect.X, startRect.Y, endRect.X - startRect.X, startRect.Height));
	}

	private sealed class TextEditAutomationListener : IAutomationPeerListener
	{
		internal bool IsListening { get; init; } = true;
		internal List<AutomationEvents> Events { get; } = new();
		internal List<(AutomationTextEditChangeType ChangeType, string[] ChangedData)> TextEditChanges { get; } = new();
		internal List<(AutomationPeer Peer, AutomationProperty Property, object OldValue, object NewValue)> PropertyChanges { get; } = new();

		public bool ListenerExistsHelper(AutomationEvents eventId) => IsListening;

		public void OnAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
			=> NotifyAutomationEvent(peer, eventId);

		public void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
			=> Events.Add(eventId);

		public void NotifyStructureChangedEvent(AutomationPeer peer, AutomationStructureChangeType structureChangeType, AutomationPeer? child)
			=> Events.Add(AutomationEvents.StructureChanged);

		public void NotifyTextEditTextChangedEvent(
			AutomationPeer peer,
			AutomationTextEditChangeType changeType,
			IReadOnlyList<string> changedData)
			=> TextEditChanges.Add((changeType, changedData.ToArray()));

		public void NotifyInvalidatePeer(AutomationPeer peer)
		{
		}

		public void NotifyPropertyChangedEvent(
			AutomationPeer peer,
			AutomationProperty automationProperty,
			object oldValue,
			object newValue)
			=> PropertyChanges.Add((peer, automationProperty, oldValue, newValue));

		public void NotifyNotificationEvent(
			AutomationPeer peer,
			AutomationNotificationKind notificationKind,
			AutomationNotificationProcessing notificationProcessing,
			string displayString,
			string activityId)
		{
		}
	}

	private sealed class CountingSpellCheckingService : ISpellCheckingService
	{
		private readonly DeterministicSpellCheckingService _inner = new();

		internal int SuggestionCalls { get; private set; }

		public List<(int correctionStart, int correctionEnd)?> SpellCheck(List<int> wordBoundaries, string text)
			=> _inner.SpellCheck(wordBoundaries, text);

		public (int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(
			string text,
			List<int> wordBoundaries,
			int correctionStart,
			int correctionEnd)
		{
			SuggestionCalls++;
			return _inner.GetSpellCheckSuggestions(text, wordBoundaries, correctionStart, correctionEnd);
		}
	}

	private sealed class DeterministicSpellCheckingService : ISpellCheckingService
	{
		public List<(int correctionStart, int correctionEnd)?> SpellCheck(
			List<int> wordBoundaries,
			string text)
		{
			var corrections = new List<(int correctionStart, int correctionEnd)?>(wordBoundaries.Count);
			var wordStart = 0;
			foreach (var wordEnd in wordBoundaries)
			{
				var word = text.Substring(wordStart, wordEnd - wordStart);
				var trimmed = word.Trim();
				if (trimmed == "typo")
				{
					var offset = word.IndexOf(trimmed, StringComparison.Ordinal);
					corrections.Add((offset, offset + trimmed.Length));
				}
				else
				{
					corrections.Add(null);
				}

				wordStart = wordEnd;
			}
			return corrections;
		}

		public (int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(
			string text,
			List<int> wordBoundaries,
			int correctionStart,
			int correctionEnd)
			=> text.Substring(correctionStart, correctionEnd - correctionStart) == "typo"
				? (correctionStart, correctionEnd, new List<string> { "type", "typo-fix" })
				: null;
	}
}
