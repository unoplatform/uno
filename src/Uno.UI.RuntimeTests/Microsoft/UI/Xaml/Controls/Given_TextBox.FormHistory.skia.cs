#nullable enable
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Every TextBox shares one hidden browser input: with autocomplete on, the browser pools what was typed into any
// TextBox as the form history of that one field and offers it in all of them.
public partial class Given_TextBox
{
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[DataRow(false, true, InputScopeNameValue.Default)]
	[DataRow(false, false, InputScopeNameValue.Default)]
	[DataRow(true, true, InputScopeNameValue.Default)]
	[DataRow(false, true, InputScopeNameValue.Search)]
	[DataRow(false, true, InputScopeNameValue.Number)]
	[DataRow(false, true, InputScopeNameValue.TelephoneNumber)]
	[DataRow(false, true, InputScopeNameValue.EmailSmtpAddress)]
	[DataRow(false, true, InputScopeNameValue.Url)]
	public async Task When_Focused_In_Browser_Then_Input_Keeps_No_Form_History(bool acceptsReturn, bool isTextPredictionEnabled, InputScopeNameValue scope)
	{
		var inputScope = new InputScope();
		inputScope.Names.Add(new InputScopeName(scope));
		var SUT = new TextBox { Width = 200, AcceptsReturn = acceptsReturn, IsTextPredictionEnabled = isTextPredictionEnabled, InputScope = inputScope };
		using var _ = SimulateAndroidBrowser(false);
		await UITestHelper.Load(SUT);

		SUT.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("off", await GetHiddenInputAttribute("autocomplete", expectPassword: false));
		Assert.AreEqual("<none>", await GetHiddenInputAttribute("name", expectPassword: false));
		Assert.AreEqual(isTextPredictionEnabled ? "on" : "off", await GetHiddenInputAttribute("autocorrect", expectPassword: false));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Focus_Moves_In_Browser_Then_Input_Keeps_No_Form_History()
	{
		var first = new TextBox { Width = 200 };
		var password = new PasswordBox { Width = 200 };
		var second = new TextBox { Width = 200, IsTextPredictionEnabled = false };
		var panel = new StackPanel { Children = { first, password, second } };
		using var _ = SimulateAndroidBrowser(false);
		await UITestHelper.Load(panel);

		first.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("off", await GetHiddenInputAttribute("autocomplete", expectPassword: false));

		// The password input replaces the text input and keeps its password-manager token.
		password.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("current-password", await GetHiddenInputAttribute("autocomplete", expectPassword: true));

		second.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("off", await GetHiddenInputAttribute("autocomplete", expectPassword: false));

		// Turning prediction on while focused changes autocorrection only.
		second.IsTextPredictionEnabled = true;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("off", await GetHiddenInputAttribute("autocomplete", expectPassword: false));
		Assert.AreEqual("on", await GetHiddenInputAttribute("autocorrect", expectPassword: false));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[DataRow("AutoSuggestBox")]
	[DataRow("NumberBox")]
	[DataRow("ComboBox")]
	[DataRow("RichEditBox")]
	public async Task When_Text_Control_Focused_In_Browser_Then_Input_Keeps_No_Form_History(string control)
	{
		Control SUT = control switch
		{
			"AutoSuggestBox" => new AutoSuggestBox { Width = 200 },
			"NumberBox" => new NumberBox { Width = 200 },
			"ComboBox" => new ComboBox { Width = 200, IsEditable = true, ItemsSource = new[] { "One", "Two" } },
			_ => new RichEditBox { Width = 200 },
		};
		using var _ = SimulateAndroidBrowser(false);
		await UITestHelper.Load(SUT);

		SUT.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("off", await GetHiddenInputAttribute("autocomplete", expectPassword: false));
	}

	// On Android, autocomplete="off" also asks the keyboard for no suggestions, so there it follows
	// IsTextPredictionEnabled and the input's name is what keeps typed text out of the form history.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Focused_On_Android_Browser_Then_Input_Keeps_Keyboard_Suggestions(bool acceptsReturn)
	{
		var first = new TextBox { Width = 200, AcceptsReturn = acceptsReturn };
		var second = new TextBox { Width = 200, AcceptsReturn = acceptsReturn, IsTextPredictionEnabled = false };
		var password = new PasswordBox { Width = 200 };
		await UITestHelper.Load(new StackPanel { Children = { first, second, password } });

		using var _ = SimulateAndroidBrowser();

		first.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("on", await GetHiddenInputAttribute("autocomplete", expectPassword: false));
		Assert.AreEqual("input-1", await GetHiddenInputAttribute("name", expectPassword: false));

		second.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("off", await GetHiddenInputAttribute("autocomplete", expectPassword: false));

		second.IsTextPredictionEnabled = true;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("on", await GetHiddenInputAttribute("autocomplete", expectPassword: false));
		Assert.AreEqual("input-1", await GetHiddenInputAttribute("name", expectPassword: false));

		password.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("current-password", await GetHiddenInputAttribute("autocomplete", expectPassword: true));
		Assert.AreEqual("<none>", await GetHiddenInputAttribute("name", expectPassword: true));
	}

	private static async Task<string?> GetHiddenInputAttribute(string attribute, bool expectPassword)
	{
		string? value = null;
		var type = expectPassword ? "password" : "text";
		await TestServices.WindowHelper.WaitFor(() =>
		{
			value = InvokeBrowserJs(
				$"(function(){{const i = document.getElementById('uno-input'); if (!i || (i.type === 'password') !== {(expectPassword ? "true" : "false")}) return '<missing {type}>'; const v = i.getAttribute('{attribute}'); return v === null ? '<none>' : v;}})()");
			return !value.StartsWith("<missing");
		});
		return value;
	}
}
