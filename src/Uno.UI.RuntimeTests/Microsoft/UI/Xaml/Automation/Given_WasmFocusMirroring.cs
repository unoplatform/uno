#if HAS_UNO
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation
{
	/// <summary>
	/// Mirroring a XAML focus change to the semantic DOM moves browser focus, and the browser raises its focus
	/// event synchronously. That echo must not come back as a new focus change: it used to re-focus the element
	/// with FocusState.Keyboard, which drew keyboard focus visuals (and keyboard tooltips) after pointer input.
	/// </summary>
	[TestClass]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
	public class Given_WasmFocusMirroring
	{
		[TestInitialize]
		public async Task EnableAccessibility() => await EnsureAccessibilityEnabledAsync();

		[TestCleanup]
		public void DisableAccessibilityAfterTest()
		{
			TestServices.WindowHelper.WindowContent = null;
			DisableAccessibility();
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Focused_By_Pointer_Then_FocusState_Stays_Pointer()
		{
			var first = new Button { Content = "First" };
			var second = new Button { Content = "Second" };
			await UITestHelper.Load(new StackPanel { Children = { first, second } });

			Assert.IsTrue(first.Focus(FocusState.Pointer), "The button must accept the focus.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(FocusState.Pointer, first.FocusState, "Mirroring the focus to the semantic DOM must not turn it into keyboard focus.");

			Assert.IsTrue(second.Focus(FocusState.Programmatic), "The button must accept the focus.");
			await UITestHelper.WaitForIdle();

			Assert.AreNotEqual(FocusState.Keyboard, second.FocusState, "Programmatic focus after pointer input must not become keyboard focus.");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Focused_By_Keyboard_Then_FocusState_Stays_Keyboard()
		{
			var button = new Button { Content = "Button" };
			await UITestHelper.Load(button);

			Assert.IsTrue(button.Focus(FocusState.Keyboard), "The button must accept the focus.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(FocusState.Keyboard, button.FocusState);
		}
	}
}
#endif
