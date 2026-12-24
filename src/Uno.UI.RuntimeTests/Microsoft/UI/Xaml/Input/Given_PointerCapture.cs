using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.Extensions;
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
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Mouse_Press_In_ChildElement_Then_Mouse_Exit_FatherElement()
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
		var fatherExited = 0;
		father.PointerEntered += (_, _) => events.Add("father Entered");
		father.PointerExited += (_, _) => { fatherExited++; events.Add("father.Exited"); };
		father.PointerCaptureLost += (_, _) => events.Add("father.CaptureLost");

		child.PointerEntered += (_, _) => events.Add("child.Entered");
		child.PointerExited += (_, _) => events.Add("child.Exit");
		child.PointerPressed += (_, e) => { events.Add("child.Pressed"); child.CapturePointer(e.Pointer); e.Handled = true; };
		child.PointerReleased += (_, e) => { events.Add("child.Released"); child.ReleasePointerCapture(e.Pointer); e.Handled = true; };
		child.PointerCaptureLost += (_, _) => events.Add("child.CaptureLost");

		var fatherMove = 0;
		var childMove = 0;
		child.PointerMoved += (_, _) => childMove++;
		father.PointerMoved += (_, _) => fatherMove++;

		await UITestHelper.Load(new Grid { Background = new SolidColorBrush(Colors.White), Children = { father } });
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		var bounds = father.GetAbsoluteBounds();
		var childCenter = child.GetAbsoluteBounds().GetCenter();
		var outside = new Point(bounds.Right + 60, bounds.Bottom + 60); // make sure exit father, but in test window
		events.Add($"[Start] fatherOver={father.IsPointerOver} childOver={child.IsPointerOver}");

		mouse.MoveTo(childCenter);
		await WindowHelper.WaitForIdle();
		events.Add($"[move-in] fatherOver={father.IsPointerOver} childOver={child.IsPointerOver} fMove={fatherMove} cMove={childMove}");

		mouse.Press(childCenter);
		await WindowHelper.WaitForIdle();
		events.Add($"[press] fatherOver={father.IsPointerOver} childOver={child.IsPointerOver}");

		mouse.MoveTo(outside);        // move to father outside
		await WindowHelper.WaitForIdle();
		events.Add($"[drag-out] fatherOver={father.IsPointerOver} childOver={child.IsPointerOver} fMove={fatherMove} cMove={childMove}");

		mouse.Release();              // release mouse on the outside of father  
		await WindowHelper.WaitForIdle();
		events.Add($"[released] fatherOver={father.IsPointerOver} childOver={child.IsPointerOver}");

		mouse.MoveTo(new Point(outside.X + 20, outside.Y + 20)); // move more outside
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(1, fatherExited, "events: " + String.Join(" | ", events));
	}
}
