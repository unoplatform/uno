#if HAS_UNO
#nullable enable

using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation
{
	/// <summary>
	/// The hidden "Enable accessibility" button keeps DOM focus once the browser has tabbed to it, while each later Tab
	/// moves XAML focus. A key meant for the focused XAML control then lands on the button as well.
	/// </summary>
	[TestClass]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public class Given_WasmEnableAccessibilityButton
	{
		private const string ButtonId = "uno-enable-accessibility";

		[TestInitialize]
		public void RaiseFocusEvents() => RaiseFocusEventsInUnfocusedPage();

		[TestCleanup]
		public void DisableAccessibilityAfterTest()
		{
			StopRaisingFocusEvents();
			TestServices.WindowHelper.WindowContent = null;
			DisableAccessibility();
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[DataRow("Enter")]
		[DataRow(" ")]
		public async Task When_Key_Pressed_With_Enable_Button_Focused_Then_Only_One_Action_Runs(string key)
		{
			var (action, keys) = await SetUpAsync();
			var clicks = 0;
			action.Click += (s, e) => clicks++;

			// As a browser delivers it: keydown and its auto-repeat at the focused element, keyup at whatever has focus by then.
			await PressAsync(("keydown", key, false), ("keydown", key, true), ("keyup", key, false));

			var enabled = !IsEnableButtonPresent();
			Assert.IsFalse(enabled && clicks > 0, $"One key press must not both turn accessibility on and click the focused XAML button (clicks={clicks}, accessibility enabled={enabled}).");
			Assert.IsTrue(enabled || clicks == 1, $"The key press must do something (clicks={clicks}, accessibility enabled={enabled}).");
			if (enabled)
			{
				var virtualKey = key == " " ? VirtualKey.Space : VirtualKey.Enter;
				Assert.AreEqual(0, keys.Count("KeyDown", virtualKey), "A key that turned accessibility on must not reach the app on its way down.");
				Assert.AreEqual(0, keys.Count("KeyUp", virtualKey), "A key that turned accessibility on must not reach the app on its way up.");
			}

			// The next key press belongs to the app again.
			await PressAsync(("keydown", "a", false), ("keyup", "a", false));
			Assert.AreEqual(1, keys.Count("KeyDown", VirtualKey.A), "The next key down must reach the app.");
			Assert.AreEqual(1, keys.Count("KeyUp", VirtualKey.A), "The next key up must reach the app.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		public async Task When_Other_Key_Pressed_With_Enable_Button_Focused_Then_It_Reaches_The_App()
		{
			var (_, keys) = await SetUpAsync();

			await PressAsync(("keydown", "a", false), ("keyup", "a", false));

			Assert.IsTrue(IsEnableButtonPresent(), "Only Enter and Space turn accessibility on.");
			Assert.AreEqual(1, keys.Count("KeyDown", VirtualKey.A), "The key down must reach the app.");
			Assert.AreEqual(1, keys.Count("KeyUp", VirtualKey.A), "The key up must reach the app.");
		}

		private static async Task<(Button Action, KeyLog Keys)> SetUpAsync()
		{
			DisableAccessibility();
			var action = new Button { Content = "Action" };
			await UITestHelper.Load(new StackPanel { Children = { action } });

			if (!IsEnableButtonPresent())
			{
				Assert.Inconclusive("The app enables accessibility by itself: there is no enable button.");
			}

			// Where a keyboard user ends up: the browser's Tab put DOM focus on the button, later Tabs moved XAML focus.
			Assert.IsTrue(action.Focus(FocusState.Keyboard), "The button must accept the focus.");
			InvokeBrowserJs($"(function(){{document.getElementById('{ButtonId}').focus(); return 'ok';}})()");
			await UITestHelper.WaitForIdle();
			Assert.AreEqual(ButtonId, GetActiveElementId(), "DOM focus must be on the enable button.");
			Assert.AreSame(action, FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot), "XAML focus must be on the action button.");

			var keys = new KeyLog();
			var root = TestServices.WindowHelper.XamlRoot.Content ?? throw new AssertFailedException("The window has no content.");
			root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((s, e) => keys.Add("KeyDown", e.Key)), handledEventsToo: true);
			root.AddHandler(UIElement.KeyUpEvent, new KeyEventHandler((s, e) => keys.Add("KeyUp", e.Key)), handledEventsToo: true);
			return (action, keys);
		}

		private static async Task PressAsync(params (string Type, string Key, bool Repeat)[] events)
		{
			foreach (var (type, key, repeat) in events)
			{
				var code = key switch { " " => "Space", "Enter" => "Enter", _ => "Key" + key.ToUpperInvariant() };
				InvokeBrowserJs(
					"(function(){" +
					$"const init = {{ key: '{key}', code: '{code}', repeat: {(repeat ? "true" : "false")}, bubbles: true, cancelable: true }};" +
					$"(document.activeElement || document.body).dispatchEvent(new KeyboardEvent('{type}', init));" +
					"return 'ok';" +
					"})()");
			}

			for (var i = 0; i < 3; i++)
			{
				await Task.Delay(100);
				await UITestHelper.WaitForIdle();
			}
		}

		private static bool IsEnableButtonPresent()
			=> InvokeBrowserJs($"(function(){{return document.getElementById('{ButtonId}') ? '1' : '0';}})()") == "1";

		private sealed class KeyLog
		{
			private readonly List<(string Kind, VirtualKey Key)> _entries = new();

			public void Add(string kind, VirtualKey key) => _entries.Add((kind, key));

			public int Count(string kind, VirtualKey key) => _entries.FindAll(entry => entry.Kind == kind && entry.Key == key).Count;
		}
	}
}
#endif
