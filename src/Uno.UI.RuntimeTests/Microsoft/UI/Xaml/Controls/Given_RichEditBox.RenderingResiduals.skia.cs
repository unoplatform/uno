#nullable enable

using System;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.Extensions;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_RichEditBox
{
	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_Bounded_Rich_Layout_Inherits_Visual_State_Foreground()
	{
		var normal = Microsoft.UI.Colors.Blue;
		var pointerOver = Microsoft.UI.Colors.Lime;
		var focused = Microsoft.UI.Colors.Orange;
		var disabled = Microsoft.UI.Colors.Gray;
		var explicitColor = Microsoft.UI.Colors.Red;
		var explicitLinkColor = Microsoft.UI.Colors.Purple;
		var editor = new RichEditBox
		{
			Width = 480,
			Height = 120,
			Background = new SolidColorBrush(Microsoft.UI.Colors.White),
			Foreground = new SolidColorBrush(normal),
			TextWrapping = TextWrapping.Wrap,
		};
		editor.Resources["TextControlForegroundPointerOver"] = new SolidColorBrush(pointerOver);
		editor.Resources["TextControlForegroundFocused"] = new SolidColorBrush(focused);
		editor.Resources["TextControlForegroundDisabled"] = new SolidColorBrush(disabled);
		try
		{
			editor.Document.SetText(TextSetOptions.FormatRtf, BuildAlternatingRunRtf(8200, 1));
			editor.Document.GetRange(0, 1).CharacterFormat.ForegroundColor = explicitColor;
			var link = editor.Document.GetRange(1, 2);
			link.Link = "\"https://contoso.example\"";
			link.CharacterFormat.ForegroundColor = explicitLinkColor;

			WindowHelper.WindowContent = editor;
			await WindowHelper.WaitForLoaded(editor);
			await WindowHelper.WaitForIdle();

			var block = GetDisplayBlock(editor);
			Assert.IsTrue(editor.UsesBoundedRichLayout);
			await AssertRenderedColors(editor, normal, explicitColor, explicitLinkColor);

			Assert.IsTrue(VisualStateManager.GoToState(editor, "PointerOver", false));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(pointerOver, ((SolidColorBrush)block.Foreground).Color);
			await AssertRenderedColors(editor, pointerOver, explicitColor, explicitLinkColor);

			Assert.IsTrue(VisualStateManager.GoToState(editor, "Focused", false));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(focused, ((SolidColorBrush)block.Foreground).Color);
			await AssertRenderedColors(editor, focused, explicitColor, explicitLinkColor);

			Assert.IsTrue(VisualStateManager.GoToState(editor, "Disabled", false));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(disabled, ((SolidColorBrush)block.Foreground).Color);
			await AssertRenderedColors(editor, disabled, explicitColor, explicitLinkColor);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A rewrap lays out every block again, and the blocks reuse their shaped runs: the shaping cache is what keeps a resize
	// of a large document from reshaping it.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_Fragment_Heavy_Story_Is_Rewrapped_Then_Every_Block_Reuses_Its_Shaping()
	{
		const int paragraphCount = 200;
		const int runsPerParagraph = 100;
		var editor = new RichEditBox
		{
			Width = 360,
			Height = 120,
			TextWrapping = TextWrapping.Wrap,
		};
		try
		{
			editor.Document.SetText(
				TextSetOptions.FormatRtf,
				BuildAlternatingParagraphRunRtf(paragraphCount, runsPerParagraph));
			WindowHelper.WindowContent = editor;
			await WindowHelper.WaitForLoaded(editor);
			await WindowHelper.WaitForIdle();

			var blocks = editor.BlockStackForTesting!.Table.Count;
			Assert.IsGreaterThan(4, blocks);
			// The load shaped through the cache: a layout that skipped the cache would count none, and the bound below would
			// pass whatever the rewrap reshaped.
			Assert.IsGreaterThan(0, editor.BoundedRichLayoutShapingOperationCount, "the blocks shape through the cache");
			var shapes = editor.BoundedRichLayoutShapingOperationCount;
			var laidOut = await BlocksLaidOut(async () =>
			{
				editor.Width = 280;
				await WindowHelper.WaitForIdle();
			});

			Assert.IsGreaterThanOrEqualTo(blocks, laidOut, "a rewrap lays out every block");
			Assert.IsLessThanOrEqualTo(2 * blocks, laidOut, "at most twice (measure, then arrange) per block");
			Assert.IsLessThanOrEqualTo(1, editor.BoundedRichLayoutShapingOperationCount - shapes, "the blocks reuse their shaped runs");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_Local_Edit_In_Fragment_Heavy_Story_Then_Only_Its_Block_Is_Laid_Out()
	{
		const int paragraphCount = 200;
		const int runsPerParagraph = 100;
		var editor = new RichEditBox
		{
			Width = 360,
			Height = 120,
			TextWrapping = TextWrapping.NoWrap,
		};
		try
		{
			editor.Document.SetText(
				TextSetOptions.FormatRtf,
				BuildAlternatingParagraphRunRtf(paragraphCount, runsPerParagraph));
			WindowHelper.WindowContent = editor;
			await WindowHelper.WaitForLoaded(editor);
			await WindowHelper.WaitForIdle();

			var block = GetDisplayBlock(editor);
			Assert.AreEqual(paragraphCount, editor.BoundedRichLayoutCachedParagraphCount);
			var blocks = editor.BlockStackForTesting!.Table.Count;
			Assert.IsGreaterThan(4, blocks);
			Assert.HasCount(0, block.Inlines);
			Assert.AreEqual(1, editor.BoundedRichLayoutRetainedInlineCount);
			Assert.IsLessThanOrEqualTo(128, editor.BoundedRichLayoutRetainedResourceCount);

			var paragraphs = editor.Document.GetUnitBoundaries(TextRangeUnit.Paragraph);
			Assert.IsNotNull(paragraphs);
			var secondParagraphStart = paragraphs[1].Start;
			var leftWord = block.ParsedText.GetWordAt(secondParagraphStart, right: false);
			var rightWord = block.ParsedText.GetWordAt(secondParagraphStart, right: true);
			Assert.IsTrue(leftWord.start < secondParagraphStart);
			Assert.IsTrue(rightWord.start >= secondParagraphStart);
			var editPosition = paragraphs[paragraphCount / 2].Start + runsPerParagraph / 2;
			var shapes = editor.BoundedRichLayoutShapingOperationCount;
			var laidOut = await BlocksLaidOut(async () =>
			{
				editor.Document.GetRange(editPosition, editPosition + 1).Text = "Z";
				await WindowHelper.WaitForIdle();
			});

			Assert.AreEqual(1, laidOut, $"blocks laid out of {blocks}");
			Assert.IsLessThanOrEqualTo(1, editor.BoundedRichLayoutShapingOperationCount - shapes);
			Assert.AreEqual("Z", editor.Document.GetTextInRange(editPosition, editPosition + 1));

			// Unwrapped left-aligned text doesn't depend on the width: a width change keeps every block's layout.
			shapes = editor.BoundedRichLayoutShapingOperationCount;
			laidOut = await BlocksLaidOut(async () =>
			{
				editor.Width = 280;
				await WindowHelper.WaitForIdle();
			});

			Assert.AreEqual(0, laidOut);
			Assert.IsLessThanOrEqualTo(1, editor.BoundedRichLayoutShapingOperationCount - shapes);

			var lastIndex = editor.Document.TextLength - 2;
			var rect = block.ParsedText.GetRectForIndex(lastIndex);
			var hit = block.ParsedText.GetIndexAt(
				new Windows.Foundation.Point(
					rect.X + Math.Max(0.5, rect.Width / 2),
					rect.Y + rect.Height / 2),
				ignoreEndingNewLine: false,
				extendedSelection: true);
			Assert.IsTrue(hit is >= 0 && hit <= editor.Document.TextLength);

			editor.Document.GetRange(lastIndex, lastIndex + 1).ScrollIntoView(PointOptions.Start);
			await WindowHelper.WaitForIdle();
			var scrollViewer = editor.FindFirstDescendant<ScrollViewer>(static view => view.Name == "ContentElement");
			Assert.IsNotNull(scrollViewer);
			Assert.IsGreaterThan(scrollViewer.ViewportHeight, scrollViewer.ExtentHeight);
			Assert.IsGreaterThan(0, scrollViewer.VerticalOffset);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static async Task AssertRenderedColors(
		RichEditBox editor,
		global::Windows.UI.Color inherited,
		global::Windows.UI.Color explicitColor,
		global::Windows.UI.Color explicitLinkColor)
	{
		var screenshot = await UITestHelper.ScreenShot(editor);
		Assert.IsNotNull(ImageAssert.GetColorBounds(screenshot, inherited, tolerance: 16));
		Assert.IsNotNull(ImageAssert.GetColorBounds(screenshot, explicitColor, tolerance: 16));
		Assert.IsNotNull(ImageAssert.GetColorBounds(screenshot, explicitLinkColor, tolerance: 16));
	}

	private static string BuildAlternatingParagraphRunRtf(int paragraphCount, int runsPerParagraph)
	{
		var rtf = new StringBuilder(@"{\rtf1\ansi ");
		for (var paragraph = 0; paragraph < paragraphCount; paragraph++)
		{
			for (var run = 0; run < runsPerParagraph; run++)
			{
				rtf.Append(run % 2 == 0 ? @"\b " : @"\b0 ");
				rtf.Append((char)('a' + run % 26));
			}
			rtf.Append(@"\par ");
		}
		rtf.Append('}');
		return rtf.ToString();
	}
}
