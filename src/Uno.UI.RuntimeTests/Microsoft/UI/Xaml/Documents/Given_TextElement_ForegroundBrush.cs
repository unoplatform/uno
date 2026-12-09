using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using static Private.Infrastructure.TestServices;
using Rectangle = System.Drawing.Rectangle;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

// A text element's own brush changing in place (its Color, its Opacity, an animation) repaints the text that uses it.
// The text controls that can show a Hyperlink take no pointer: while the pointer is over a link, WinUI draws it with
// HyperlinkForegroundPointerOver instead of its Foreground (CHyperlink::UpdateForegroundColor), wherever the pointer rests.
[TestClass]
[RunsOnUIThread]
public class Given_TextElement_ForegroundBrush
{
	public enum Owner
	{
		Run,
		Span,
		NestedSpan,
		Hyperlink,
		Paragraph,
	}

	public enum Change
	{
		Color,
		Opacity,
		Animation,
	}

	public enum Page
	{
		Master,
		Overflow,
	}

	private const string LeftToRightText = "Hello Uno text";
	private const string RightToLeftText = "שלום Uno עולם";
	private const int Tolerance = 15;

	[TestMethod]
	[PlatformSensitive]
	[DataRow(Owner.Run, Change.Color, false)]
	[DataRow(Owner.Run, Change.Color, true)]
	[DataRow(Owner.Run, Change.Opacity, false)]
	[DataRow(Owner.Run, Change.Opacity, true)]
	[DataRow(Owner.Run, Change.Animation, false)]
	[DataRow(Owner.Run, Change.Animation, true)]
	[DataRow(Owner.Span, Change.Color, false)]
	[DataRow(Owner.Span, Change.Color, true)]
	[DataRow(Owner.Span, Change.Opacity, false)]
	[DataRow(Owner.Span, Change.Opacity, true)]
	[DataRow(Owner.Span, Change.Animation, false)]
	[DataRow(Owner.Span, Change.Animation, true)]
	[DataRow(Owner.NestedSpan, Change.Color, false)]
	[DataRow(Owner.NestedSpan, Change.Color, true)]
	[DataRow(Owner.NestedSpan, Change.Opacity, false)]
	[DataRow(Owner.NestedSpan, Change.Opacity, true)]
	[DataRow(Owner.NestedSpan, Change.Animation, false)]
	[DataRow(Owner.NestedSpan, Change.Animation, true)]
	[DataRow(Owner.Hyperlink, Change.Color, false)]
	[DataRow(Owner.Hyperlink, Change.Color, true)]
	[DataRow(Owner.Hyperlink, Change.Animation, false)]
	[DataRow(Owner.Hyperlink, Change.Animation, true)]
	public async Task When_TextBlock_Element_Brush_Changes(Owner owner, Change change, bool rightToLeft)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var textBlock = new TextBlock
		{
			FontSize = 24,
			Foreground = new SolidColorBrush(Colors.Black),
			FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			IsHitTestVisible = false,
		};
		textBlock.Inlines.Add(CreateOwner(owner, brush, rightToLeft));
		var host = new Border { Width = 300, Height = 60, Background = new SolidColorBrush(Colors.White), Child = textBlock };
		await UITestHelper.Load(host);

