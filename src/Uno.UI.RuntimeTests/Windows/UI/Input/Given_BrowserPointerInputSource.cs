#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using PointerEventArgs = global::Windows.UI.Core.PointerEventArgs;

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
	private const int Wheel = 1 << 7;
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

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24703")]
	public void When_WheelDeltaIsFractional_Then_AccumulatesAcrossEvents()
	{
		// Four consecutive trackpad ticks of 0.4 CSS px each (deltaMode=PIXEL). Each event reports the
		// raw fractional delta as-is (unlike Win32/X11, where the OS already accumulates fractional
		// notches into an int before delivering the message), so the source must carry the remainder
		// across events instead of truncating every event to 0.
		var deltas = RaiseWheelEvents(wheelDeltaX: 0, wheelDeltaY: -0.4, count: 4);

		// 0.4+0.4+0.4+0.4 = 1.6px total: the third tick is the first to cross a whole unit (1), and the
		// leftover 0.6 remainder isn't enough to cross another one, so only one event carries a delta.
		CollectionAssert.AreEqual(new[] { 1 }, deltas);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24703")]
	public void When_HorizontalWheelDeltaIsFractional_Then_AccumulatesAcrossEvents()
	{
		var deltas = RaiseWheelEvents(wheelDeltaX: 0.4, wheelDeltaY: 0, count: 4);

		CollectionAssert.AreEqual(new[] { 1 }, deltas);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24703")]
	[DataRow(true)]
	[DataRow(false)]
	public void When_WheelDelta_Held_Back_Then_Result_Follows_Last_Raised_Event(bool handled)
	{
		// The third tick is the first one raised, and the ones after it only add to the remainder.
		var results = new List<int>();
		RaiseWheelEvents(wheelDeltaX: 0, wheelDeltaY: -0.4, count: 4, handled, results);
		RaiseWheelEvents(wheelDeltaX: 0.4, wheelDeltaY: 0, count: 4, handled, results);

		const int Ok = 0;
		const int PreventDefault = 2;
		var raised = handled ? PreventDefault : Ok;

		// Until the app has seen a wheel event, the browser must not act on the input it has not received yet.
		CollectionAssert.AreEqual(
			new[] { PreventDefault, PreventDefault, raised, raised, PreventDefault, PreventDefault, raised, raised },
			results);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24703")]
	public void When_Modifiers_Change_Then_Held_Back_WheelDelta_Ignores_Last_Result()
	{
		// An app that only handles Ctrl+wheel. Its ticks must not zoom the page while they are held back.
		var type = ResolveBrowserPointerInputSourceType();
		var source = CreateUninitializedSource(type);
		TypedEventHandler<object, PointerEventArgs> handler = (_, e) => e.Handled = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control);

		var wheelChanged = type.GetEvent("PointerWheelChanged")!;
		wheelChanged.AddEventHandler(source, handler);

		var results = new List<int>();
		try
		{
			results.Add(RaiseWheelEvent(type, source, wheelDeltaX: 0, wheelDeltaY: -1));
			for (var i = 0; i < 3; i++)
			{
				results.Add(RaiseWheelEvent(type, source, wheelDeltaX: 0, wheelDeltaY: -0.4, ctrl: true));
			}
		}
		finally
		{
			// Without Ctrl, so the modifier state synced from the events does not leak to other tests.
			results.Add(RaiseWheelEvent(type, source, wheelDeltaX: 0, wheelDeltaY: -0.4));
			wheelChanged.RemoveEventHandler(source, handler);
		}

		const int Ok = 0;
		const int PreventDefault = 2;
		CollectionAssert.AreEqual(new[] { Ok, PreventDefault, PreventDefault, PreventDefault, PreventDefault }, results);
	}

	private static List<int> RaiseWheelEvents(double wheelDeltaX, double wheelDeltaY, int count, bool handled = false, List<int>? results = null)
	{
		var type = ResolveBrowserPointerInputSourceType();
		var source = CreateUninitializedSource(type);

		var deltas = new List<int>();
		TypedEventHandler<object, PointerEventArgs> handler = (_, e) =>
		{
			deltas.Add(e.CurrentPoint.Properties.MouseWheelDelta);
			e.Handled = handled;
		};

		var wheelChanged = type.GetEvent("PointerWheelChanged")!;
		wheelChanged.AddEventHandler(source, handler);

		try
		{
			for (var i = 0; i < count; i++)
			{
				var result = RaiseWheelEvent(type, source, wheelDeltaX, wheelDeltaY);
				results?.Add(result);
			}
		}
		finally
		{
			wheelChanged.RemoveEventHandler(source, handler);
		}

		return deltas;
	}

	private static int RaiseWheelEvent(Type type, object source, double wheelDeltaX, double wheelDeltaY, bool ctrl = false)
	{
		var onNativeEvent = type.GetMethod("OnNativeEvent", BindingFlags.NonPublic | BindingFlags.Static)!;
		return (int)onNativeEvent.Invoke(null, new object[]
		{
			source,
			(byte)Wheel,
			/* timestamp */ 0d,
			/* deviceType */ (int)Windows.Devices.Input.PointerDeviceType.Mouse,
			/* pointerId */ 1d,
			/* x */ 0d,
			/* y */ 0d,
			ctrl,
			/* shift */ false,
			/* alt */ false,
			/* meta */ false,
			/* buttons */ 0,
			/* buttonUpdate */ 0,
			/* pressure */ 0.5d,
			wheelDeltaX,
			wheelDeltaY,
			/* hasRelatedTarget */ false,
		})!;
	}

	private static Type ResolveBrowserPointerInputSourceType()
	{
		var type =
			Type.GetType("Uno.UI.Runtime.BrowserPointerInputSource, Uno.UI")
			?? Type.GetType("Uno.UI.Runtime.BrowserPointerInputSource, Uno.UI.Runtime.WebAssembly.Browser");

		Assert.IsNotNull(type, "BrowserPointerInputSource type was not found in the loaded WASM assemblies.");

		return type!;
	}

	// Bypass the constructor: it calls into JS to register the source, which we don't want from a test.
	private static object CreateUninitializedSource(Type type) => RuntimeHelpers.GetUninitializedObject(type);

	private static PointerEventArgs RaiseNativePointerEvent(byte @event, int buttons, int buttonUpdate, Windows.Devices.Input.PointerDeviceType deviceType, double pointerId)
	{
		var type = ResolveBrowserPointerInputSourceType();
		var source = CreateUninitializedSource(type);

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
}
