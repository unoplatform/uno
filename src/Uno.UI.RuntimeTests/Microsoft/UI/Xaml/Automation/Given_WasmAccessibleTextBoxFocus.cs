#if HAS_UNO
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.Xaml.Controls;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;

/// <summary>
/// Mirroring XAML focus into the semantic DOM must not feed back into XAML focus.
/// </summary>
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
public class Given_WasmAccessibleTextBoxFocus
{
	[TestCleanup]
	public void Cleanup()
	{
		DisableAccessibility();
		TestServices.WindowHelper.WindowContent = null;
	}

	[TestMethod]
	[DataRow(FocusState.Programmatic)]
	[DataRow(FocusState.Keyboard)]
	[DataRow(FocusState.Pointer)]
	public async Task When_TextBox_Focused_Then_Focus_Does_Not_Bounce(FocusState focusState)
	{
		var (textBox, log) = await LoadAsync(new TextBox { Text = "hello" });

		WatchSharedInput();
		textBox.Focus(focusState);
		await SettleAsync();

		Assert.IsFalse(StopWatchingSharedInput(), $"The TextBox should edit through its semantic input, not the shared hidden input {DescribeWindowFocus()}.");
		CollectionAssert.AreEqual(new[] { "GotFocus" }, log, string.Join(", ", log));
		if (focusState != FocusState.Programmatic)
		{
			// The bounce re-applies focus from the semantic node as Keyboard.
			Assert.AreEqual(focusState, textBox.FocusState);
		}
		Assert.AreEqual(GetSemanticElementId(textBox), InvokeBrowserJs("(function(){return document.activeElement ? document.activeElement.id : '';})()"), "The semantic input should own DOM focus.");
	}

	[TestMethod]
	public async Task When_PasswordBox_Focused_Then_Focus_Does_Not_Bounce()
	{
		var (passwordBox, log) = await LoadAsync(new PasswordBox { Password = "secret" });

		WatchSharedInput();
		passwordBox.Focus(FocusState.Programmatic);
		await SettleAsync();

		Assert.IsFalse(StopWatchingSharedInput(), $"The PasswordBox should edit through its semantic input, not the shared hidden input {DescribeWindowFocus()}.");
		CollectionAssert.AreEqual(new[] { "GotFocus" }, log, string.Join(", ", log));
	}

	[TestMethod]
	public async Task When_TextBox_Focused_Then_Semantic_Input_Gets_Keyboard_Options()
	{
		var textBox = new TextBox { InputScope = CreateInputScope(InputScopeNameValue.Number) };
		TextBoxExtensions.SetInputReturnType(textBox, InputReturnType.Search);
		await LoadAsync(textBox);

		textBox.Focus(FocusState.Keyboard);
		await SettleAsync();

		Assert.AreEqual("numeric", GetSemanticAttribute(textBox, "inputmode"), "The semantic input is the one the soft keyboard opens for.");
		Assert.AreEqual("search", GetSemanticAttribute(textBox, "enterkeyhint"));

		// Like the shared input, the focused semantic input follows option changes.
		textBox.InputScope = CreateInputScope(InputScopeNameValue.EmailSmtpAddress);
		await SettleAsync();

		Assert.AreEqual("email", GetSemanticAttribute(textBox, "inputmode"));
	}

	[TestMethod]
	public async Task When_Options_Change_Before_Entry_Starts_Then_Previous_TextBox_Keeps_Its_Own()
	{
		var first = new TextBox { InputScope = CreateInputScope(InputScopeNameValue.Number) };
		var second = new TextBox();
		await LoadAsync(second, new StackPanel { Children = { first, second } });

		first.Focus(FocusState.Keyboard);
		await SettleAsync();
		Assert.AreEqual("numeric", GetSemanticAttribute(first, "inputmode"));

		// FocusState changes before the text entry moves to the second TextBox.
		second.RegisterPropertyChangedCallback(UIElement.FocusStateProperty, (_, _) => second.InputScope = CreateInputScope(InputScopeNameValue.EmailSmtpAddress));
		second.Focus(FocusState.Keyboard);
		await SettleAsync();

		Assert.AreEqual("email", GetSemanticAttribute(second, "inputmode"));
		Assert.AreEqual("numeric", GetSemanticAttribute(first, "inputmode"), "The TextBox that lost focus should keep its own keyboard layout.");
	}

	[TestMethod]
	public async Task When_Semantic_Node_Is_Not_A_Text_Input_Then_TextBox_Edits_Through_Shared_Input()
	{
		var (textBox, log) = await LoadAsync<TextBox>(new CustomPeerTextBox { Text = "hello" });
		Assert.AreEqual("div", GetSemanticElementTagName(textBox), "The custom peer should give the TextBox a generic semantic node.");

		textBox.Focus(FocusState.Keyboard);
		await SettleAsync();

		Assert.AreEqual("uno-input", GetActiveElementId(), "Typing needs an editable element to go to.");
		CollectionAssert.AreEqual(new[] { "GotFocus" }, log, string.Join(", ", log));
	}

