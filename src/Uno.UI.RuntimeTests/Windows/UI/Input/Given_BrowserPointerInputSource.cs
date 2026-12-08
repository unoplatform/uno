#nullable enable

using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using PointerEventArgs = global::Windows.UI.Core.PointerEventArgs;
#if HAS_UNO
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Input;

[TestClass]
[RunsOnUIThread]
public class Given_BrowserPointerInputSource
{
	// Values mirror the private HtmlPointerEvent / HtmlPointerButtonsState / HtmlPointerButtonUpdate
	// enums in BrowserPointerInputSource, which themselves match the DOM PointerEvent contract.
	private const int PointerDown = 1 << 2;
	private const int PointerUp = 1 << 3;
	private const int ButtonsLeft = 1; // left button or touch contact
	private const int ButtonsX1 = 8; // back button held
	private const int ButtonsX2 = 16; // forward button held
	private const int UpdateLeft = 0; // left button or touch contact updated
	private const int UpdateX1 = 3; // back button updated
	private const int UpdateX2 = 4; // forward button updated

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23509")]
	[DataRow(PointerDown, ButtonsX2, UpdateX2, PointerUpdateKind.XButton2Pressed, DisplayName = "Forward button down => XButton2Pressed")]
	[DataRow(PointerUp, 0, UpdateX2, PointerUpdateKind.XButton2Released, DisplayName = "Forward button up => XButton2Released")]
	[DataRow(PointerDown, ButtonsX1, UpdateX1, PointerUpdateKind.XButton1Pressed, DisplayName = "Back button down => XButton1Pressed")]
	[DataRow(PointerUp, 0, UpdateX1, PointerUpdateKind.XButton1Released, DisplayName = "Back button up => XButton1Released")]
	public void When_XButton_Then_Reports_Matching_UpdateKind(int @event, int buttons, int buttonUpdate, PointerUpdateKind expected)
	{
		var args = RaiseNativePointerEvent((byte)@event, buttons, buttonUpdate, Windows.Devices.Input.PointerDeviceType.Mouse, pointerId: 1);

		Assert.AreEqual(expected, (PointerUpdateKind)args.CurrentPoint.Properties.PointerUpdateKind);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public void When_Touch_PointerIds_Are_Negative_Then_Each_Touch_Is_A_Distinct_Pointer()
	{
		// Safari 27 on iPadOS gives each touch a large negative pointerId, one more than the previous touch.
		const double firstTouch = -972113959;
		const double secondTouch = -972113958;
		const Windows.Devices.Input.PointerDeviceType touch = Windows.Devices.Input.PointerDeviceType.Touch;

		var firstDown = RaiseNativePointerEvent(PointerDown, ButtonsLeft, UpdateLeft, touch, firstTouch);
		var secondDown = RaiseNativePointerEvent(PointerDown, ButtonsLeft, UpdateLeft, touch, secondTouch);
		var firstUp = RaiseNativePointerEvent(PointerUp, 0, UpdateLeft, touch, firstTouch);

		Assert.AreNotEqual(firstDown.CurrentPoint.PointerId, secondDown.CurrentPoint.PointerId, "Both touches were reported as the same pointer.");
		Assert.AreEqual(firstDown.CurrentPoint.PointerId, firstUp.CurrentPoint.PointerId, "The touch changed pointer between down and up.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27277")]
	[DataRow("altKey", VirtualKeyModifiers.Menu)]
	[DataRow("metaKey", VirtualKeyModifiers.Windows)]
	[DataRow("ctrlKey", VirtualKeyModifiers.Control)]
	[DataRow("shiftKey", VirtualKeyModifiers.Shift)]
	public async Task When_Modifier_Held_Then_PointerPressed_Reports_It(string domModifier, VirtualKeyModifiers expected)
	{
		var target = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		VirtualKeyModifiers? reported = null;
		target.PointerPressed += (_, e) => reported = e.KeyModifiers;

		await UITestHelper.Load(target);
		var (x, y) = GetCenter(target);

		// The release carries no modifier, so the modifier state synced from the press does not leak to other tests.
		InvokeJs(
			"(function(){" +
			"const canvas = document.getElementById('uno-canvas');" +
			$"const init = {{ bubbles: true, cancelable: true, pointerId: 1, pointerType: 'mouse', isPrimary: true, clientX: {x}, clientY: {y}, button: 0 }};" +
			$"canvas.dispatchEvent(new PointerEvent('pointerdown', {{ ...init, buttons: 1, {domModifier}: true }}));" +
			"canvas.dispatchEvent(new PointerEvent('pointerup', { ...init, buttons: 0 }));" +
			"return 'ok';" +
			"})()");

		// With WASM threads, the DOM event reaches the UI thread asynchronously.
		await TestServices.WindowHelper.WaitFor(() => reported is not null, message: "PointerPressed was not raised.");
		Assert.AreEqual(expected, reported);
	}

	private static (string X, string Y) GetCenter(FrameworkElement element)
	{
		var center = element.TransformToVisual(null).TransformPoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2));