		await AssertRepaints(host, textBlock, brush, change);
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(Page.Master, Owner.Run, Change.Color, false)]
	[DataRow(Page.Master, Owner.Run, Change.Color, true)]
	[DataRow(Page.Master, Owner.Run, Change.Opacity, false)]
	[DataRow(Page.Master, Owner.Run, Change.Opacity, true)]
	[DataRow(Page.Master, Owner.Run, Change.Animation, false)]
	[DataRow(Page.Master, Owner.Run, Change.Animation, true)]
	[DataRow(Page.Master, Owner.Span, Change.Color, false)]
	[DataRow(Page.Master, Owner.Span, Change.Color, true)]
	[DataRow(Page.Master, Owner.NestedSpan, Change.Color, false)]
	[DataRow(Page.Master, Owner.NestedSpan, Change.Color, true)]
	[DataRow(Page.Master, Owner.NestedSpan, Change.Animation, false)]
	[DataRow(Page.Master, Owner.NestedSpan, Change.Animation, true)]
	[DataRow(Page.Master, Owner.Hyperlink, Change.Color, false)]
	[DataRow(Page.Master, Owner.Hyperlink, Change.Color, true)]
	[DataRow(Page.Master, Owner.Paragraph, Change.Color, false)]
	[DataRow(Page.Master, Owner.Paragraph, Change.Color, true)]
	[DataRow(Page.Master, Owner.Paragraph, Change.Opacity, false)]
	[DataRow(Page.Master, Owner.Paragraph, Change.Opacity, true)]
	[DataRow(Page.Master, Owner.Paragraph, Change.Animation, false)]
	[DataRow(Page.Master, Owner.Paragraph, Change.Animation, true)]
	[DataRow(Page.Overflow, Owner.Run, Change.Color, false)]
	[DataRow(Page.Overflow, Owner.Run, Change.Color, true)]
	[DataRow(Page.Overflow, Owner.Run, Change.Animation, false)]
	[DataRow(Page.Overflow, Owner.Run, Change.Animation, true)]
	[DataRow(Page.Overflow, Owner.Span, Change.Opacity, false)]
	[DataRow(Page.Overflow, Owner.Span, Change.Opacity, true)]
	[DataRow(Page.Overflow, Owner.NestedSpan, Change.Color, false)]
	[DataRow(Page.Overflow, Owner.NestedSpan, Change.Color, true)]
	[DataRow(Page.Overflow, Owner.Hyperlink, Change.Color, false)]
	[DataRow(Page.Overflow, Owner.Hyperlink, Change.Color, true)]
	[DataRow(Page.Overflow, Owner.Paragraph, Change.Color, false)]
	[DataRow(Page.Overflow, Owner.Paragraph, Change.Color, true)]
	public async Task When_RichTextBlock_Element_Brush_Changes(Page page, Owner owner, Change change, bool rightToLeft)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var paragraph = new Paragraph();
		if (owner == Owner.Paragraph)
		{
			paragraph.Foreground = brush;
			paragraph.Inlines.Add(new Run { Text = rightToLeft ? RightToLeftText : LeftToRightText });
		}
		else
		{
			paragraph.Inlines.Add(CreateOwner(owner, brush, rightToLeft));
		}

		var (host, target, richTextBlock) = await LoadRichTextBlock(page, rightToLeft, paragraph);

		await AssertRepaints(host, target, brush, change, richTextBlock);
	}

	[TestMethod]
	[PlatformSensitive]
	// WinUI draws an underline at full opacity whatever its brush's Opacity, while the glyphs take it:
	// microsoft/microsoft-ui-xaml#13082. Uno fades both.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	[DataRow(false, false, false)]
	[DataRow(false, false, true)]
	[DataRow(false, true, false)]
	[DataRow(false, true, true)]
	[DataRow(true, false, false)]
	[DataRow(true, false, true)]
	[DataRow(true, true, false)]
	[DataRow(true, true, true)]
	public async Task When_Underlined_Text_Brush_Opacity_Changes(bool richText, bool hyperlink, bool rightToLeft)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var text = rightToLeft ? RightToLeftText : LeftToRightText;
		Inline inline = hyperlink
			? CreateOwner(Owner.Hyperlink, brush, rightToLeft)
			: new Run { Text = text, Foreground = brush, TextDecorations = global::Windows.UI.Text.TextDecorations.Underline };
		var direction = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		FrameworkElement control = richText
			? new RichTextBlock { FontSize = 24, FlowDirection = direction, IsHitTestVisible = false, Blocks = { new Paragraph { Inlines = { inline } } } }
			: new TextBlock { FontSize = 24, FlowDirection = direction, IsHitTestVisible = false, Inlines = { inline } };
		var host = new Border { Width = 300, Height = 60, Background = new SolidColorBrush(Colors.White), Child = control };
		await UITestHelper.Load(host);

		await AssertRepaints(host, control, brush, Change.Opacity);
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Brush_Shared_By_Two_Runs_And_Two_Controls(bool rightToLeft)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var text = rightToLeft ? RightToLeftText : LeftToRightText;
		var direction = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		var textBlock = new TextBlock
		{
			FontSize = 24,
			FlowDirection = direction,
			Inlines =
			{
				new Run { Text = text, Foreground = brush },
				new LineBreak(),
				new Run { Text = text, Foreground = brush },
			},
		};
		var richTextBlock = new RichTextBlock
		{
			FontSize = 24,
			FlowDirection = direction,
			Blocks = { new Paragraph { Inlines = { new Run { Text = text, Foreground = brush } } } },
		};
		var first = new Border { Width = 300, Height = 70, Background = new SolidColorBrush(Colors.White), Child = textBlock };
		var second = new Border { Width = 300, Height = 40, Background = new SolidColorBrush(Colors.White), Child = richTextBlock };
		await UITestHelper.Load(new StackPanel { Children = { first, second } });

		var top = new Rectangle(0, 0, 300, 34);
		var bottom = new Rectangle(0, 34, 300, 36);
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(first), top, Colors.Red, tolerance: Tolerance);
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(first), bottom, Colors.Red, tolerance: Tolerance);
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(second), Whole(second), Colors.Red, tolerance: Tolerance);

		brush.Color = Colors.Blue;
		await WaitForRepaint();

		foreach (var (element, area) in new (FrameworkElement, Rectangle)[] { (first, top), (first, bottom), (second, Whole(second)) })
		{
			var bitmap = await UITestHelper.ScreenShot(element);
			ImageAssert.HasColorInRectangle(bitmap, area, Colors.Blue, tolerance: Tolerance);
			ImageAssert.DoesNotHaveColorInRectangle(bitmap, area, Colors.Red, tolerance: Tolerance);
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false, false)]
	[DataRow(false, false, true)]
	[DataRow(false, true, false)]
	[DataRow(false, true, true)]
	[DataRow(true, false, false)]
	[DataRow(true, false, true)]
	[DataRow(true, true, false)]
	[DataRow(true, true, true)]
	public async Task When_Brush_Replaced_Then_Old_Brush_No_Longer_Paints(bool richText, bool clear, bool rightToLeft)
	{
		var old = new SolidColorBrush(Colors.Red);
		var replacement = new SolidColorBrush(Colors.Blue);
		var run = new Run { Text = rightToLeft ? RightToLeftText : LeftToRightText, Foreground = old };
		var (host, control) = await LoadOne(run, richText, rightToLeft);
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);

		if (clear)
		{
			run.ClearValue(TextElement.ForegroundProperty);
		}
		else
		{
			run.Foreground = replacement;
		}
