using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Input;

[TestClass]
public class Given_PointerCapture
{
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27279")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Mouse_Press_In_ChildElement_Then_Mouse_Exit_FatherElement(bool slowDrag)
	{
		var child = new Border { Width = 60, Height = 60, Background = new SolidColorBrush(Colors.CornflowerBlue) };
		var father = new Border
		{
			Width = 300,
			Height = 300,
			Margin = new Thickness(24),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Background = new SolidColorBrush(Colors.LightGray),
			Child = child,
		};
		var events = new List<string>();
		var fatherEntered = 0;
		var fatherExited = 0;
		var childExited = 0;
		father.PointerEntered += (_, _) => { fatherEntered++; events.Add("father.Entered"); };
		father.PointerExited += (_, _) => { fatherExited++; events.Add("father.Exited"); };
		father.PointerCaptureLost += (_, _) => events.Add("father.CaptureLost");

		child.PointerEntered += (_, _) => events.Add("child.Entered");
		child.PointerExited += (_, _) => { childExited++; events.Add("child.Exited"); };
		child.PointerPressed += (_, e) => { events.Add("child.Pressed"); child.CapturePointer(e.Pointer); e.Handled = true; };
		child.PointerReleased += (_, e) => { events.Add("child.Released"); child.ReleasePointerCapture(e.Pointer); e.Handled = true; };
		child.PointerCaptureLost += (_, _) => events.Add("child.CaptureLost");

		await UITestHelper.Load(new Grid { Background = new SolidColorBrush(Colors.White), Children = { father } });
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		var fatherBounds = father.GetAbsoluteBounds();
		var childBounds = child.GetAbsoluteBounds();
		var childCenter = child.GetAbsoluteCenter();
		var outside = new Point(fatherBounds.Right + 60, fatherBounds.Bottom + 60); // make sure exit father, but in test window
		events.Add($"[start] slowDrag={slowDrag}");

		mouse.MoveTo(childCenter, steps: 1);
		await WindowHelper.WaitForIdle();
		events.Add("[move-in]");

		mouse.Press(childCenter);
		await WindowHelper.WaitForIdle();
		events.Add("[press]");

		if (slowDrag)
		{
			// Leave the child while still inside the father, then leave the father on later moves.
			var mid = new Point(childBounds.Right + 20, childCenter.Y);
			for (var i = 1; i <= 4; i++)
			{
				mouse.MoveTo(new Point(childCenter.X + (mid.X - childCenter.X) * i / 4, childCenter.Y), steps: 1);
				await WindowHelper.WaitForIdle();
			}
			events.Add("[slow: leave-child]");

			for (var i = 1; i <= 8; i++)
			{
				mouse.MoveTo(new Point(mid.X + (outside.X - mid.X) * i / 8, mid.Y + (outside.Y - mid.Y) * i / 8), steps: 1);
				await WindowHelper.WaitForIdle();
			}
		}
		else
		{
			mouse.MoveTo(outside, steps: 1); // one jump leaves both the child and the father
		}

		await WindowHelper.WaitForIdle();
		events.Add(slowDrag ? "[slow: leave-father]" : "[jump: leave-father]");

		mouse.Release(); // release mouse on the outside of father
		await WindowHelper.WaitForIdle();
		events.Add("[released]");

		Assert.AreEqual(1, fatherExited, $"The deferred exit should be raised when the capture ends. events: {string.Join(" | ", events)}");
		Assert.AreEqual(1, childExited, $"The capture target should exit once. events: {string.Join(" | ", events)}");

		mouse.MoveTo(new Point(outside.X + 20, outside.Y + 20), steps: 1); // move more outside
		await WindowHelper.WaitForIdle();
		events.Add("[moved-more]");

		Assert.AreEqual(1, fatherEntered, $"events: {string.Join(" | ", events)}");
		Assert.AreEqual(1, fatherExited, $"The father should not receive a duplicate exit. events: {string.Join(" | ", events)}");
		Assert.IsTrue(events.IndexOf("father.Entered") < events.IndexOf("father.Exited"), $"father.Entered should precede father.Exited. events: {string.Join(" | ", events)}");
		Assert.IsTrue(events.IndexOf("child.Exited") < events.IndexOf("father.Exited"), $"child.Exited should precede father.Exited. events: {string.Join(" | ", events)}");
	}
}
