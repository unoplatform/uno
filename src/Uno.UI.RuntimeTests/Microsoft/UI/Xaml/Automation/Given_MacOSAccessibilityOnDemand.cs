#if __SKIA__
#nullable enable
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;

/// <summary>
/// The macOS accessibility bridge only builds and maintains the native tree once an accessibility client queries the
/// window. Uses reflection for the runtime-specific types, as <see cref="Given_MultiWindowAccessibility"/> does.
/// </summary>
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
public class Given_MacOSAccessibilityOnDemand
{
	[TestMethod]
	public async Task When_No_Client_Queried_Then_Tree_Is_Built_On_First_Query()
	{
		var window = new Window();
		try
		{
			var button = new Button { Content = "On demand" };
			window.Content = button;
			var activated = false;
			window.Activated += (_, _) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
			await TestServices.WindowHelper.WaitForLoaded(button);
			await TestServices.WindowHelper.WaitForIdle();

			var accessibility = GetAccessibility(button.XamlRoot!);
			Assert.IsFalse(IsAccessibilityEnabled(accessibility), "no client has queried the window yet");
			Assert.IsFalse(IsTreeInitialized(accessibility), "the native tree must not be built before a client asks");

			// What an accessibility client's first query does: ask the window for its children.
			var windowHandle = (nint)accessibility.GetType().GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(accessibility)!;
			var children = objc_msgSend(windowHandle, sel_registerName("accessibilityChildren"));
			var count = objc_msgSend_nuint(children, sel_registerName("count"));

			Assert.IsTrue(IsAccessibilityEnabled(accessibility), "the first query must enable the bridge");
			Assert.IsTrue(IsTreeInitialized(accessibility), "the first query must build the tree");
			Assert.IsTrue(count >= 1, $"the first query must already see the root element (got {count} children)");
		}
		finally
		{
			window.Close();
		}
	}