#if HAS_UNO
		// Taken before any wait, so no collection can have trimmed a registration left behind.
		Assert.IsFalse(TextBrushes.ListensToForTesting(control, old), "The control no longer listens to the brush its text stopped drawing with.");
		Assert.IsFalse(old.HasInvalidateRenderHandlersForTesting, "The replaced brush has no listener left.");
		Assert.AreEqual(!clear, TextBrushes.HasSetForTesting(control), "Text back to the control's brush keeps no brushes.");
#endif
		await WaitForRepaint();
		old.Color = Colors.Green;
		await WaitForRepaint();

		var bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, Whole(host), clear ? Colors.Black : Colors.Blue, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Red, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Green, tolerance: Tolerance);
		if (clear)
		{
			return;
		}

		replacement.Color = Colors.Green;
		await WaitForRepaint();
		bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, Whole(host), Colors.Green, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Blue, tolerance: Tolerance);
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	[DataRow(true, true)]
	public async Task When_Theme_Changes_Run_Brushes_Repaint(bool brushColorFromTheme, bool rightToLeft)
	{
		// The run's brush is a theme brush, swapped by the theme change; or one brush whose Color is a theme color, which
		// the theme change sets in place.
		var resources = brushColorFromTheme
			? """
				<Grid.Resources>
					<ResourceDictionary>
						<ResourceDictionary.ThemeDictionaries>
							<ResourceDictionary x:Key="Light"><Color x:Key="TestRunColor">Red</Color></ResourceDictionary>
							<ResourceDictionary x:Key="Dark"><Color x:Key="TestRunColor">Blue</Color></ResourceDictionary>
						</ResourceDictionary.ThemeDictionaries>
						<SolidColorBrush x:Key="TestRunBrush" Color="{ThemeResource TestRunColor}" />
					</ResourceDictionary>
				</Grid.Resources>
				"""
			: """
				<Grid.Resources>
					<ResourceDictionary>
						<ResourceDictionary.ThemeDictionaries>
							<ResourceDictionary x:Key="Light"><SolidColorBrush x:Key="TestRunBrush" Color="Red" /></ResourceDictionary>
							<ResourceDictionary x:Key="Dark"><SolidColorBrush x:Key="TestRunBrush" Color="Blue" /></ResourceDictionary>
						</ResourceDictionary.ThemeDictionaries>
					</ResourceDictionary>
				</Grid.Resources>
				""";
		var root = (Grid)XamlReader.Load($$"""
			<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				Width="300" Height="40" Background="White" RequestedTheme="Light">
				{{resources}}
				<TextBlock FontSize="24" FlowDirection="{{(rightToLeft ? "RightToLeft" : "LeftToRight")}}">
					<Run Text="{{(rightToLeft ? RightToLeftText : LeftToRightText)}}" Foreground="{ThemeResource TestRunBrush}" />
				</TextBlock>
			</Grid>
			""");
		await UITestHelper.Load(root);
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(root), Whole(root), Colors.Red, tolerance: Tolerance);

		root.RequestedTheme = ElementTheme.Dark;
		await WaitForRepaint();

		var bitmap = await UITestHelper.ScreenShot(root);
		ImageAssert.HasColorInRectangle(bitmap, Whole(root), Colors.Blue, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(root), Colors.Red, tolerance: Tolerance);

		root.RequestedTheme = ElementTheme.Light;
		await WaitForRepaint();

		bitmap = await UITestHelper.ScreenShot(root);
		ImageAssert.HasColorInRectangle(bitmap, Whole(root), Colors.Red, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(root), Colors.Blue, tolerance: Tolerance);
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false, false)]
	[DataRow(false, false, true)]
	[DataRow(false, true, false)]
	[DataRow(false, true, true)]
	[DataRow(true, false, false)]
	[DataRow(true, false, true)]
	[DataRow(true, true, false)]
	[DataRow(true, true, true)]
	public async Task When_Local_Brush_Equals_Inherited_Then_Ancestor_Brush_Changes(bool richText, bool otherRunHasBrush, bool rightToLeft)
	{
		// Setting the brush a run inherits as its own raises no change; once the control's brush is another, the run still
		// draws with it. Another run with a brush of its own gives the control brushes to listen to before the change.
		var inherited = new SolidColorBrush(Colors.Red);
		var run = new Run { Text = rightToLeft ? RightToLeftText : LeftToRightText };
		var other = new Run { Text = " x" };
		if (otherRunHasBrush)
		{
			other.Foreground = new SolidColorBrush(Colors.Green);
		}
		var direction = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		var textBlock = richText ? null : new TextBlock { FontSize = 24, FlowDirection = direction, Foreground = inherited, Inlines = { run, other } };
		var richTextBlock = richText ? new RichTextBlock { FontSize = 24, FlowDirection = direction, Foreground = inherited, Blocks = { new Paragraph { Inlines = { run, other } } } } : null;
		var host = new Border { Width = 300, Height = 40, Background = new SolidColorBrush(Colors.White), Child = (FrameworkElement?)textBlock ?? richTextBlock };
		await UITestHelper.Load(host);
		await WaitForRepaint();
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);

		// Drawn between each step, so that nothing is left to take at the next draw but what each step marks.
		run.Foreground = inherited;
		await WaitForRepaint();
		if (textBlock is not null)
		{
			textBlock.Foreground = new SolidColorBrush(Colors.Black);
		}
		else
		{
			richTextBlock!.Foreground = new SolidColorBrush(Colors.Black);
		}
		await WaitForRepaint();
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);

		inherited.Color = Colors.Blue;
		await WaitForRepaint();

		var bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, Whole(host), Colors.Blue, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Red, tolerance: Tolerance);
