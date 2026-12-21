#if __SKIA__
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Windows.System;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Input;

/// <summary>
/// Drives the native macOS key handling of the window directly. Uses reflection for the runtime-specific types.
/// </summary>
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
public class Given_MacOSKeyboardInput
{
	private const ushort kVK_ANSI_S = 1;
	private const int kCGKeyboardEventAutorepeat = 8;
	private const int kCGEventFlagsChanged = 12;
	private const ulong kCGEventFlagMaskShift = 0x20000;
	private const ulong NSEventModifierFlagShift = 1 << 17;

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25270")]
	public async Task When_Key_Auto_Repeats_Then_KeyStatus_Reports_WasKeyDown()
	{
		var window = new Window();
		var cgEvents = new List<nint>();
		try
		{
			var button = new Button { Content = "Target" };
			window.Content = button;
			var activated = false;
			window.Activated += (_, _) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
			await TestServices.WindowHelper.WaitForLoaded(button);

			button.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();

			var downs = new List<global::Windows.UI.Core.CorePhysicalKeyStatus>();
			var ups = new List<global::Windows.UI.Core.CorePhysicalKeyStatus>();
			button.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) => downs.Add(e.KeyStatus)), handledEventsToo: true);
			button.AddHandler(UIElement.KeyUpEvent, new KeyEventHandler((_, e) => ups.Add(e.KeyStatus)), handledEventsToo: true);

			var windowHandle = GetWindowHandle(button.XamlRoot!);
			void Send(bool keyDown, bool isRepeat)
			{
				var cgEvent = CGEventCreateKeyboardEvent(nint.Zero, kVK_ANSI_S, keyDown);
				cgEvents.Add(cgEvent);
				CGEventSetIntegerValueField(cgEvent, kCGKeyboardEventAutorepeat, isRepeat ? 1 : 0);
				var nsEvent = objc_msgSend(objc_getClass("NSEvent"), sel_registerName("eventWithCGEvent:"), cgEvent);
				Assert.AreNotEqual(nint.Zero, nsEvent);

				// -[UNOWindow sendEvent:] drops input while the app is inactive, so call its key handler directly.
				_ = objc_msgSend(windowHandle, sel_registerName("processKey:"), nsEvent);
			}

			Send(keyDown: true, isRepeat: false);
			Send(keyDown: true, isRepeat: true);
			Send(keyDown: true, isRepeat: true);
			Send(keyDown: false, isRepeat: false);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(3, downs.Count);
			Assert.IsFalse(downs[0].WasKeyDown, "the first key down is a fresh press");
			Assert.IsTrue(downs[1].WasKeyDown, "an auto-repeat key down must report WasKeyDown");
			Assert.IsTrue(downs[2].WasKeyDown, "an auto-repeat key down must report WasKeyDown");
			CollectionAssert.AreEqual(new uint[] { 1, 1, 1 }, downs.ConvertAll(s => s.RepeatCount));
			Assert.AreEqual(1, ups.Count);
			Assert.AreEqual(1u, ups[0].RepeatCount);
			Assert.IsTrue(ups[0].WasKeyDown, "a key up must report WasKeyDown, like WM_KEYUP");
		}
		finally
		{
			foreach (var cgEvent in cgEvents)
			{
				CFRelease(cgEvent);
			}
			window.Close();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25245")]
	public async Task When_FlagsChanged_Without_KeyCode_Then_No_Character_Is_Typed()
	{
		var window = new Window();
		var cgEvent = nint.Zero;
		try
		{
			var textBox = new TextBox();
			window.Content = textBox;
			var activated = false;
			window.Activated += (_, _) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
			await TestServices.WindowHelper.WaitForLoaded(textBox);

			textBox.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();

			var keys = new List<VirtualKey>();
			textBox.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) => keys.Add(e.Key)), handledEventsToo: true);

			// A synthesized Shift flag change that leaves the key code at 0, which is also kVK_ANSI_A.
			cgEvent = CGEventCreateKeyboardEvent(nint.Zero, 0, true);
			CGEventSetType(cgEvent, kCGEventFlagsChanged);
			CGEventSetFlags(cgEvent, kCGEventFlagMaskShift);
			var nsEvent = objc_msgSend(objc_getClass("NSEvent"), sel_registerName("eventWithCGEvent:"), cgEvent);
			Assert.AreNotEqual(nint.Zero, nsEvent);

			// -[UNOWindow sendEvent:] drops input while the app is inactive, so call its flags-changed handler directly.
			_ = objc_msgSend_flags(GetWindowHandle(textBox.XamlRoot!), sel_registerName("processModifiers:event:"), NSEventModifierFlagShift, nsEvent);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(string.Empty, textBox.Text, "a modifier change must not type a character");
			CollectionAssert.AreEqual(new[] { VirtualKey.Shift }, keys, "the key down must report the modifier that changed");
		}
		finally
		{
			if (cgEvent != nint.Zero)
			{
				CFRelease(cgEvent);
			}
			window.Close();
		}
	}

	private static nint GetWindowHandle(XamlRoot xamlRoot)
	{
		var xamlRootMap = typeof(XamlRoot).Assembly.GetType("Uno.UI.Hosting.XamlRootMap")!;
		var host = xamlRootMap.GetMethod("GetHostForRoot", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(null, new object[] { xamlRoot })!;
		return (nint)host.GetType().GetProperty("NativeWindowHandle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(host)!;
	}

	[DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
	private static extern nint CGEventCreateKeyboardEvent(nint source, ushort virtualKey, [MarshalAs(UnmanagedType.I1)] bool keyDown);

	[DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
	private static extern void CGEventSetIntegerValueField(nint cgEvent, int field, long value);

	[DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
	private static extern void CGEventSetType(nint cgEvent, int type);

	[DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
	private static extern void CGEventSetFlags(nint cgEvent, ulong flags);

	[DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
	private static extern void CFRelease(nint obj);

	[DllImport("/usr/lib/libobjc.A.dylib")]
	private static extern nint objc_getClass(string name);

	[DllImport("/usr/lib/libobjc.A.dylib")]
	private static extern nint sel_registerName(string name);

	[DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
	private static extern nint objc_msgSend(nint receiver, nint selector, nint arg);

	[DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
	private static extern byte objc_msgSend_flags(nint receiver, nint selector, ulong flags, nint arg);
}
#endif