	[TestMethod]
	public async Task When_Semantic_Input_Focused_By_Browser_Then_TextBox_Gets_Focus_Once()
	{
		var (textBox, log) = await LoadAsync(new TextBox { Text = "hello" });

		// What a screen reader (or Tab in the semantic DOM) does: focus the semantic node itself.
		var raised = MoveDomFocus(GetSemanticElementId(textBox), "focus");
		await SettleAsync();

		CollectionAssert.AreEqual(new[] { "GotFocus" }, log, $"{string.Join(", ", log)} (browser raised focus: {raised})");
		Assert.AreEqual(FocusState.Keyboard, textBox.FocusState);
	}

	[TestMethod]
	public async Task When_Focused_Radio_Gets_Browser_Focus_Then_Roving_Tab_Stop_Follows()
	{
		var first = new RadioButton { Content = "First", GroupName = "roving" };
		var second = new RadioButton { Content = "Second", GroupName = "roving" };
		var (_, log) = await LoadAsync(second, new StackPanel { Children = { first, second } });

		second.Focus(FocusState.Keyboard);
		await SettleAsync();

		// DOM focus leaves the radio while XAML focus stays (e.g. a screen reader's virtual cursor), the tab stop goes
		// stale, then the browser lands on the focused radio again. Focusing the already-active element raises nothing.
		var firstId = GetSemanticElementId(first);
		var secondId = GetSemanticElementId(second);
		var blurRaised = MoveDomFocus(secondId, "blur");
		InvokeBrowserJs($"(function(){{document.getElementById('{firstId}').tabIndex = 0; document.getElementById('{secondId}').tabIndex = -1; return 'ok';}})()");
		var focusRaised = MoveDomFocus(secondId, "focus");
		await SettleAsync();

		var raised = $"(browser raised blur: {blurRaised}, focus: {focusRaised})";
		CollectionAssert.AreEqual(new[] { "GotFocus" }, log, $"{string.Join(", ", log)} {raised}");
		Assert.AreEqual("0", InvokeBrowserJs($"(function(){{return String(document.getElementById('{secondId}').tabIndex);}})()"), $"The focused radio should be the tab stop {raised}.");
		Assert.AreEqual("-1", InvokeBrowserJs($"(function(){{return String(document.getElementById('{firstId}').tabIndex);}})()"), "The other radio should leave the tab order.");
	}

	[TestMethod]
	public async Task When_Element_Without_Semantic_Node_Focused_Then_Ancestor_Focus_Echo_Keeps_Focus()
	{
		// The inner button has no semantic node of its own, so its focus is mirrored onto the outer button's.
		var inner = new Button { Content = "Inner" };
		AutomationProperties.SetAccessibilityView(inner, AccessibilityView.Raw);
		var outer = new Button { Content = new StackPanel { Children = { new TextBlock { Text = "Outer" }, inner } } };
		var (_, log) = await LoadAsync(inner, new StackPanel { Children = { outer } }, semanticElement: outer);

		inner.Focus(FocusState.Keyboard);
		await SettleAsync();
		Assert.IsFalse(SemanticElementExists(inner), "The inner button should have no semantic node of its own.");
		Assert.AreEqual(GetSemanticElementId(outer), InvokeBrowserJs("(function(){return document.activeElement ? document.activeElement.id : '';})()"), "Focus should be mirrored onto the outer button's semantic node.");

		// The browser reports that mirrored focus late, e.g. once the window regains OS focus.
		var raised = MoveDomFocus(GetSemanticElementId(outer), "focus");
		await SettleAsync();

		CollectionAssert.AreEqual(new[] { "GotFocus" }, log, $"{string.Join(", ", log)} (browser raised focus: {raised})");
		Assert.AreSame(inner, FocusManager.GetFocusedElement(inner.XamlRoot), "The echo should not move focus onto the outer button.");
	}

	[TestMethod]
	public async Task When_Dialog_Starting_With_TextBox_Closes_Then_Focus_Returns()
	{
		var (textBox, _) = await LoadAsync(new TextBox { Text = "hello" });
		RaiseFocusEventsWithoutWindowFocus();
		var dialog = new ContentDialog { XamlRoot = textBox.XamlRoot, Content = new TextBox { Text = "in dialog" }, CloseButtonText = "Close" };

		try
		{
			textBox.Focus(FocusState.Pointer);
			await SettleAsync();

			_ = dialog.ShowAsync();
			await SettleAsync();
			Assert.AreNotSame(textBox, FocusManager.GetFocusedElement(textBox.XamlRoot), "The dialog should have taken focus.");

			dialog.Hide();
			await SettleAsync();

			Assert.AreSame(textBox, FocusManager.GetFocusedElement(textBox.XamlRoot));
		}
		finally
		{
			dialog.Hide();
			InvokeBrowserJs("(function(){if (window.__unoTestFocus) { HTMLElement.prototype.focus = window.__unoTestFocus; delete window.__unoTestFocus; } return 'ok';})()");
		}
	}