#if HAS_UNO
		Assert.IsTrue(TextBrushes.ListensToForTesting((FrameworkElement?)textBlock ?? richTextBlock!, inherited), "The control listens to the brush the run draws with.");
#endif
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false, false)]
	[DataRow(false, false, true)]
	[DataRow(false, true, false)]
	[DataRow(false, true, true)]
	[DataRow(true, false, false)]
	[DataRow(true, false, true)]
	[DataRow(true, true, false)]
	[DataRow(true, true, true)]
	public async Task When_Highlighter_Brush_Changes_In_Place_Then_Highlight_Repaints(bool richText, bool foreground, bool rightToLeft)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var text = rightToLeft ? RightToLeftText : LeftToRightText;
		var (host, control) = await LoadOne(new Run { Text = text }, richText, rightToLeft);

		// Added once the text is shown; the brush that doesn't change is one that the checks ignore.
		var highlighter = new TextHighlighter
		{
			Background = foreground ? new SolidColorBrush(Colors.White) : brush,
			Foreground = foreground ? brush : new SolidColorBrush(Colors.Black),
			Ranges = { new TextRange { StartIndex = 0, Length = text.Length } },
		};
		HighlightersOf(control).Add(highlighter);
		await WaitForRepaint();
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);
#if HAS_UNO
		var layout = GetLayoutState(control);
#endif

		brush.Color = Colors.Blue;
		await WaitForRepaint();

		var bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, Whole(host), Colors.Blue, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Red, tolerance: Tolerance);
#if HAS_UNO
		AssertSameLayout(layout, GetLayoutState(control));
#endif
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	[DataRow(true, true)]
	public async Task When_Highlighter_Brush_Replaced_Then_New_Brush_Repaints(bool richText, bool rightToLeft)
	{
		var oldBackground = new SolidColorBrush(Colors.White);
		var oldForeground = new SolidColorBrush(Colors.Black);
		var text = rightToLeft ? RightToLeftText : LeftToRightText;
		var (host, control) = await LoadOne(new Run { Text = text }, richText, rightToLeft);
		var highlighter = new TextHighlighter
		{
			Background = oldBackground,
			Foreground = oldForeground,
			Ranges = { new TextRange { StartIndex = 0, Length = text.Length } },
		};
		HighlightersOf(control).Add(highlighter);
		await WaitForRepaint();

		// The highlighter is already in the collection: only its own property change can bring the new brush.
		var background = new SolidColorBrush(Colors.Red);
		highlighter.Background = background;
#if HAS_UNO
		Assert.IsFalse(TextBrushes.ListensToForTesting(control, oldBackground), "The control no longer listens to the replaced background.");
		Assert.IsFalse(oldBackground.HasInvalidateRenderHandlersForTesting, "The replaced background keeps nothing for the control.");
#endif
		await WaitForRepaint();
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);

		background.Color = Colors.Blue;
		await WaitForRepaint();
		var bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, Whole(host), Colors.Blue, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Red, tolerance: Tolerance);

		var foreground = new SolidColorBrush(Colors.Red);
		highlighter.Foreground = foreground;
#if HAS_UNO
		Assert.IsFalse(TextBrushes.ListensToForTesting(control, oldForeground), "The control no longer listens to the replaced foreground.");
		Assert.IsFalse(oldForeground.HasInvalidateRenderHandlersForTesting, "The replaced foreground keeps nothing for the control.");
#endif
		await WaitForRepaint();
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);

		foreground.Color = Colors.Yellow;
		await WaitForRepaint();
		bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, Whole(host), Colors.Yellow, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Red, tolerance: Tolerance);
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	[DataRow(true, true)]
	public async Task When_Highlighter_Removed_Then_Its_Brush_No_Longer_Paints(bool richText, bool rightToLeft)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var text = rightToLeft ? RightToLeftText : LeftToRightText;
		var (host, control) = await LoadOne(new Run { Text = text }, richText, rightToLeft);
		var highlighter = new TextHighlighter
		{
			Background = brush,
			Foreground = new SolidColorBrush(Colors.Black),
			Ranges = { new TextRange { StartIndex = 0, Length = text.Length } },
		};
		HighlightersOf(control).Add(highlighter);
		await WaitForRepaint();
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);

		HighlightersOf(control).Remove(highlighter);
#if HAS_UNO
		// Checked before any await: a collection could otherwise hide a registration left on the brush.
		Assert.IsFalse(TextBrushes.ListensToForTesting(control, brush), "The control no longer listens to the removed highlighter's brush.");
		Assert.IsFalse(brush.HasInvalidateRenderHandlersForTesting, "The brush keeps nothing for the control.");
		Assert.IsFalse(TextBrushes.HasSetForTesting(control), "With no brush of its own left, the control keeps no brushes.");
