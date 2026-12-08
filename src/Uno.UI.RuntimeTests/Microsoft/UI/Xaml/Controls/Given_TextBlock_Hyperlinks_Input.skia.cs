using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.DevTools.Input;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// Links added, moved and removed stay reachable by pointer, including on a TextBlock whose only reason to take
	// pointer input is its links. SkiaWasm is excluded (mouse injection), as in Given_RichTextBlock_Input.
	[TestClass]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)]
	public class Given_TextBlock_Hyperlinks_Input
	{
		private static async Task ClickAt(Point point)
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.MoveTo(point);
			await WindowHelper.WaitForIdle();
			mouse.Press();
			await WindowHelper.WaitForIdle();
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}

		private static Hyperlink CreateClickMeLink(Action onClick)
		{
			var hyperlink = new Hyperlink();
			hyperlink.Inlines.Add(new Run { Text = "CLICKMECLICKME" });
			hyperlink.Click += (_, _) => onClick();
			return hyperlink;
		}

		// Not selectable (the default): only a link subscribes this TextBlock to pointer input.
		private static TextBlock CreateTextBlock() => new TextBlock { Width = 400, FontSize = 20, TextWrapping = TextWrapping.NoWrap };

		private static Point OnFirstCharacters(TextBlock textBlock)
		{
			var bounds = textBlock.GetAbsoluteBounds();
			return new Point(bounds.X + 12, bounds.Y + 10);
		}

		[TestMethod]
		[Timeout(120_000)]
		[DataRow("before load")]
		[DataRow("add")]
		[DataRow("insert")]
		[DataRow("span")]
		[DataRow("into a span")]
		[DataRow("replace")]
		public async Task When_Link_Added_Is_Clicked(string change)
		{
			var SUT = CreateTextBlock();
			var existingSpan = new Span();
			existingSpan.Inlines.Add(new Run { Text = "Plain text" });
			if (change != "add")
			{
				SUT.Inlines.Add(existingSpan);
			}

			var clicks = 0;
			var hyperlink = CreateClickMeLink(() => clicks++);

			try
			{
				if (change == "before load")
				{
					SUT.Inlines.Insert(0, hyperlink);
				}

				// "add" loads it empty: 0 wide whatever its Width (WinUI's ActualWidth is the text's own).
				await UITestHelper.Load(SUT, x => x.IsLoaded);

				switch (change)
				{
					case "add":
						SUT.Inlines.Add(hyperlink);
						break;
					case "insert":
						SUT.Inlines.Insert(0, hyperlink);
						break;
					case "span":
						var span = new Span();
						span.Inlines.Add(hyperlink);
						SUT.Inlines.Insert(0, span);
						break;
					case "into a span":
						existingSpan.Inlines.Insert(0, hyperlink);
						break;
					case "replace":
						SUT.Inlines[0] = hyperlink;
						break;
				}

				await WindowHelper.WaitForIdle();
				await ClickAt(OnFirstCharacters(SUT));

				Assert.AreEqual(1, clicks, $"A link added ({change}) should be clickable");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[Timeout(120_000)]
		public async Task When_Link_From_Xaml_Is_Clicked()
		{
			var SUT = (TextBlock)XamlReader.Load(
				"""
				<TextBlock xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="400" FontSize="20">
					<Hyperlink>CLICKMECLICKME</Hyperlink><Run Text=" plain text" />
				</TextBlock>
				""");
			var clicks = 0;
			((Hyperlink)SUT.Inlines[0]).Click += (_, _) => clicks++;

			try
			{
				await UITestHelper.Load(SUT);
				await ClickAt(OnFirstCharacters(SUT));

				Assert.AreEqual(1, clicks, "A link from XAML should be clickable");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[Timeout(120_000)]
		public async Task When_Link_Removed_After_Load_Is_Not_Clicked()
		{
			var SUT = CreateTextBlock();
			var clicks = 0;
			var hyperlink = CreateClickMeLink(() => clicks++);
			SUT.Inlines.Add(hyperlink);
			SUT.Inlines.Add(new Run { Text = " plain text" });

			try
			{
				await UITestHelper.Load(SUT);
				var onLink = OnFirstCharacters(SUT);

				await ClickAt(onLink);
				Assert.AreEqual(1, clicks, "The link should be clickable before it is removed");

				SUT.Inlines.Remove(hyperlink);
				SUT.Inlines.Insert(0, new Run { Text = "CLICKMECLICKME" });
				await WindowHelper.WaitForIdle();
				await ClickAt(onLink);

				Assert.AreEqual(1, clicks, "A removed link must not be activated");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[Timeout(120_000)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Pressed_Link_Removed_It_Keeps_No_Pointer_State(bool collapse)
		{
			// The list of links is rebuilt at the next read or measure, which a collapsed TextBlock doesn't get: a removed
			// link must lose its state when it leaves the content.
			var SUT = CreateTextBlock();
			var clicks = 0;
			var hyperlink = CreateClickMeLink(() => clicks++);
			SUT.Inlines.Add(hyperlink);
			SUT.Inlines.Add(new Run { Text = " plain text" });

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			try
			{
				await UITestHelper.Load(SUT);
				mouse.MoveTo(OnFirstCharacters(SUT));
				await WindowHelper.WaitForIdle();
				mouse.Press();
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(hyperlink.HasPointerState, "The press should reach the link");

				if (collapse)
				{
					SUT.Visibility = Visibility.Collapsed;
				}
				SUT.Inlines.Remove(hyperlink);
				Assert.IsFalse(hyperlink.HasPointerState, "A removed link keeps no pressed or hover state");

				await WindowHelper.WaitForIdle();
				mouse.Release();
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(0, clicks, "A removed link must not be activated");
				Assert.IsFalse(hyperlink.HasPointerState);
			}
			finally
			{
				mouse.Release();
				WindowHelper.WindowContent = null;
			}
		}
	}
}