	[TestMethod]
	[NativeAotCondition(RuntimeTestPlatforms.MacOS, "the RichEditBox is often missing from the native tree, https://github.com/unoplatform/uno/issues/27239")]
	public async Task When_RichEditBox_Has_Header_Then_Placeholder_Is_Native_Placeholder()
	{
		var window = new Window();
		try
		{
			var editor = new RichEditBox { Header = "Notes", PlaceholderText = "Nothing here yet" };
			window.Content = editor;
			var activated = false;
			window.Activated += (_, _) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
			await TestServices.WindowHelper.WaitForLoaded(editor);
			await TestServices.WindowHelper.WaitForIdle();

			var accessibility = GetAccessibility(editor.XamlRoot!);
			var windowHandle = (nint)accessibility.GetType().GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(accessibility)!;
			_ = objc_msgSend(windowHandle, sel_registerName("accessibilityChildren"));
			await TestServices.WindowHelper.WaitForIdle();

			var textArea = FindByRole(windowHandle, "AXTextArea");
			Assert.AreNotEqual(nint.Zero, textArea, "the RichEditBox must be exposed as a native text area");
			Assert.AreEqual("Nothing here yet", GetString(objc_msgSend(textArea, sel_registerName("accessibilityPlaceholderValue"))));
		}
		finally
		{
			window.Close();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25246")]
	[NativeAotCondition(RuntimeTestPlatforms.MacOS, "the TextBox and CheckBox are missing from a new window's native tree, like the RichEditBox in https://github.com/unoplatform/uno/issues/27239")]
	public async Task When_TextBox_Selection_Changes_Then_Native_AXSelectedTextRange_Updates()
	{
		var window = new Window();
		try
		{
			var textBox = new TextBox { Text = "Hello World" };
			window.Content = textBox;
			var activated = false;
			window.Activated += (_, _) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
			await TestServices.WindowHelper.WaitForLoaded(textBox);
			await TestServices.WindowHelper.WaitForIdle();

			var accessibility = GetAccessibility(textBox.XamlRoot!);
			var windowHandle = (nint)accessibility.GetType().GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(accessibility)!;
			_ = objc_msgSend(windowHandle, sel_registerName("accessibilityChildren"));
			await TestServices.WindowHelper.WaitForIdle();

			var nativeTextBox = FindByRole(windowHandle, "AXTextField");
			Assert.AreNotEqual(nint.Zero, nativeTextBox, "the TextBox must be in the native tree");

			textBox.Select(6, 5);
			await TestServices.WindowHelper.WaitForIdle();

			var range = objc_msgSend_range(nativeTextBox, sel_registerName("accessibilitySelectedTextRange"));
			Assert.AreEqual(6, (int)range.Location, "AXSelectedTextRange.location");
			Assert.AreEqual(5, (int)range.Length, "AXSelectedTextRange.length");
			Assert.AreEqual("World", GetString(objc_msgSend(nativeTextBox, sel_registerName("accessibilitySelectedText"))));
		}
		finally
		{
			window.Close();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25244")]
	[NativeAotCondition(RuntimeTestPlatforms.MacOS, "the TextBox and CheckBox are missing from a new window's native tree, like the RichEditBox in https://github.com/unoplatform/uno/issues/27239")]
	public async Task When_Focused_Before_First_Query_Then_Window_Reports_It_As_Focused()
	{
		var window = new Window();
		try
		{
			var textBox = new TextBox { Text = "Focused early" };
			window.Content = new StackPanel { Children = { new Button { Content = "Other" }, textBox } };
			var activated = false;
			window.Activated += (_, _) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
			await TestServices.WindowHelper.WaitForLoaded(textBox);

			textBox.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(textBox, FocusManager.GetFocusedElement(textBox.XamlRoot!));

			var accessibility = GetAccessibility(textBox.XamlRoot!);
			Assert.IsFalse(IsTreeInitialized(accessibility), "no client has queried the window yet");

			var windowHandle = (nint)accessibility.GetType().GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(accessibility)!;
			_ = objc_msgSend(windowHandle, sel_registerName("accessibilityChildren"));
			await TestServices.WindowHelper.WaitForIdle();

			var nativeTextBox = FindByRole(windowHandle, "AXTextField");
			Assert.AreNotEqual(nint.Zero, nativeTextBox, "the TextBox must be in the native tree");

			var focused = objc_msgSend(windowHandle, sel_registerName("accessibilityFocusedUIElement"));
			Assert.AreEqual(
				nativeTextBox,
				focused,
				$"AXFocusedUIElement must be the focused TextBox (got {Marshal.PtrToStringUTF8(object_getClassName(focused))} / {GetString(objc_msgSend(focused, sel_registerName("accessibilityRole")))})");
		}
		finally
		{
			window.Close();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25244")]
	[NativeAotCondition(RuntimeTestPlatforms.MacOS, "the TextBox and CheckBox are missing from a new window's native tree, like the RichEditBox in https://github.com/unoplatform/uno/issues/27239")]
	public async Task When_Tree_Rebuilt_Then_Window_Still_Reports_Focused_Element()
	{
		var window = new Window();
		try
		{
			var other = new CheckBox { Content = "Other" };
			var textBox = new TextBox { Text = "Focused" };
			window.Content = new StackPanel { Children = { other, textBox } };
			var activated = false;
			window.Activated += (_, _) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
			await TestServices.WindowHelper.WaitForLoaded(textBox);

			textBox.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();

			var accessibility = GetAccessibility(textBox.XamlRoot!);
			var windowHandle = (nint)accessibility.GetType().GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(accessibility)!;
			_ = objc_msgSend(windowHandle, sel_registerName("accessibilityChildren"));
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreNotEqual(nint.Zero, FindByRole(windowHandle, "AXCheckBox"), "the CheckBox must be in the initial native tree");

			// Changing the AccessibilityView of an unfocused element rebuilds the native tree, which resets its focus.
			AutomationProperties.SetAccessibilityView(other, AccessibilityView.Raw);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(nint.Zero, FindByRole(windowHandle, "AXCheckBox"), "the native tree must have been rebuilt without the Raw CheckBox");
			var nativeTextBox = FindByRole(windowHandle, "AXTextField");
			Assert.AreNotEqual(nint.Zero, nativeTextBox, "the TextBox must be in the rebuilt native tree");

			var focused = objc_msgSend(windowHandle, sel_registerName("accessibilityFocusedUIElement"));
			Assert.AreEqual(
				nativeTextBox,
				focused,
				$"AXFocusedUIElement must still be the focused TextBox (got {Marshal.PtrToStringUTF8(object_getClassName(focused))} / {GetString(objc_msgSend(focused, sel_registerName("accessibilityRole")))})");
		}
		finally
		{
			window.Close();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27154")]
	public async Task When_ContentDialog_Shown_Repeatedly_Then_Modal_Handlers_Subscribed_Once()
	{
		var window = new Window();
		try
		{
			var root = new Grid();
			window.Content = root;
			var activated = false;
			window.Activated += (_, _) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
			await TestServices.WindowHelper.WaitForLoaded(root);

			var accessibility = GetAccessibility(root.XamlRoot!);
			var windowHandle = (nint)accessibility.GetType().GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(accessibility)!;
			_ = objc_msgSend(windowHandle, sel_registerName("accessibilityChildren"));
			Assert.IsTrue(IsTreeInitialized(accessibility));

			var dialog = new ContentDialog { Title = "Dialog", Content = "Content", CloseButtonText = "Close", XamlRoot = root.XamlRoot };
			var opened = false;
			var closed = false;
			dialog.Opened += (_, _) => opened = true;
			dialog.Closed += (_, _) => closed = true;

			for (var i = 0; i < 3; i++)
			{
				opened = closed = false;
				_ = dialog.ShowAsync();
				await TestServices.WindowHelper.WaitFor(() => opened);
				dialog.Hide();
				await TestServices.WindowHelper.WaitFor(() => closed);
			}

			// The test's own handler plus the accessibility bridge's.
			Assert.AreEqual(2, GetInvocationCount(dialog, nameof(ContentDialog.Opened)), "Opened handlers after 3 shows");
			Assert.AreEqual(2, GetInvocationCount(dialog, nameof(ContentDialog.Closed)), "Closed handlers after 3 shows");
		}
		finally
		{
			window.Close();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25249")]
	public async Task When_Text_Has_CR_Line_Breaks_Then_Native_Lines_Follow_Them()
	{
		var window = new Window();
		try
		{
			var textBox = new TextBox { AcceptsReturn = true, Text = "line one\rline two\r\nline three" };
			window.Content = textBox;
			var activated = false;
			window.Activated += (_, _) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
			await TestServices.WindowHelper.WaitForLoaded(textBox);
			await TestServices.WindowHelper.WaitForIdle();

			var accessibility = GetAccessibility(textBox.XamlRoot!);
			var windowHandle = (nint)accessibility.GetType().GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(accessibility)!;
			_ = objc_msgSend(windowHandle, sel_registerName("accessibilityChildren"));
			await TestServices.WindowHelper.WaitForIdle();

			var textArea = FindByRole(windowHandle, "AXTextArea");
			Assert.AreNotEqual(nint.Zero, textArea, "the multi-line TextBox must be exposed as a native text area");

			var value = GetString(objc_msgSend(textArea, sel_registerName("accessibilityValue")))!;
			var lineStarts = new[] { 0, value.IndexOf("line two", StringComparison.Ordinal), value.IndexOf("line three", StringComparison.Ordinal) };
			Assert.IsTrue(lineStarts[1] > 0 && lineStarts[2] > lineStarts[1], $"unexpected native value '{value}'");

			// Like NSTextView, each line range includes its terminator.
			var rangeForLine = sel_registerName("accessibilityRangeForLine:");
			var lineForIndex = sel_registerName("accessibilityLineForIndex:");
			for (var line = 0; line < 3; line++)
			{
				var end = line < 2 ? lineStarts[line + 1] : value.Length;
				var range = objc_msgSend_range_nint(textArea, rangeForLine, line);
				Assert.AreEqual(lineStarts[line], (int)range.Location, $"AXRangeForLine({line}).location");
				Assert.AreEqual(end - lineStarts[line], (int)range.Length, $"AXRangeForLine({line}).length");
				Assert.AreEqual(line, (int)objc_msgSend_nint(textArea, lineForIndex, lineStarts[line] + 1), $"AXLineForIndex inside line {line}");
			}
		}
		finally
		{
			window.Close();
		}
	}

	private static nint FindByRole(nint element, string role)
	{
		// Only walk Uno's own nodes; touching AppKit's title bar proxies destabilizes later window teardown.
		if (Marshal.PtrToStringUTF8(object_getClassName(element))?.StartsWith("UNO", StringComparison.Ordinal) != true)
		{
			return nint.Zero;
		}

		if (GetString(objc_msgSend(element, sel_registerName("accessibilityRole"))) == role)
		{
			return element;
		}

		var children = objc_msgSend(element, sel_registerName("accessibilityChildren"));
		var count = children == nint.Zero ? 0 : objc_msgSend_nuint(children, sel_registerName("count"));
		for (nuint i = 0; i < count; i++)
		{
			var match = FindByRole(objc_msgSend_index(children, sel_registerName("objectAtIndex:"), i), role);
			if (match != nint.Zero)
			{
				return match;
			}
		}

		return nint.Zero;
	}

	private static int GetInvocationCount(object target, string eventName)
	{
		var field = target.GetType().GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.IsNotNull(field, $"{target.GetType().Name}.{eventName} has no backing field to count its handlers");
		return (field.GetValue(target) as Delegate)?.GetInvocationList().Length ?? 0;
	}

	private static string? GetString(nint nsString)
		=> nsString == nint.Zero ? null : Marshal.PtrToStringUTF8(objc_msgSend(nsString, sel_registerName("UTF8String")));

	private static object GetAccessibility(XamlRoot xamlRoot)
	{
		var xamlRootMap = typeof(XamlRoot).Assembly.GetType("Uno.UI.Hosting.XamlRootMap")!;
		var host = xamlRootMap.GetMethod("GetHostForRoot", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(null, new object[] { xamlRoot })!;
		return host.GetType().GetField("_accessibility", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)
			?? throw new InvalidOperationException("The window host has no accessibility instance.");
	}

	private static bool IsAccessibilityEnabled(object accessibility)
		=> accessibility.GetType().GetProperty("IsAccessibilityEnabled", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(accessibility) is true;

	private static bool IsTreeInitialized(object accessibility)
		=> accessibility.GetType().GetField("_accessibilityTreeInitialized", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(accessibility) is true;

	[DllImport("/usr/lib/libobjc.A.dylib")]
	private static extern nint sel_registerName(string name);

	[DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
	private static extern nint objc_msgSend(nint receiver, nint selector);

	[DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
	private static extern nuint objc_msgSend_nuint(nint receiver, nint selector);

	[DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
	private static extern nint objc_msgSend_index(nint receiver, nint selector, nuint index);

	[DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
	private static extern NSRange objc_msgSend_range(nint receiver, nint selector);

	[DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
	private static extern nint objc_msgSend_nint(nint receiver, nint selector, nint arg);

	[DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
	private static extern NSRange objc_msgSend_range_nint(nint receiver, nint selector, nint arg);

	[DllImport("/usr/lib/libobjc.A.dylib")]
	private static extern nint object_getClassName(nint obj);

	[StructLayout(LayoutKind.Sequential)]
	private struct NSRange
	{
		public nuint Location;
		public nuint Length;
	}
}
#endif