#endif
		await WaitForRepaint();
		ImageAssert.DoesNotHaveColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);

		brush.Color = Colors.Blue;
		await WaitForRepaint();
		ImageAssert.DoesNotHaveColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Blue, tolerance: Tolerance);
	}

	[TestMethod]
	[PlatformSensitive]
	// On WinUI, adding the run to the second TextBlock throws a COMException (0x800F1000).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Run_Moves_To_Another_TextBlock_Then_Brush_Follows(bool rightToLeft)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var run = new Run { Text = rightToLeft ? RightToLeftText : LeftToRightText, Foreground = brush };
		var direction = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		var first = new TextBlock { FontSize = 24, FlowDirection = direction, Inlines = { new Run { Text = "Stays " }, run } };
		var second = new TextBlock { FontSize = 24, FlowDirection = direction };

		await AssertBrushFollowsMove(first, second, brush, () =>
		{
			first.Inlines.Remove(run);
			second.Inlines.Add(run);
		});
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Paragraph_Moves_To_Another_RichTextBlock_Then_Brush_Follows(bool rightToLeft)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var paragraph = new Paragraph { Inlines = { new Run { Text = rightToLeft ? RightToLeftText : LeftToRightText, Foreground = brush } } };
		var direction = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		// A paragraph stays behind, laid out already: the first block lays nothing out again.
		var first = new RichTextBlock { FontSize = 24, FlowDirection = direction, Blocks = { new Paragraph { Inlines = { new Run { Text = "Stays" } } }, paragraph } };
		var second = new RichTextBlock { FontSize = 24, FlowDirection = direction };

		await AssertBrushFollowsMove(first, second, brush, () =>
		{
			first.Blocks.Remove(paragraph);
			second.Blocks.Add(paragraph);
		});
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	[DataRow(true, true)]
	public async Task When_Text_Unloaded_And_Reloaded_Then_Brush_Still_Repaints(bool richText, bool rightToLeft)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var (host, _) = await LoadOne(new Run { Text = rightToLeft ? RightToLeftText : LeftToRightText, Foreground = brush }, richText, rightToLeft);
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);

		WindowHelper.WindowContent = null;
		await WindowHelper.WaitForIdle();
		brush.Color = Colors.Blue;
		await UITestHelper.Load(host);

		var bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, Whole(host), Colors.Blue, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Red, tolerance: Tolerance);

		brush.Color = Colors.Green;
		await WaitForRepaint();

		bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, Whole(host), Colors.Green, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Blue, tolerance: Tolerance);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)] // Collection of native WinUI objects isn't observable from managed code.
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Brush_Shared_By_Short_Lived_Text_Then_Brush_Keeps_Nothing(bool richText)
	{
		// Rounds of blocks that come and go, all drawing with one long-lived brush.
		var brush = new SolidColorBrush(Colors.Red);
		var controls = new List<WeakReference>();
		for (var round = 0; round < 3; round++)
		{
			controls.AddRange(await LoadManyAndRelease(brush, richText, count: 20));
		}

		await LeakTestHelper.CollectAsync(controls, until: () => !controls.Any(c => c.IsAlive) && !HasHandlers(brush));

		Assert.AreEqual(0, controls.Count(c => c.IsAlive), "The blocks are collected while their brush lives.");
		Assert.IsFalse(HasHandlers(brush), "The brush holds nothing for the blocks that are gone.");
		brush.Color = Colors.Blue;
		GC.KeepAlive(brush);

		static bool HasHandlers(Brush brush)
#if HAS_UNO
			=> brush.HasInvalidateRenderHandlersForTesting;
#else
			=> false;
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)] // Collection of native WinUI objects isn't observable from managed code.
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Brush_Outlives_Text_Then_Text_Is_Collected(bool richText)
	{
		var brush = new SolidColorBrush(Colors.Red);
		var (control, run) = await LoadAndRelease(brush, richText);

		await LeakTestHelper.CollectAsync(new List<WeakReference> { control, run });

		Assert.IsFalse(control.IsAlive, "The text control is collected while its run's brush lives.");
		Assert.IsFalse(run.IsAlive, "The run is collected while its brush lives.");
		brush.Color = Colors.Blue;
		GC.KeepAlive(brush);
	}

