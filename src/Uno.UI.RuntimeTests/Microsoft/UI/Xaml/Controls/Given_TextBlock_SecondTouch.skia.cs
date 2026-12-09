#if HAS_UNO
using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_SecondTouch
{
	// A touch tap on a selectable TextBlock opens its selection flyout, which is transient: a second touch on the text
	// closes it and reaches the TextBlock.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow("hello uno again", FlowDirection.LeftToRight)]
	[DataRow("שלום עולם שוב", FlowDirection.RightToLeft)]
	[DataRow("مرحبا hello عالم", FlowDirection.RightToLeft)]
	public async Task When_TextBlock_Selection_Flyout_Then_Second_Touch_Reaches_TextBlock(string text, FlowDirection flowDirection)
	{
		var sut = new TextBlock
		{
			Text = text,
			FontSize = 24,
			FlowDirection = flowDirection,
			IsTextSelectionEnabled = true,
			SelectionFlyout = new Flyout { Content = new Border { Width = 60, Height = 20 } },
		};
		var (pressed, tapped) = (0, 0);
		sut.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => pressed++), handledEventsToo: true);
		sut.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, _) => tapped++), handledEventsToo: true);

		try
		{
			var bounds = await UITestHelper.Load(sut);
			var touch = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();
			finger.Press(touch);
			finger.Release();
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			Assert.AreEqual((1, 1), (pressed, tapped), "the first touch reaches the TextBlock");
			Assert.IsTrue(sut.SelectionFlyout?.IsOpen ?? false, "the first touch opens the selection flyout");

			// Past the double-tap delay, so the second touch is a tap of its own. A pointer's injected timestamps advance by
			// the injector's own steps, not the clock, so the second touch takes a new injector: the same one makes it a double tap.
			await Task.Delay(600);
			using var secondFinger = (InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector")).GetFinger();
			secondFinger.Press(touch);
			secondFinger.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual((2, 2), (pressed, tapped), "the second touch (pressed, tapped) reaches the TextBlock");
		}
		finally
		{
			VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}
}
#endif