	private partial class CustomPeerTextBox : TextBox
	{
		protected override AutomationPeer OnCreateAutomationPeer() => new CustomPeer(this);

		private partial class CustomPeer(TextBox owner) : TextBoxAutomationPeer(owner)
		{
			protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
		}
	}

	private static InputScope CreateInputScope(InputScopeNameValue nameValue)
	{
		var scope = new InputScope();
		scope.Names.Add(new InputScopeName(nameValue));
		return scope;
	}

	private static Task<(T Control, List<string> Log)> LoadAsync<T>(T control) where T : Control
		=> LoadAsync(control, null);

	private static async Task<(T Control, List<string> Log)> LoadAsync<T>(T control, Panel container, UIElement semanticElement = null) where T : Control
	{
		var other = new Button { Content = "Other" };
		await UITestHelper.Load(container is null ? new StackPanel { Children = { other, control } } : new StackPanel { Children = { other, container } });

		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => SemanticElementExists(semanticElement ?? control), message: "The semantic node should be created once accessibility is enabled.");

		other.Focus(FocusState.Programmatic);
		await SettleAsync();

		var log = new List<string>();
		control.GotFocus += (_, _) => log.Add("GotFocus");
		control.LostFocus += (_, _) => log.Add("LostFocus");
		return (control, log);
	}

	/// <summary>
	/// Calls focus() or blur() on a semantic element and returns whether the browser raised the matching event.
	/// </summary>
	/// <remarks>
	/// Chrome holds focus and blur events back while its window lacks OS focus, as on the CI agents, so the event is
	/// raised by hand when the browser didn't.
	/// </remarks>
	private static bool MoveDomFocus(string id, string method)
		=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{id}'); let raised = false; const mark = () => raised = true; e.addEventListener('{method}', mark); e.{method}(); e.removeEventListener('{method}', mark); if (!raised) {{ e.dispatchEvent(new FocusEvent('{method}')); }} return String(raised);}})()") == "true";

	/// <summary>
	/// Starts recording whether the shared hidden input (#uno-input) gets attached.
	/// </summary>
	/// <remarks>
	/// The bounce starts with the text control focusing that input before the semantic sync blurs it. Unlike the
	/// focus and blur events that complete the bounce, attaching it doesn't depend on the window having OS focus,
	/// so this catches the bounce on the CI agents too.
	/// </remarks>
	private static void WatchSharedInput()
		=> InvokeBrowserJs("(function(){const s = { attached: document.getElementById('uno-input') !== null }; const scan = rs => { for (const r of rs) { for (const n of r.addedNodes) { if (n.id === 'uno-input') { s.attached = true; } } } }; s.observer = new MutationObserver(scan); s.observer.observe(document.body, { childList: true }); s.scan = scan; window.__unoTestSharedInput = s; return 'ok';})()");

	/// <summary>
	/// Stops recording and returns whether the shared hidden input was attached at any point since <see cref="WatchSharedInput"/>.
	/// </summary>
	private static bool StopWatchingSharedInput()
		=> InvokeBrowserJs("(function(){const s = window.__unoTestSharedInput; delete window.__unoTestSharedInput; s.scan(s.observer.takeRecords()); s.observer.disconnect(); return String(s.attached || document.getElementById('uno-input') !== null);})()") == "true";

	/// <summary>
	/// Raises focus events as a focused window would. Chrome holds them back while its window lacks OS focus, as on the CI agents.
	/// </summary>
	private static void RaiseFocusEventsWithoutWindowFocus()
		=> InvokeBrowserJs("(function(){const focus = window.__unoTestFocus = HTMLElement.prototype.focus; HTMLElement.prototype.focus = function(options) { const before = document.activeElement; let raised = false; const mark = () => raised = true; this.addEventListener('focus', mark); focus.call(this, options); this.removeEventListener('focus', mark); if (!raised && before !== this && document.activeElement === this) { this.dispatchEvent(new FocusEvent('focus')); } }; return 'ok';})()");

	private static string DescribeWindowFocus()
		=> $"(window has focus: {InvokeBrowserJs("(function(){return String(document.hasFocus());})()")})";

	private static async Task SettleAsync()
	{
		await UITestHelper.WaitForIdle();
		// The bounce this guards against comes back through browser focus events and then the dispatcher, a few
		// frames later; there is no event to wait on for "nothing else happened".
		await Task.Delay(300);
		await UITestHelper.WaitForIdle();
	}
}
#endif