#if HAS_UNO
	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Hyperlink_State_Brush_Changes_In_Place_Then_Link_Repaints(bool rightToLeft)
	{
		// A link shows a theme brush for its state (normal, pointer over, pressed), or its own brush: each repaints the link
		// when it changes in place, while the link shows it.
		var text = rightToLeft ? RightToLeftText : LeftToRightText;
		var plain = new Hyperlink { Inlines = { new Run { Text = text } } };
		var brush = new SolidColorBrush(Colors.Red);
		var own = new Hyperlink { Foreground = brush, Inlines = { new Run { Text = text } } };
		var textBlock = new TextBlock
		{
			FontSize = 24,
			FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
			Inlines = { plain, new LineBreak(), own },
		};
		var host = new Border { Width = 300, Height = 70, Background = new SolidColorBrush(Colors.White), Child = textBlock };
		await UITestHelper.Load(host);
		var plainLine = new Rectangle(0, 0, 300, 34);
		var ownLine = new Rectangle(0, 34, 300, 36);

		// The theme brush is shared by the app: its color is changed above its own value and restored.
		var theme = (SolidColorBrush)plain.Foreground;
		Assert.IsTrue(TextBrushes.ListensToForTesting(textBlock, theme), "The control listens to the theme brush its link shows.");
		try
		{
			theme.SetValue(SolidColorBrush.ColorProperty, Colors.Green, DependencyPropertyValuePrecedences.Animations);
			await WaitForRepaint();
			ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), plainLine, Colors.Green, tolerance: Tolerance);
		}
		finally
		{
			theme.ClearValue(SolidColorBrush.ColorProperty, DependencyPropertyValuePrecedences.Animations);
		}

		Assert.IsTrue(TextBrushes.ListensToForTesting(textBlock, brush), "The control listens to a link's own brush.");
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), ownLine, Colors.Red, tolerance: Tolerance);

		own.OnKeyDown(global::Windows.System.VirtualKey.Space);
		await WaitForRepaint();
		Assert.IsFalse(TextBrushes.ListensToForTesting(textBlock, brush), "A pressed link shows a theme brush, not its own.");
		ImageAssert.DoesNotHaveColorInRectangle(await UITestHelper.ScreenShot(host), ownLine, Colors.Red, tolerance: Tolerance);

		brush.Color = Colors.Blue;
		await WaitForRepaint();
		ImageAssert.DoesNotHaveColorInRectangle(await UITestHelper.ScreenShot(host), ownLine, Colors.Blue, tolerance: Tolerance);

		own.OnKeyUp(global::Windows.System.VirtualKey.Space);
		await WaitForRepaint();
		Assert.IsTrue(TextBrushes.ListensToForTesting(textBlock, brush), "Released, the link shows its own brush again.");
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), ownLine, Colors.Blue, tolerance: Tolerance);

		brush.Color = Colors.Green;
		await WaitForRepaint();
		var bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, ownLine, Colors.Green, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, ownLine, Colors.Blue, tolerance: Tolerance);
	}

	[TestMethod]
	public async Task When_Text_Has_No_Brush_Of_Its_Own_Then_Control_Keeps_No_Brushes()
	{
		// A label, runs that inherit, and a paragraph that inherits cost nothing, also through theme changes.
		var label = new TextBlock { Text = LeftToRightText };
		var runs = new TextBlock { Inlines = { new Run { Text = "Plain " }, new Bold { Inlines = { new Run { Text = "bold" } } } } };
		var rich = new RichTextBlock { Blocks = { new Paragraph { Inlines = { new Run { Text = "Plain " }, new Italic { Inlines = { new Run { Text = "italic" } } } } } } };
		var root = new StackPanel { RequestedTheme = ElementTheme.Light, Children = { label, runs, rich } };
		await UITestHelper.Load(root);
		await WaitForRepaint();

		foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark, ElementTheme.Light })
		{
			root.RequestedTheme = theme;
			await WaitForRepaint();
			foreach (var control in new FrameworkElement[] { label, runs, rich })
			{
				Assert.IsFalse(TextBrushes.HasSetForTesting(control), $"{control.GetType().Name} keeps no brushes in the {theme} theme.");
			}
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false, false)]
	[DataRow(false, false, true)]
	[DataRow(false, true, false)]
	[DataRow(false, true, true)]
	[DataRow(true, false, false)]
	[DataRow(true, false, true)]
	[DataRow(true, true, false)]
	[DataRow(true, true, true)]
	public async Task When_Banded_Text_Brush_Changes_Then_Bands_Record_Again(bool richText, bool highlighter, bool rightToLeft)
	{
		// 400 lines draw from recorded bands: the bands that show the run, or its highlight, record again, with no new layout.
		var brush = new SolidColorBrush(Colors.Red);
		var text = LinesOfText(400, rightToLeft);
		var run = new Run { Text = text };
		var inner = highlighter ? new Span { Inlines = { run } } : new Span { Foreground = brush, Inlines = { run } };
		var direction = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		FrameworkElement control = richText
			? new RichTextBlock { FlowDirection = direction, VerticalAlignment = VerticalAlignment.Top, Blocks = { new Paragraph { Inlines = { new Span { Inlines = { inner } } } } } }
			: new TextBlock { FlowDirection = direction, VerticalAlignment = VerticalAlignment.Top, Inlines = { new Span { Inlines = { inner } } } };
		if (highlighter)
		{
			HighlightersOf(control).Add(new TextHighlighter
			{
				Background = brush,
				Foreground = new SolidColorBrush(Colors.Black),
				Ranges = { new TextRange { StartIndex = 0, Length = text.Length } },
			});
		}
		var host = new ScrollViewer { Width = 300, Height = 300, Background = new SolidColorBrush(Colors.White), Content = control };
		await UITestHelper.Load(host);
		Assert.IsTrue(Microsoft.UI.Xaml.Controls.TextBandHost.Find(control.Visual) is { Count: > 0 }, "The text is banded.");
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);
		var layout = GetLayoutState(control);

		brush.Color = Colors.Blue;
		await WaitForRepaint();

		var bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorInRectangle(bitmap, Whole(host), Colors.Blue, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Red, tolerance: Tolerance);
		AssertSameLayout(layout, GetLayoutState(control));
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Brush_Color_Animates_Then_No_Allocation_Per_Change(bool richText)
	{
		// At 60 changes a second, a change allocates nothing for the text beyond the repaint the next frame draws.
		var brush = new SolidColorBrush(Colors.Red);
		var unused = new SolidColorBrush(Colors.Red);
		await LoadOne(new Run { Text = LeftToRightText, Foreground = brush }, richText, rightToLeft: false);

		var colors = new Color[60];
		for (var i = 0; i < colors.Length; i++)
		{
			colors[i] = Color.FromArgb(255, (byte)(i * 4), 0, (byte)(255 - i * 4));
		}

		long Measure(SolidColorBrush target)
		{
			foreach (var color in colors)
			{
				target.Color = color;
			}

			var before = GC.GetAllocatedBytesForCurrentThread();
			foreach (var color in colors)
			{
				target.Color = color;
			}
			return GC.GetAllocatedBytesForCurrentThread() - before;
		}

		Measure(brush);
		Measure(unused);
		var listened = Measure(brush);
		var alone = Measure(unused);
		Console.WriteLine($"Bytes for {colors.Length} changes: brush on a run {listened}, brush on nothing {alone}.");
		Assert.AreEqual(alone, listened, "The text's listener allocates nothing per change.");
	}
