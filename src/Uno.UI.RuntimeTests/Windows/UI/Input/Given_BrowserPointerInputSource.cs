#nullable enable

using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition.Interactions;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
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

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25007")]
	public async Task When_Wheel_Not_Handled_Then_Default_Not_Prevented()
	{
		var target = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(target);

		// With WASM threading the managed result arrives after the event is dispatched, so the default is always prevented.
		var isThreaded = InvokeJs("globalThis.Uno.UI.Runtime.WebAssemblyThreading.isThreadingEnabled().toString()") == "true";
		Assert.AreEqual(isThreaded, DispatchWheel(target), "An unhandled wheel must keep its default so the host page can scroll.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25007")]
	[DataRow(0, DisplayName = "Vertical wheel")]
	[DataRow(100, DisplayName = "Diagonal wheel => the unhandled horizontal part doesn't hide the handled vertical one")]
	public async Task When_Wheel_Handled_Then_Default_Prevented(int deltaX)
	{
		var target = new ScrollViewer
		{
			Width = 100,
			Height = 100,
			Content = new Border { Height = 1000, Background = new SolidColorBrush(Colors.Red) },
		};
		await UITestHelper.Load(target);

		Assert.IsTrue(DispatchWheel(target, deltaX: deltaX), "A wheel that scrolled the ScrollViewer must not also scroll the page.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25007")]
	public async Task When_Wheel_Redirected_To_InteractionTracker_Then_Default_Prevented()
	{
		var target = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(target);

		var visual = ElementCompositionPreview.GetElementVisual(target);
		using var tracker = InteractionTracker.Create(visual.Compositor);
		using var source = VisualInteractionSource.Create(visual);
		source.ManipulationRedirectionMode = VisualInteractionSourceRedirectionMode.PointerWheelOnly;
		source.PositionYSourceMode = InteractionSourceMode.EnabledWithInertia;
		tracker.InteractionSources.Add(source);

		Assert.IsTrue(DispatchWheel(target), "A wheel sent to an InteractionTracker must not also scroll the page, even at the tracker's extent.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25007")]
	[DataRow(true, false, DisplayName = "Browser zoom enabled => ctrl+wheel zooms the page")]
	[DataRow(false, true, DisplayName = "Browser zoom disabled => ctrl+wheel is blocked")]
	public async Task When_Ctrl_Wheel_Not_Handled_Then_Default_Follows_Browser_Zoom(bool isBrowserZoomEnabled, bool expectedPrevented)
	{
		var target = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(target);

		var wasEnabled = InvokeJs("globalThis.Uno.UI.Runtime.BrowserInputHelper.isBrowserZoomEnabled.toString()");
		try
		{
			InvokeJs($"(function(){{globalThis.Uno.UI.Runtime.BrowserInputHelper.setBrowserZoomEnabled({(isBrowserZoomEnabled ? "true" : "false")}); return 'ok';}})()");

			Assert.AreEqual(expectedPrevented, DispatchWheel(target, ctrlKey: true));
		}
		finally
		{
			InvokeJs($"(function(){{globalThis.Uno.UI.Runtime.BrowserInputHelper.setBrowserZoomEnabled({wasEnabled}); return 'ok';}})()");
		}
	}

	// Returns whether the runtime called preventDefault() on the wheel event.
	private static bool DispatchWheel(FrameworkElement target, bool ctrlKey = false, int deltaX = 0)
	{
		var (x, y) = GetCenter(target);

		return InvokeJs(
			"(function(){" +
			$"const evt = new WheelEvent('wheel', {{ bubbles: true, cancelable: true, clientX: {x}, clientY: {y}, deltaX: {deltaX}, deltaY: 100, deltaMode: 0, ctrlKey: {(ctrlKey ? "true" : "false")} }});" +
			"document.getElementById('uno-canvas').dispatchEvent(evt);" +
			"return evt.defaultPrevented.toString();" +
			"})()") == "true";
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
}
