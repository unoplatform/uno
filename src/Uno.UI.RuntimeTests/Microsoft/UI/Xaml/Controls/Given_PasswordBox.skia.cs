using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Uno.Extensions;
using Uno.UI.Xaml.Core;
using Private.Infrastructure;
using Uno.UI.DevTools.Input;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_PasswordBox
{
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25073")]
	public async Task When_Focused_In_Browser_Then_Input_Has_Valid_Autocomplete()
	{
		var SUT = new PasswordBox { Width = 200 };
		await UITestHelper.Load(SUT);

		SUT.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		// The autocomplete IDL attribute only exposes valid autofill tokens and is empty for anything else.
		string autocomplete = null;
		await TestServices.WindowHelper.WaitFor(() =>
		{
			autocomplete = global::Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper.InvokeBrowserJs(
				"(function(){const input = document.getElementById('uno-input'); return input && input.type === 'password' ? input.autocomplete : 'missing';})()");
			return autocomplete != "missing";
		});

		Assert.AreEqual("current-password", autocomplete);
	}

	[TestMethod]
	public async Task When_Display_Text_Changes_Selection_Survives()
	{
		var SUT = new PasswordBox { Password = "0123456789", Width = 200 };
		await UITestHelper.Load(SUT);

		SUT.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		SUT.Core.Select(2, 5);
		await TestServices.WindowHelper.WaitForIdle();

		var displayBlock = SUT.Core.TextBoxView.DisplayBlock;
		var expected = new TextBlock.Range(2, 7);
		Assert.AreEqual(expected, displayBlock.Selection, "the engine must push its selection onto the display block");

		// Rewriting the mask must not clear the selection. The display block resets its own selection on a
		// text change only when no engine owns it — so this fails if it cannot see the PasswordBox's engine.
		SUT.PasswordChar = "#";
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, displayBlock.Selection, "a display-text update must not clear the engine's selection");
	}

	// Like TextBox, a PasswordBox acts on a touch hold when the hold starts (taking the focus, which touch otherwise defers to
	// the release), and the delayed ContextRequested of the same hold (the text viewport is pannable) doesn't open a flyout.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22229")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop | RuntimeTestPlatforms.Android)] // Android convention: run on Desktop (dev) + real Android only
	public async Task When_Touch_Hold_Focuses_At_Hold_Start_Android()
	{
		var other = new Button { Content = "Other" };
		var SUT = new PasswordBox
		{
			Width = 300,
			Password = "secret words",
			TouchSelectionConvention = TextBoxCore.TouchTextSelectionConvention.Android
		};

		await UITestHelper.Load(new StackPanel { Children = { other, SUT } });
		other.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(FocusState.Unfocused, SUT.FocusState, "premise: the password box starts unfocused");

		var processor = VisualTree.GetContentRootForElement(SUT)?.InputManager?.ContextMenuProcessor
			?? throw new InvalidOperationException("ContextMenuProcessor should be available for this test.");
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = injector.GetFinger();

		try
		{
			finger.Press(SUT.GetAbsoluteBoundsRect().GetCenter());
			await TestServices.WindowHelper.WaitFor(() => SUT.FocusState != FocusState.Unfocused, timeoutMS: 5000, message: "the hold should focus the password box before the release");

			var delayedRequest = processor.GetContextMenuTimer() ?? throw new InvalidOperationException("the hold on the pannable text viewport should delay its ContextRequested");
			await TestServices.WindowHelper.WaitFor(() => !delayedRequest.IsEnabled, timeoutMS: 5000, message: "the delayed ContextRequested of the hold should be raised while still holding");
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(SUT.ContextFlyout?.IsOpen ?? false, "the delayed request must not open the context flyout");

			finger.Release();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreNotEqual(FocusState.Unfocused, SUT.FocusState, "the password box must stay focused after the release");
		}
		finally
		{
			VisualTreeHelper.CloseAllPopups(TestServices.WindowHelper.XamlRoot);
		}
	}

	// Starting focused from the keyboard, the touch release's pointer focus must not reset the caret mode the hold set:
	// the hold takes pointer focus when it starts. No selection flyout: with one open, the release doesn't reach the box.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22229")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop | RuntimeTestPlatforms.Android)] // Android convention: run on Desktop (dev) + real Android only
	public async Task When_Touch_Hold_Keyboard_Focused_Keeps_Handles_Android()
	{
		var SUT = new PasswordBox
		{
			Width = 300,
			Password = "secret words",
			SelectionFlyout = null,
			TouchSelectionConvention = TextBoxCore.TouchTextSelectionConvention.Android
		};

		await UITestHelper.Load(SUT);
		SUT.Focus(FocusState.Keyboard);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(FocusState.Keyboard, SUT.FocusState, "premise: the password box starts focused from the keyboard");

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = injector.GetFinger();

		try
		{
			finger.Press(SUT.GetAbsoluteBoundsRect().GetCenter());
			await TestServices.WindowHelper.WaitFor(() => SUT.Core.CaretMode == TextBoxCore.CaretDisplayMode.CaretWithThumbsBothEndsShowing, timeoutMS: 5000, message: "the hold should select with both handles");

			finger.Release();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(TextBoxCore.CaretDisplayMode.CaretWithThumbsBothEndsShowing, SUT.Core.CaretMode, "the release must keep the selection handles");
		}
		finally
		{
			VisualTreeHelper.CloseAllPopups(TestServices.WindowHelper.XamlRoot);
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "Username focused first")]
	[DataRow(true, DisplayName = "Password focused first")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.IOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26610")]
	public async Task When_Login_Form_Then_AutoFill_Fills_Both_Inputs(bool passwordFirst)
	{
		var username = new TextBox { InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.EmailSmtpAddress) } } };
		var password = new PasswordBox();
		await UITestHelper.Load(new StackPanel { Children = { username, password } });

		try
		{
			(passwordFirst ? (Control)password : username).Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();
			(passwordFirst ? (Control)username : password).Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();

			// iOS AutoFill fills a login by making each of its native inputs the first responder in turn.
			var usernameView = NativeTextInputHelper.GetNativeView(username);
			var passwordView = NativeTextInputHelper.GetNativeView(password);
			Assert.IsTrue(NativeTextInputHelper.IsInHierarchy(usernameView), "the username must keep its native input");
			Assert.IsTrue(NativeTextInputHelper.IsInHierarchy(passwordView), "the password must keep its native input");
			Assert.AreEqual("username", NativeTextInputHelper.GetMember(usernameView!, "TextContentType")?.ToString());

			// iOS only finds a field that was never the first responder when it is on screen.
			var parked = passwordFirst ? (Control)password : username;
			var bounds = parked.TransformToVisual(null).TransformBounds(new(0, 0, parked.ActualWidth, parked.ActualHeight));
			var (x, y) = NativeTextInputHelper.GetFrameOrigin(passwordFirst ? passwordView! : usernameView!);
			Assert.AreEqual(bounds.X, x, 1, "the native input that isn't focused must sit at its input");
			Assert.AreEqual(bounds.Y, y, 1, "the native input that isn't focused must sit at its input");

			// Only simulates the hops of AutoFill from one field to the other: the real fill needs a saved login (manual sample).
			NativeTextInputHelper.Invoke(usernameView!, "BecomeFirstResponder");
			NativeTextInputHelper.SetMember(usernameView!, "Text", "test@example.com");
			NativeTextInputHelper.Invoke(passwordView!, "BecomeFirstResponder");
			NativeTextInputHelper.SetMember(passwordView!, "Text", "Test1234!");
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual("test@example.com", username.Text);
			Assert.AreEqual("Test1234!", password.Password);
			Assert.AreNotEqual(FocusState.Unfocused, password.FocusState, "the focus must follow the native first responder");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.IOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26610")]
	public async Task When_Login_Form_Has_Other_Controls_Between_Then_Inputs_Pair()
	{
		var username = new TextBox();
		var password = new PasswordBox();
		var form = new StackPanel
		{
			Children =
			{
				username,
				new HyperlinkButton { Content = "Forgot your e-mail?" },
				new CheckBox { Content = "Remember me" },
				password,
			},
		};
		await UITestHelper.Load(form);

		try
		{
			password.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();

			var usernameView = NativeTextInputHelper.GetNativeView(username);
			Assert.IsTrue(NativeTextInputHelper.IsInHierarchy(usernameView), "the username must be paired with the password below it");
			Assert.AreEqual("username", NativeTextInputHelper.GetMember(usernameView!, "TextContentType")?.ToString());
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.IOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26610")]
	public async Task When_Login_Form_Collapsed_Then_Native_Inputs_Go_Away()
	{
		var username = new TextBox();
		var password = new PasswordBox();
		var other = new TextBox();
		var form = new StackPanel { Children = { username, password } };
		await UITestHelper.Load(new StackPanel { Children = { form, other } });

		try
		{
			password.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();
			var usernameView = NativeTextInputHelper.GetNativeView(username);
			var passwordView = NativeTextInputHelper.GetNativeView(password);
			other.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsTrue(NativeTextInputHelper.IsInHierarchy(usernameView), "pre-condition: the login form keeps its native inputs");
			Assert.IsTrue(NativeTextInputHelper.IsInHierarchy(passwordView), "pre-condition: the login form keeps its native inputs");

			form.Visibility = Visibility.Collapsed;
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsFalse(NativeTextInputHelper.IsInHierarchy(usernameView), "the native inputs must go away with the collapsed login form");
			Assert.IsFalse(NativeTextInputHelper.IsInHierarchy(passwordView));
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.IOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26610")]
	public async Task When_Login_Form_Changes_Then_Native_Inputs_Follow()
	{
		var username = new TextBox();
		var password = new PasswordBox();
		var other = new TextBox();
		var form = new StackPanel { Children = { username, password } };
		await UITestHelper.Load(new StackPanel { Children = { form, other } });

		try
		{
			await FocusAsync(username);
			await FocusAsync(password);
			var usernameView = NativeTextInputHelper.GetNativeView(username);

			await FocusAsync(other);
			var otherView = NativeTextInputHelper.GetNativeView(other);
			Assert.IsTrue(NativeTextInputHelper.IsInHierarchy(otherView));
			await FocusAsync(password);

			Assert.IsFalse(NativeTextInputHelper.IsInHierarchy(otherView), "an input outside the login form must not keep its native input");
			Assert.AreSame(usernameView, NativeTextInputHelper.GetNativeView(username), "the username must keep the native input iOS may already track");
			Assert.IsTrue(NativeTextInputHelper.IsInHierarchy(usernameView));

			// Reapplying the template replaces the TextBoxView of the input, and its native input.
			var template = username.Template;
			username.Template = null;
			username.Template = template;
			await TestServices.WindowHelper.WaitForIdle();
			await FocusAsync(username);
			await FocusAsync(password);

			var reappliedUsernameView = NativeTextInputHelper.GetNativeView(username);
			Assert.AreNotSame(usernameView, reappliedUsernameView, "pre-condition: the template was reapplied");
			Assert.IsFalse(NativeTextInputHelper.IsInHierarchy(usernameView), "the native input of the former template must go away");
			Assert.IsTrue(NativeTextInputHelper.IsInHierarchy(reappliedUsernameView), "the username must be paired again");

			var passwordView = NativeTextInputHelper.GetNativeView(password);
			await FocusAsync(other);
			form.Children.Remove(username);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsFalse(NativeTextInputHelper.IsInHierarchy(reappliedUsernameView), "the native inputs must go away with the login form");
			Assert.IsFalse(NativeTextInputHelper.IsInHierarchy(passwordView));
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}

		static async Task FocusAsync(Control input)
		{
			input.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitForIdle();
		}
	}
}
