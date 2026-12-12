#nullable enable

using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_RadioButtons
{
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)] // KeyboardHelper sends no keys on WinAppSDK
	public async Task When_Left_On_First_Item_Then_Focus_And_Selection_Stay()
	{
		var sut = await LoadSideBySide();
		var first = (RadioButton)sut.ContainerFromIndex(0);

		first.Focus(FocusState.Keyboard);
		await WindowHelper.WaitForIdle();

		await KeyboardHelper.Left();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(0, sut.SelectedIndex);
		Assert.AreSame(first, FocusManager.GetFocusedElement(WindowHelper.XamlRoot));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)] // KeyboardHelper sends no keys on WinAppSDK
	public async Task When_Left_On_Last_Item_Then_Focus_And_Selection_Move_Left()
	{
		var sut = await LoadSideBySide();
		var first = (RadioButton)sut.ContainerFromIndex(0);
		var last = (RadioButton)sut.ContainerFromIndex(1);

		sut.SelectedIndex = 1;
		last.Focus(FocusState.Keyboard);
		await WindowHelper.WaitForIdle();

		await KeyboardHelper.Left();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(0, sut.SelectedIndex);
		Assert.AreSame(first, FocusManager.GetFocusedElement(WindowHelper.XamlRoot));
	}

	private static async Task<RadioButtons> LoadSideBySide()
	{
		var sut = new RadioButtons { MaxColumns = 2, ItemsSource = new[] { "Alpha", "Bravo" }, SelectedIndex = 0 };
		await UITestHelper.Load(sut);
		return sut;
	}
}