#endif

	private static Inline CreateOwner(Owner owner, Brush brush, bool rightToLeft)
	{
		var run = new Run { Text = rightToLeft ? RightToLeftText : LeftToRightText };
		switch (owner)
		{
			case Owner.Run:
				run.Foreground = brush;
				return run;
			case Owner.Span:
				return new Span { Foreground = brush, Inlines = { run } };
			case Owner.NestedSpan:
				return new Span { Foreground = brush, Inlines = { new Span { Inlines = { run } } } };
			case Owner.Hyperlink:
				return new Hyperlink { Foreground = brush, Inlines = { run } };
			default:
				throw new ArgumentOutOfRangeException(nameof(owner));
		}
	}

	private static async Task<(FrameworkElement host, FrameworkElement target, RichTextBlock richTextBlock)> LoadRichTextBlock(Page page, bool rightToLeft, Paragraph paragraph)
	{
		var direction = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		var richTextBlock = new RichTextBlock
		{
			FontSize = 24,
			Foreground = new SolidColorBrush(Colors.Black),
			FlowDirection = direction,
			Width = 300,
			IsHitTestVisible = false,
		};
		if (page == Page.Overflow)
		{
			// One line fills the master page; the paragraph under test goes to the overflow page.
			richTextBlock.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "Master" } } });
			richTextBlock.Height = 40;
		}
		richTextBlock.Blocks.Add(paragraph);

		if (page == Page.Master)
		{
			var border = new Border { Width = 300, Height = 60, Background = new SolidColorBrush(Colors.White), Child = richTextBlock };
			await UITestHelper.Load(border);
			return (border, richTextBlock, richTextBlock);
		}

		var overflow = new RichTextBlockOverflow { Width = 300, Height = 60, FlowDirection = direction, IsHitTestVisible = false };
		richTextBlock.OverflowContentTarget = overflow;
		var overflowHost = new Border { Width = 300, Height = 60, Background = new SolidColorBrush(Colors.White), Child = overflow };
		await UITestHelper.Load(new StackPanel { Background = new SolidColorBrush(Colors.White), Children = { richTextBlock, overflowHost } });
		return (overflowHost, overflow, richTextBlock);
	}

	private static IList<TextHighlighter> HighlightersOf(FrameworkElement control)
		=> control is TextBlock textBlock ? textBlock.TextHighlighters : ((RichTextBlock)control).TextHighlighters;

	private static async Task<(FrameworkElement host, FrameworkElement control)> LoadOne(Run run, bool richText, bool rightToLeft)
	{
		var direction = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		var foreground = new SolidColorBrush(Colors.Black);
		FrameworkElement control = richText
			? new RichTextBlock { FontSize = 24, FlowDirection = direction, Foreground = foreground, Blocks = { new Paragraph { Inlines = { run } } } }
			: new TextBlock { FontSize = 24, FlowDirection = direction, Foreground = foreground, Inlines = { run } };
		var host = new Border { Width = 300, Height = 40, Background = new SolidColorBrush(Colors.White), Child = control };
		await UITestHelper.Load(host);
		return (host, control);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task<WeakReference[]> LoadManyAndRelease(Brush brush, bool richText, int count)
	{
		var panel = new StackPanel();
		var controls = new WeakReference[count];
		for (var i = 0; i < count; i++)
		{
			var first = new Run { Text = "Shared ", Foreground = brush };
			var second = new Run { Text = "brush", Foreground = brush };
			FrameworkElement control = richText
				? new RichTextBlock { Blocks = { new Paragraph { Inlines = { first, second } } } }
				: new TextBlock { Inlines = { first, second } };
			panel.Children.Add(control);
			controls[i] = new WeakReference(control);
		}

		await UITestHelper.Load(panel);
		await WaitForRepaint();
		WindowHelper.WindowContent = null;
		await WindowHelper.WaitForIdle();
		return controls;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task<(WeakReference control, WeakReference run)> LoadAndRelease(Brush brush, bool richText)
	{
		var run = new Run { Text = LeftToRightText, Foreground = brush };
		var (_, control) = await LoadOne(run, richText, rightToLeft: false);
		WindowHelper.WindowContent = null;
		await WindowHelper.WaitForIdle();
		return (new WeakReference(control), new WeakReference(run));
	}

	private static async Task AssertBrushFollowsMove(FrameworkElement first, FrameworkElement second, SolidColorBrush brush, Action move)
	{
		var firstHost = new Border { Width = 300, Height = 70, Background = new SolidColorBrush(Colors.White), Child = first };
		var secondHost = new Border { Width = 300, Height = 40, Background = new SolidColorBrush(Colors.White), Child = second };
		await UITestHelper.Load(new StackPanel { Children = { firstHost, secondHost } });
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(firstHost), Whole(firstHost), Colors.Red, tolerance: Tolerance);

		move();
		await WaitForRepaint();
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(secondHost), Whole(secondHost), Colors.Red, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(await UITestHelper.ScreenShot(firstHost), Whole(firstHost), Colors.Red, tolerance: Tolerance);
#if HAS_UNO
		Assert.IsFalse(TextBrushes.ListensToForTesting(first, brush), "The block the text left no longer listens to its brush.");
		Assert.IsFalse(TextBrushes.HasSetForTesting(first), "Left without a brush of its own, it keeps no brushes.");
		Assert.IsTrue(TextBrushes.ListensToForTesting(second, brush), "The block the text joined listens to its brush.");
#endif

		brush.Color = Colors.Blue;
		await WaitForRepaint();

		var bitmap = await UITestHelper.ScreenShot(secondHost);
		ImageAssert.HasColorInRectangle(bitmap, Whole(secondHost), Colors.Blue, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(secondHost), Colors.Red, tolerance: Tolerance);
		ImageAssert.DoesNotHaveColorInRectangle(await UITestHelper.ScreenShot(firstHost), Whole(firstHost), Colors.Blue, tolerance: Tolerance);
	}

	private static async Task AssertRepaints(FrameworkElement host, FrameworkElement target, SolidColorBrush brush, Change change, RichTextBlock? richTextBlock = null)
	{
		ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), Whole(host), Colors.Red, tolerance: Tolerance);