		return (center.X.ToString(CultureInfo.InvariantCulture), center.Y.ToString(CultureInfo.InvariantCulture));
	}

	private static string InvokeJs(string javascript)
	{
#if HAS_UNO
		return global::Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper.InvokeBrowserJs(javascript);
#else
		throw new NotSupportedException("JavaScript is only available in the browser.");
#endif
	}

	private static PointerEventArgs RaiseNativePointerEvent(byte @event, int buttons, int buttonUpdate, Windows.Devices.Input.PointerDeviceType deviceType, double pointerId)
	{
		var type =
			Type.GetType("Uno.UI.Runtime.BrowserPointerInputSource, Uno.UI")
			?? Type.GetType("Uno.UI.Runtime.BrowserPointerInputSource, Uno.UI.Runtime.WebAssembly.Browser");

		Assert.IsNotNull(type, "BrowserPointerInputSource type was not found in the loaded WASM assemblies.");

		// Bypass the constructor: it calls into JS to register the source, which we don't want from a test.
		var source = RuntimeHelpers.GetUninitializedObject(type);

		PointerEventArgs? captured = null;
		TypedEventHandler<object, PointerEventArgs> handler = (_, e) => captured = e;

		var pressed = type.GetEvent("PointerPressed")!;
		var released = type.GetEvent("PointerReleased")!;
		pressed.AddEventHandler(source, handler);
		released.AddEventHandler(source, handler);

		try
		{
			var onNativeEvent = type.GetMethod("OnNativeEvent", BindingFlags.NonPublic | BindingFlags.Static)!;
			onNativeEvent.Invoke(null, new object[]
			{
				source,
				@event,
				/* timestamp */ 0d,
				(int)deviceType,
				pointerId,
				/* x */ 0d,
				/* y */ 0d,
				/* ctrl */ false,
				/* shift */ false,
				/* alt */ false,
				/* meta */ false,
				buttons,
				buttonUpdate,
				/* pressure */ 0.5d,
				/* wheelDeltaX */ 0d,
				/* wheelDeltaY */ 0d,
				/* hasRelatedTarget */ false,
			});
		}
		finally
		{
			pressed.RemoveEventHandler(source, handler);
			released.RemoveEventHandler(source, handler);
		}

		Assert.IsNotNull(captured, "BrowserPointerInputSource did not raise a pointer event.");

		return captured!;
	}

#if HAS_UNO
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Thumb_Released_Outside_Page_Then_Drag_Completes()
	{
		var thumb = new Thumb
		{
			Width = 40,
			Height = 40,
			Margin = new Thickness(100),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		var verticalChange = 0d;
		var completed = false;
		thumb.DragDelta += (_, e) => verticalChange += e.VerticalChange;
		thumb.DragCompleted += (_, _) => completed = true;

		// Managed code may get the dispatched browser events later (on the threads build it runs off the browser's main
		// thread), so each step waits for its outcome. The root sees every move, whether the thumb captured it or not.
		var lastMoveY = double.NaN;
		var root = new Grid { Background = new SolidColorBrush(Colors.Transparent), Children = { thumb } };
		root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) => lastMoveY = e.GetCurrentPoint(null).Position.Y), handledEventsToo: true);

		await UITestHelper.Load(root);
		var (x, y) = (thumb.GetAbsoluteCenter().X, thumb.GetAbsoluteCenter().Y);
		const double outsideY = -40;

		try
		{
			// The sequence Chrome sends when the pointer leaves the page with the button held and is released outside:
			// everything outside the page is targeted at the <html> element.
			DispatchDomMouseEvent("pointerdown", "canvas", x, y, buttons: 1, button: 0);
			DispatchDomMouseEvent("pointermove", "canvas", x, y + 10, buttons: 1);
			DispatchDomMouseEvent("pointerout", "canvas", x, outsideY, buttons: 1, relatedTarget: "html");
			DispatchDomMouseEvent("pointerover", "html", x, outsideY, buttons: 1, relatedTarget: "canvas");
			DispatchDomMouseEvent("pointermove", "html", x, outsideY, buttons: 1);
			await UITestHelper.WaitFor(() => Math.Abs(verticalChange - (outsideY - y)) <= 1, timeoutMS: 3000, message: "The thumb did not follow the pointer out of the page.");

			DispatchDomMouseEvent("pointerup", "html", x, outsideY, buttons: 0, button: 0);
			await UITestHelper.WaitFor(() => completed, timeoutMS: 3000, message: "The release outside of the page did not complete the drag.");
			var changeAtRelease = verticalChange;

			DispatchDomMouseEvent("pointerout", "html", x, y + 60, buttons: 0, relatedTarget: "canvas");
			DispatchDomMouseEvent("pointerover", "canvas", x, y + 60, buttons: 0, relatedTarget: "html");
			DispatchDomMouseEvent("pointermove", "canvas", x, y + 60, buttons: 0);
			await UITestHelper.WaitFor(() => lastMoveY > y + 40, timeoutMS: 3000, message: "The move back into the page did not reach the app.");

			Assert.AreEqual(changeAtRelease, verticalChange, "The thumb kept dragging after the button was released outside of the page.");
		}
		finally
		{
			if (thumb.IsDragging)
			{
				DispatchDomMouseEvent("pointerup", "canvas", x, y, buttons: 0, button: 0);
			}
		}
	}

	private static void DispatchDomMouseEvent(string type, string target, double x, double y, int buttons, int button = -1, string? relatedTarget = null)
	{
		static string Element(string? name) => name switch
		{
			"canvas" => "document.getElementById('uno-canvas')",
			"html" => "document.documentElement",
			_ => "null",
		};

		WasmSemanticDomHelper.InvokeBrowserJs(string.Create(
			CultureInfo.InvariantCulture,
			$"(function(){{ {Element(target)}.dispatchEvent(new PointerEvent('{type}', {{ bubbles: true, cancelable: true, composed: true, pointerId: 1, pointerType: 'mouse', isPrimary: true, clientX: {x}, clientY: {y}, buttons: {buttons}, button: {button}, relatedTarget: {Element(relatedTarget)} }})); return 'ok'; }})()"));
	}
#endif
}
