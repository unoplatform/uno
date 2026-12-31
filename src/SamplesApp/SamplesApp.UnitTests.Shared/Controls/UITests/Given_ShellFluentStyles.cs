#nullable enable

using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SampleControl.Presentation;
using Uno.UI.RuntimeTests;

namespace SamplesApp.Tests;

// Only the WinUI head merges XamlControlsResources in App.xaml, so the toggle must leave them alone (#25306).
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.WinAppSDK)]
public class Given_ShellFluentStyles
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25306")]
	public void When_UseFluentStyles_Changes_On_WinUI_MergedDictionaries_Are_Not_Modified()
	{
		var vm = SampleChooserViewModel.Instance;
		Assert.IsNotNull(vm, "The shell must be up before this test runs.");

		var mergedDictionaries = Application.Current.Resources.MergedDictionaries;
		var was = vm.UseFluentStyles;
		var countBefore = mergedDictionaries.Count;

		try
		{
			vm.UseFluentStyles = !was;
			Assert.AreEqual(countBefore, mergedDictionaries.Count, "Turning Fluent styles off must not touch MergedDictionaries.");

			vm.UseFluentStyles = was;
			Assert.AreEqual(countBefore, mergedDictionaries.Count, "Turning Fluent styles back on must not touch MergedDictionaries.");
		}
		finally
		{
			vm.UseFluentStyles = was;
		}
	}
}