#if HAS_UNO
		var layout = GetLayoutState(target);
#endif

		switch (change)
		{
			case Change.Color:
				brush.Color = Colors.Blue;
				break;
			case Change.Opacity:
				brush.Opacity = 0;
				break;
			case Change.Animation:
				await Animate(brush, Colors.Blue);
				break;
		}
		await WaitForRepaint();

		var bitmap = await UITestHelper.ScreenShot(host);
		if (change != Change.Opacity)
		{
			ImageAssert.HasColorInRectangle(bitmap, Whole(host), Colors.Blue, tolerance: Tolerance);
		}
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, Whole(host), Colors.Red, tolerance: Tolerance);

#if HAS_UNO
		AssertSameLayout(layout, GetLayoutState(target));
#endif
	}

#if HAS_UNO
	// The engine's work a color change keeps: a text block's parsed text, or each page's first paragraph node (a new layout
	// makes new ones).
	private static object?[] GetLayoutState(FrameworkElement target)
		=> target switch
		{
			TextBlock textBlock => [textBlock.ParsedText],
			RichTextBlock richTextBlock => [richTextBlock.GetPageNode()?.GetFirstChild()],
			RichTextBlockOverflow overflow => [overflow.ContentSource?.GetPageNode()?.GetFirstChild(), overflow.GetPageNode()?.GetFirstChild()],
			_ => throw new ArgumentOutOfRangeException(nameof(target)),
		};

	private static void AssertSameLayout(object?[] before, object?[] after)
	{
		for (var i = 0; i < before.Length; i++)
		{
			Assert.IsNotNull(before[i], "Precondition: the text is laid out.");
			Assert.AreSame(before[i], after[i], "A brush's color changes no metric: the text is not laid out again.");
		}
	}
#endif

	private static async Task Animate(SolidColorBrush brush, Color to)
	{
		var animation = new ColorAnimation { To = to, Duration = new Duration(TimeSpan.FromMilliseconds(100)), EnableDependentAnimation = true };
		Storyboard.SetTarget(animation, brush);
		Storyboard.SetTargetProperty(animation, nameof(SolidColorBrush.Color));
		var storyboard = new Storyboard { Children = { animation } };
		var completed = false;
		storyboard.Completed += (_, _) => completed = true;
		storyboard.Begin();
		await WindowHelper.WaitFor(() => completed, timeoutMS: 3000, message: "The animation completes.");
	}

	private static async Task WaitForRepaint()
	{
		await WindowHelper.WaitForIdle();
#if HAS_UNO
		await UITestHelper.WaitForRender(2);
#else
		await UITestHelper.WaitForRender();
#endif
	}

	private static Rectangle Whole(FrameworkElement element) => new(0, 0, (int)element.ActualWidth, (int)element.ActualHeight);

	private static string LinesOfText(int lines, bool rightToLeft)
	{
		var builder = new System.Text.StringBuilder();
		for (var i = 0; i < lines; i++)
		{
			if (i > 0)
			{
				builder.Append('\n');
			}
			builder.Append(rightToLeft ? "שורה Uno " : "Line Uno ").Append(i);
		}
		return builder.ToString();
	}
}
