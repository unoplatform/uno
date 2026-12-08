#if HAS_UNO
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Input;

[TestClass]
public class Given_FocusManager_Leak
{
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27065")]
	// A secondary window is needed so that nothing focusable is left after the content swap.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaMacOS | RuntimeTestPlatforms.SkiaWayland)]
	public async Task When_Focus_Is_Cleared_Then_Focused_Element_Is_Collectable()
	{
		var window = new Window();
		try
		{
			var activated = false;
			window.Activated += (s, e) => activated = true;
			window.Content = new Grid();
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);

			var (textBoxRef, pageRef) = await ShowAndFocus(window);

			var content = new TextBlock { Text = "Nothing focusable here" };
			window.Content = content;
			await TestServices.WindowHelper.WaitForLoaded(content);
			await TestServices.WindowHelper.WaitFor(() => FocusManager.GetFocusedElement(content.XamlRoot) is null);

			Assert.IsTrue(await TestHelper.TryWaitUntilCollected(textBoxRef), "The previously focused TextBox should be collected once focus is cleared.");
			Assert.IsTrue(await TestHelper.TryWaitUntilCollected(pageRef), "The page referenced by the previously focused TextBox should be collected.");
		}
		finally
		{
			window.Close();
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task<(WeakReference TextBox, WeakReference Page)> ShowAndFocus(Window window)
	{
		var page = new LeakPage();
		window.Content = page;
		await TestServices.WindowHelper.WaitForLoaded(page.Input);

		page.Input.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitFor(() => FocusManager.GetFocusedElement(page.XamlRoot) == page.Input);

		return (new WeakReference(page.Input), new WeakReference(page));
	}

	private sealed partial class LeakPage : Page
	{
		public LeakPage()
		{
			Input = new TextBox();
			Input.TextChanged += OnTextChanged;
			Content = new StackPanel { Children = { Input } };
		}

		public TextBox Input { get; }

		private void OnTextChanged(object sender, TextChangedEventArgs e) { }
	}
}
#endif
