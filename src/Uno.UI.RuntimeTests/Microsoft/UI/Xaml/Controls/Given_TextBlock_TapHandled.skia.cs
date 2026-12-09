#if HAS_UNO
using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// TextSelectionManager::OnTapped and OnDoubleTapped mark the gesture handled, and WinUI runs the core class handler
// before the app's handlers (dll\eventmgr.cpp): on a selectable TextBlock, an app sees the tap only with handledEventsToo.
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_TapHandled
{
	[TestMethod]
	[Timeout(60_000)]
	[DataRow("Own", FlowDirection.LeftToRight)]
	[DataRow("Own", FlowDirection.RightToLeft)]
	[DataRow("Ancestor", FlowDirection.LeftToRight)]
	[DataRow("Ancestor", FlowDirection.RightToLeft)]
	[DataRow("HandledEventsToo", FlowDirection.LeftToRight)]
	[DataRow("HandledEventsToo", FlowDirection.RightToLeft)]
	public async Task When_Selectable_Then_Tap_And_DoubleTap_Arrive_Handled(string subscriber, FlowDirection flowDirection)
	{
		var sut = new TextBlock
		{
			Text = flowDirection == FlowDirection.RightToLeft ? "שלום עולם שוב" : "hello world again",
			FontSize = 24,
			FlowDirection = flowDirection,
			IsTextSelectionEnabled = true,
			HorizontalAlignment = HorizontalAlignment.Left,
		};
		var ancestor = new Border { Child = sut };
		var (tapped, doubleTapped) = (0, 0);
		switch (subscriber)
		{
			case "Own":
				sut.Tapped += (_, _) => tapped++;
				sut.DoubleTapped += (_, _) => doubleTapped++;
				break;
			case "Ancestor":
				ancestor.Tapped += (_, _) => tapped++;
				ancestor.DoubleTapped += (_, _) => doubleTapped++;
				break;
			default:
				sut.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => tapped += e.Handled ? 1 : 100), handledEventsToo: true);
				sut.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler((_, e) => doubleTapped += e.Handled ? 1 : 100), handledEventsToo: true);
				break;
		}

		try
		{
			await UITestHelper.Load(ancestor, _ => sut.IsLoaded && sut.ActualWidth > 0);
			var center = sut.GetAbsoluteBounds().GetCenter();

			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(center);
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			await Task.Delay(600);
			int tappedBeforeSecondClick;
			using (var mouse = InputInjector.TryCreate()!.GetMouse())
			{
				mouse.MoveTo(center);
				mouse.Press();
				mouse.Release();
				await WindowHelper.WaitForIdle();
				tappedBeforeSecondClick = tapped;
				mouse.Press();
				mouse.Release();
			}
			await WindowHelper.WaitForIdle();

			if (subscriber == "Ancestor")
			{
				// The double-click's second click is left out: an ancestor's own gesture recognizer raises a Tapped for it
				// whatever handled the DoubleTapped below it, a plain Border's included.
				Assert.AreEqual((0, 0), (tappedBeforeSecondClick, doubleTapped), "(Tapped before the second click, DoubleTapped) seen by the ancestor");
				return;
			}

			// A handledEventsToo handler counts 1 for a handled gesture: the mouse's first click is a tap of its own.
			var expected = subscriber == "HandledEventsToo" ? (2, 1) : (0, 0);
			Assert.AreEqual(expected, (tapped, doubleTapped), "(Tapped, DoubleTapped) seen by the app's handler");
		}
		finally
		{
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}
}
#endif
