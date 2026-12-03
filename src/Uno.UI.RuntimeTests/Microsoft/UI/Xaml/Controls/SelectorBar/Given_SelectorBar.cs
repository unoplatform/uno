#if HAS_UNO
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_SelectorBar
{
	[TestMethod]
	[DataRow(VirtualKey.Right)]
	[DataRow(VirtualKey.GamepadDPadRight)]
	public async Task When_Navigating_Items_With_Keys_Focus_Moves_Every_Press(VirtualKey key)
	{
		var items = new[] { new SelectorBarItem { Text = "One" }, new SelectorBarItem { Text = "Two" }, new SelectorBarItem { Text = "Three" } };
		var selectorBar = new SelectorBar();
		foreach (var item in items)
		{
			selectorBar.Items.Add(item);
		}

		WindowHelper.WindowContent = new StackPanel { Children = { selectorBar } };
		await WindowHelper.WaitForLoaded(selectorBar);
		await WindowHelper.WaitForIdle();

		items[0].Focus(FocusState.Keyboard);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(items[0], FocusManager.GetFocusedElement(selectorBar.XamlRoot));

		var keyboard = selectorBar.XamlRoot!.VisualTree.ContentRoot.InputManager.Keyboard;
		for (var i = 1; i < items.Length; i++)
		{
			keyboard.OnKeyTestingOnly(new KeyEventArgs("test", key, VirtualKeyModifiers.None, new CorePhysicalKeyStatus()), true);
			keyboard.OnKeyTestingOnly(new KeyEventArgs("test", key, VirtualKeyModifiers.None, new CorePhysicalKeyStatus()), false);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(items[i], FocusManager.GetFocusedElement(selectorBar.XamlRoot), $"after press {i}");
		}
	}
}
#endif
