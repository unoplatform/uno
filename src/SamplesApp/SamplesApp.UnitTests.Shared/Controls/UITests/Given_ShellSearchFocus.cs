#nullable enable

using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using SampleControl.Presentation;
using Uno.UI.RuntimeTests;

namespace SamplesApp.Tests;

[TestClass]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.WinAppSDK)]
[RunsOnUIThread]
public class Given_ShellSearchFocus
{
	[TestMethod]
	public async Task When_Shell_Is_Detached_For_A_Full_Window_Test_Then_No_Text_Control_Gets_Focus()
	{
		var vm = SampleChooserViewModel.Instance;
		var wasAutomation = vm.IsAutomationRun;

		// WinUI only focuses the search box for an instant, so checking the focused element afterwards would miss it.
		List<string> focusedTextControls = new();
		void OnLosingFocus(object? sender, LosingFocusEventArgs args)
		{
			if (args.NewFocusedElement is TextBox or RichEditBox or PasswordBox)
			{
				focusedTextControls.Add(args.NewFocusedElement.ToString()!);
			}
		}

		try
		{
			vm.IsAutomationRun = true;

			// The header button that has the focus when an automated run starts.
			var infoButton = FindByName(TestServices.WindowHelper.XamlRoot.Content!, "InfoButton") as Control;
			Assert.IsNotNull(infoButton);
			Assert.IsTrue(infoButton.Focus(FocusState.Programmatic));
			await TestServices.WindowHelper.WaitForIdle();

			FocusManager.LosingFocus += OnLosingFocus;

			// What the runner does around a [RequiresFullWindow] test.
			TestServices.WindowHelper.UseActualWindowRoot = true;
			TestServices.WindowHelper.SaveOriginalWindowContent();

			var content = new Border { Width = 100, Height = 100 };
			TestServices.WindowHelper.WindowContent = content;
			await TestServices.WindowHelper.WaitForLoaded(content);
		}
		finally
		{
			TestServices.WindowHelper.RestoreOriginalWindowContent();
			TestServices.WindowHelper.UseActualWindowRoot = false;
			FocusManager.LosingFocus -= OnLosingFocus;
			vm.IsAutomationRun = wasAutomation;
		}

		Assert.IsEmpty(focusedTextControls);
	}

	private static FrameworkElement? FindByName(DependencyObject parent, string name)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
		{
			var child = VisualTreeHelper.GetChild(parent, i);
			if (child is FrameworkElement element && element.Name == name)
			{
				return element;
			}

			if (FindByName(child, name) is { } match)
			{
				return match;
			}
		}

		return null;
	}
}
