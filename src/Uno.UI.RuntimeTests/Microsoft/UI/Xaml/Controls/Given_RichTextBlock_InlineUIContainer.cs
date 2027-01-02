#if HAS_UNO
using System;
using System.Linq;
#endif
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlock_InlineUIContainer
	{
		private static Border CreateChild(double width, double height) => new()
		{
			Width = width,
			Height = height,
			Background = new SolidColorBrush(Colors.Red),
		};

		private static RichTextBlock CreateSUT(UIElement child, string before = "AB", string after = "CD")
		{
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = before });
			paragraph.Inlines.Add(new InlineUIContainer { Child = child });
			paragraph.Inlines.Add(new Run { Text = after });

			var SUT = new RichTextBlock { FontSize = 20 };
			SUT.Blocks.Add(paragraph);
			return SUT;
		}

		[TestMethod]
		public async Task When_Child_Is_Measured_And_Arranged()
		{
			var child = CreateChild(40, 20);
			var SUT = CreateSUT(child);

			await UITestHelper.Load(SUT);

			Assert.AreEqual(40, child.ActualWidth);
			Assert.AreEqual(20, child.ActualHeight);

			// The child sits after the leading run, so it cannot be at the very left of the control.
			var offset = child.TransformToVisual(SUT).TransformPoint(new Point(0, 0));
			Assert.IsTrue(offset.X > 0, $"Expected the child to be positioned after the leading run, but X was {offset.X}.");
		}

		[TestMethod]
		public async Task When_Container_Reserves_Space_In_Line()
		{
			var withContainer = CreateSUT(CreateChild(40, 20));

			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "AB" });
			paragraph.Inlines.Add(new Run { Text = "CD" });
			var withoutContainer = new RichTextBlock { FontSize = 20 };
			withoutContainer.Blocks.Add(paragraph);

			var panel = new StackPanel();
			panel.Children.Add(withContainer);
			panel.Children.Add(withoutContainer);
			await UITestHelper.Load(panel);

			var extraWidth = withContainer.DesiredSize.Width - withoutContainer.DesiredSize.Width;
			Assert.AreEqual(40, extraWidth, 1, $"The container should widen the line by its child's width, but it grew by {extraWidth}.");
		}

		[TestMethod]
		public async Task When_Tall_Child_Raises_Line_Height()
		{
			var shortChild = CreateSUT(CreateChild(40, 10));
			var tallChild = CreateSUT(CreateChild(40, 80));

			var panel = new StackPanel();
			panel.Children.Add(shortChild);
			panel.Children.Add(tallChild);
			await UITestHelper.Load(panel);

			// The 80px child cannot fit in a 20pt text line, so it must stretch the line it sits on.
			Assert.IsTrue(
				tallChild.DesiredSize.Height >= 80,
				$"Expected the tall child to stretch the line to at least 80px, but the control was {tallChild.DesiredSize.Height}px.");
			Assert.IsTrue(
				tallChild.DesiredSize.Height > shortChild.DesiredSize.Height,
				$"Expected the tall child ({tallChild.DesiredSize.Height}px) to produce a taller control than the short one ({shortChild.DesiredSize.Height}px).");
		}

		[TestMethod]
		public async Task When_Child_Is_Reparented_To_The_Control()
		{
			var child = CreateChild(40, 20);
			var SUT = CreateSUT(child);

			await UITestHelper.Load(SUT);

			// The child is hosted by the RichTextBlock itself, which is what renders and hit-tests it.
			Assert.AreEqual(SUT, VisualTreeHelper.GetParent(child));
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_Child_Is_Rendered()
		{
			var child = CreateChild(40, 20);
			var SUT = CreateSUT(child);

			var bounds = await UITestHelper.Load(SUT);
			var bitmap = await UITestHelper.ScreenShot(SUT);

			var offset = child.TransformToVisual(SUT).TransformPoint(new Point(0, 0));
			var center = new Point(offset.X + 20, offset.Y + 10);

			ImageAssert.HasColorAt(bitmap, (float)center.X, (float)center.Y, Colors.Red, tolerance: 5);
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_Sample_Shaped_Content_Is_Rendered()
		{
			// Mirrors RichTextBlock_Showcase 3.1: several containers in one wrapping paragraph,
			// with templated / shape children that have no explicit size.
			var button = new Button { Content = "Click", Padding = new Thickness(8, 2, 8, 2) };
			var ellipse = new Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(Colors.Red) };

			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "A button " });
			paragraph.Inlines.Add(new InlineUIContainer { Child = button });
			paragraph.Inlines.Add(new Run { Text = " then a shape " });
			paragraph.Inlines.Add(new InlineUIContainer { Child = ellipse });
			paragraph.Inlines.Add(new Run { Text = " and more wrapping text that continues past the embedded elements to show flow." });

			var SUT = new RichTextBlock { TextWrapping = TextWrapping.Wrap };
			SUT.Blocks.Add(paragraph);
			var frame = new Border { MaxWidth = 460, Child = SUT };

			await UITestHelper.Load(frame);

			Assert.IsTrue(button.ActualWidth > 20, $"Button should have measured, but ActualWidth was {button.ActualWidth}.");
			Assert.AreEqual(16, ellipse.ActualWidth);

			var bitmap = await UITestHelper.ScreenShot(frame);
			var offset = ellipse.TransformToVisual(frame).TransformPoint(new Point(0, 0));
			ImageAssert.HasColorAt(bitmap, (float)offset.X + 8, (float)offset.Y + 8, Colors.Red, tolerance: 12);
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_Declared_In_Xaml()
		{
			var SUT = (RichTextBlock)XamlReader.Load(
				"""
				<RichTextBlock xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Paragraph>
						<Run Text="A button " />
						<InlineUIContainer>
							<Border x:Name="badge" Width="40" Height="20" Background="Red" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" />
						</InlineUIContainer>
						<Run Text=" and more text." />
					</Paragraph>
				</RichTextBlock>
				""");

			await UITestHelper.Load(SUT);

			var badge = (Border)SUT.FindName("badge");
			Assert.IsNotNull(badge, "The InlineUIContainer child was not created from XAML.");
			Assert.AreEqual(40, badge.ActualWidth, "The XAML-declared child was never measured/arranged.");
			Assert.AreEqual(SUT, VisualTreeHelper.GetParent(badge));

			var bitmap = await UITestHelper.ScreenShot(SUT);
			var offset = badge.TransformToVisual(SUT).TransformPoint(new Point(0, 0));
			ImageAssert.HasColorAt(bitmap, (float)offset.X + 20, (float)offset.Y + 10, Colors.Red, tolerance: 5);
		}

		[TestMethod]
		public async Task When_Container_Wraps_To_Next_Line()
		{
			// A child too wide to share the line with the leading run must move to the next line whole.
			var child = CreateChild(90, 20);
			var SUT = CreateSUT(child, before: "AAAA", after: "");
			SUT.TextWrapping = TextWrapping.Wrap;
			SUT.Width = 100;

			await UITestHelper.Load(SUT);

			var offset = child.TransformToVisual(SUT).TransformPoint(new Point(0, 0));
			Assert.AreEqual(0, offset.X, 1, $"Expected the wrapped child to start the line, but X was {offset.X}.");
			Assert.IsTrue(offset.Y > 0, $"Expected the child to wrap onto a second line, but Y was {offset.Y}.");
		}

		[TestMethod]
		public async Task When_Height_Shrinks_At_Same_Width()
		{
			// Every measure pass detaches the embedded elements and formatting re-hosts them, even at an unchanged width.
			var child = CreateChild(40, 20);
			var SUT = CreateSUT(child);
			SUT.Width = 300;

			await UITestHelper.Load(SUT);
			Assert.AreEqual(SUT, VisualTreeHelper.GetParent(child));

			SUT.Height = 5;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(SUT, VisualTreeHelper.GetParent(child), "Re-measuring at the same width must keep the child hosted");
		}

		[TestMethod]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Child_Size_Changes_At_Same_Width(bool alsoInvalidateOwner)
		{
			// CRichTextBlock::OnChildDesiredSizeChanged invalidates the page node, so the line re-formats around the new size.
			var child = CreateChild(40, 20);
			var marker = CreateChild(10, 10);

			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "AB" });
			paragraph.Inlines.Add(new InlineUIContainer { Child = child });
			paragraph.Inlines.Add(new Run { Text = "CD" });
			paragraph.Inlines.Add(new InlineUIContainer { Child = marker });

			var SUT = new RichTextBlock { FontSize = 20, Width = 300 };
			SUT.Blocks.Add(paragraph);

			await UITestHelper.Load(SUT);
			var before = marker.TransformToVisual(SUT).TransformPoint(new Point(0, 0)).X;

			child.Width = 200;
			if (alsoInvalidateOwner)
			{
				// The owner is dirty itself, so its MeasureOverride has to measure the dirty child.
				SUT.Height = 100;
			}

			await WindowHelper.WaitForIdle();
			SUT.UpdateLayout();

			var after = marker.TransformToVisual(SUT).TransformPoint(new Point(0, 0)).X;
			Assert.AreEqual(before + 160, after, 2, "Content after the resized child should move by its growth");
		}

		[TestMethod]
		[PlatformSensitive]
		[DataRow("end", TextTrimming.CharacterEllipsis)]
		[DataRow("end", TextTrimming.WordEllipsis)]
		[DataRow("middle", TextTrimming.CharacterEllipsis)]
		[DataRow("middle", TextTrimming.WordEllipsis)]
		[DataRow("first", TextTrimming.CharacterEllipsis)]
		[DataRow("first", TextTrimming.WordEllipsis)]
		public async Task When_Container_Overflows_Trimmed_Line(string shape, TextTrimming trimming)
		{
			// WinUI cuts before an object the line overflows at: "ab" + object (+ "cd") shows "ab…". An object first on its
			// line stays, clipped at the edge, with no ellipsis in the block.
			var black = new SolidColorBrush(Colors.Black);
			var reference = new RichTextBlock { FontSize = 20, Foreground = black };
			reference.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "ab\u2026" } } });
			var (_, referenceBitmap) = await TextInkHelper.Show(reference);
			var expected = TextInkHelper.DrawnX(referenceBitmap, Colors.Black);

			var child = CreateChild(90, 14);
			var SUT = shape switch
			{
				"end" => CreateSUT(child, "ab ", ""),
				"middle" => CreateSUT(child, "ab", "cd"),
				_ => CreateSUT(child, "", "cd"),
			};
			SUT.Width = 60;
			SUT.Foreground = black;
			SUT.TextWrapping = TextWrapping.NoWrap;
			SUT.TextTrimming = trimming;

			try
			{
				var (host, bitmap) = await TextInkHelper.Show(SUT);
				Assert.IsTrue(SUT.IsTextTrimmed);
				var text = TextInkHelper.InkX(bitmap, Colors.Black, bottom: (int)SUT.ActualHeight);
				if (shape == "first")
				{
					Assert.IsTrue(text.IsEmpty || text.Min >= 60, $"Nothing of the text is drawn in the block, but its ink is at {text}");
					var red = TextInkHelper.DrawnX(bitmap, Colors.Red);
					Assert.AreEqual(0, red.Min, 1, "The object stays at the start of the line");
					return;
				}

				// On WinUI the object covers the top of "ab", so only the last dot of the ellipsis is compared.
				Assert.IsFalse(text.IsEmpty, "\"ab\" should be drawn");
				Assert.AreEqual(expected.Max, text.Max, 1, $"\"ab…\" ends at {expected.Max}, the text drawn at {text}");

#if HAS_UNO
				// WinUI still draws the object, over the text at the block's corner (microsoft/microsoft-ui-xaml#10627).
				Assert.IsTrue(TextInkHelper.InkX(bitmap, Colors.Red).IsEmpty, "The object cut away isn't drawn");
				var childOrigin = child.TransformToVisual(null).TransformPoint(new Point(5, 5));
				Assert.IsFalse(VisualTreeHelper.FindElementsInHostCoordinates(childOrigin, host).Contains(child), "The object cut away isn't hit");
				var textPoint = SUT.TransformToVisual(null).TransformPoint(new Point(5, SUT.ActualHeight / 2));
				Assert.IsFalse(VisualTreeHelper.FindElementsInHostCoordinates(textPoint, host).Contains(child), "The object cut away isn't hit over the text");
#endif
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

#if HAS_UNO
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27070")]
		public async Task When_Child_Is_Right_Clicked_ContextRequested_Is_Raised()
		{
			var button = new Button { Content = "Embedded" };
			var SUT = CreateSUT(button, before: "A", after: "B");
			var contextRequested = 0;
			button.ContextRequested += (_, _) => contextRequested++;

			using var _ = UITestHelper.ResetWindowContent();
			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using (var mouse = injector.GetMouse())
			{
				mouse.PressRight(button.GetAbsoluteCenter());
				mouse.ReleaseRight();
			}
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, contextRequested, "Right-clicking a control inside an InlineUIContainer should raise ContextRequested.");
		}
#endif
	}
}
