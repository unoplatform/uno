using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

#if HAS_UNO
using Uno.UI.Runtime;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation
{
	/// <summary>
	/// Runtime tests for generic ARIA attribute mapping that is not specific to a single
	/// control type. Covers the AutomationId-versus-accessible-name separation: an
	/// AutomationId is a stable test/automation identifier, not an accessible name, so it
	/// must never leak into the resolved label (and therefore never into aria-label).
	/// </summary>
	[TestClass]
	[PlatformSensitive]
	public class Given_AccessibleAria
	{
#if HAS_UNO
		[TestCleanup]
		public void DisableAccessibilityAfterTest() => DisableAccessibility();
#endif

#if HAS_UNO
		/// <summary>
		/// T019/T020: A control with AutomationProperties.AutomationId set but no Name must NOT
		/// expose the AutomationId as its accessible name. aria-label is sourced only from the
		/// resolved name; the AutomationId travels separately (xamlautomationid). This asserts the
		/// AriaMapper side of that seam on Skia Desktop: ResolveLabel / GetAriaAttributes().Label
		/// must not equal the AutomationId.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_AutomationId_Without_Name_Then_AriaLabel_Is_Not_AutomationId()
		{
			const string automationId = "submit-button-automation-id";

			// A Button with a UIElement Content (no string Content, no Name) so the only candidate
			// that could wrongly become the label is the AutomationId itself. ResolveLabel returns
			// null for UIElement Content (see switch in AriaMapper.ResolveLabel), so the Border
			// child cannot become the label. Button always has an automation peer; the Border
			// gives the control a measurable footprint.
			var control = new Button { Content = new Border { Width = 100, Height = 30 } };
			AutomationProperties.SetAutomationId(control, automationId);

			await UITestHelper.Load(control);

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(control);
			Assert.IsNotNull(peer, "Control should have an automation peer");

			var resolvedLabel = AriaMapper.ResolveLabel(peer);
			Assert.AreNotEqual(automationId, resolvedLabel, "ResolveLabel must not return the AutomationId as the accessible name");

			var attributes = AriaMapper.GetAriaAttributes(peer);
			Assert.AreNotEqual(automationId, attributes.Label, "aria-label must not be sourced from the AutomationId");
		}

		/// <summary>
		/// T019/T020: When both an AutomationId and a Name are present, the resolved label must be
		/// the Name (which maps to aria-label), never the AutomationId. Guards against a regression
		/// where the AutomationId would shadow or override the genuine accessible name.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_AutomationId_And_Name_Then_AriaLabel_Is_Name()
		{
			const string automationId = "save-button-automation-id";
			const string name = "Save document";

			var control = new ContentControl { Width = 100, Height = 30 };
			AutomationProperties.SetAutomationId(control, automationId);
			AutomationProperties.SetName(control, name);

			await UITestHelper.Load(control);

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(control);
			Assert.IsNotNull(peer, "Control should have an automation peer");

			var attributes = AriaMapper.GetAriaAttributes(peer);
			Assert.AreEqual(name, attributes.Label, "aria-label must be the resolved Name");
			Assert.AreNotEqual(automationId, attributes.Label, "aria-label must not be the AutomationId even when a Name is also set");
		}

		/// <summary>
		/// Regression (FR-015): a TextBlock kept for an explicit LiveSetting/AutomationId must NOT be
		/// classified as a bare Text element (which emits only textContent and drops aria-live/xamlautomationid).
		/// It must map to Generic so the generic path re-emits those attributes. Guards the FR-015 over-capture
		/// regression where every kept TextBlock was routed to the Text element.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_LiveRegion_TextBlock_Then_SemanticType_Is_Generic()
		{
			var textBlock = new TextBlock { Text = "Ready" };
			AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Polite);
			AutomationProperties.SetAutomationId(textBlock, "ButtonsStatus");

			await UITestHelper.Load(textBlock);

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(textBlock);
			Assert.IsNotNull(peer, "TextBlock should have an automation peer");

			Assert.AreEqual(
				SemanticElementType.Generic,
				AriaMapper.GetSemanticElementType(peer, textBlock),
				"A TextBlock with an explicit LiveSetting/AutomationId must take the generic path so aria-live and xamlautomationid are still emitted, not the bare Text path.");
		}

		/// <summary>
		/// FR-015 preserved: a plain body TextBlock with no explicit automation properties must still be
		/// classified as a Text element (emitted as a bare &lt;p&gt; carrying only its text). Guards against the
		/// regression fix over-triggering and turning ordinary body text into generic nodes.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Plain_TextBlock_Then_SemanticType_Is_Text()
		{
			var textBlock = new TextBlock { Text = "Some body paragraph." };

			await UITestHelper.Load(textBlock);

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(textBlock);
			Assert.IsNotNull(peer, "TextBlock should have an automation peer");

			Assert.AreEqual(
				SemanticElementType.Text,
				AriaMapper.GetSemanticElementType(peer, textBlock),
				"A plain body TextBlock (no Name/Landmark/LiveSetting/AutomationId) must remain a bare Text element.");
		}

		/// <summary>
		/// T028 (FR-025): aria-roledescription is sourced from the peer's LocalizedControlType for a
		/// named non-landmark control. Previously only a Custom landmark's LocalizedLandmarkType produced
		/// a roledescription; LocalizedControlType was silently dropped. Asserts the AriaMapper side.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Named_Control_Then_RoleDescription_From_LocalizedControlType()
		{
			const string localizedControlType = "custom widget";

			var control = new ContentControl { Content = "Widget" };
			AutomationProperties.SetName(control, "Widget");
			AutomationProperties.SetLocalizedControlType(control, localizedControlType);

			await UITestHelper.Load(control);

			var peer = control.GetOrCreateAutomationPeer();
			Assert.IsNotNull(peer, "Control should have an automation peer");

			var attributes = AriaMapper.GetAriaAttributes(peer);
			Assert.AreEqual(localizedControlType, attributes.RoleDescription,
				"A named control must source aria-roledescription from its LocalizedControlType (FR-025).");
		}

		/// <summary>
		/// T028 (FR-025/FR-014): aria-roledescription MUST NOT be emitted on an element with no accessible
		/// name (it is not a name substitute). An unnamed control yields no RoleDescription even when its
		/// LocalizedControlType is non-empty.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Unnamed_Control_Then_No_RoleDescription()
		{
			// A Button with a UIElement Content but NO name → no accessible name.
			// ResolveLabel returns null for UIElement Content, so the Border child cannot become
			// the label. Button always has an automation peer; the Border gives the control a
			// measurable footprint.
			var control = new Button { Content = new Border { Width = 100, Height = 30 } };
			AutomationProperties.SetLocalizedControlType(control, "custom widget");

			await UITestHelper.Load(control);

			var peer = control.GetOrCreateAutomationPeer();
			Assert.IsNotNull(peer, "Control should have an automation peer");

			var attributes = AriaMapper.GetAriaAttributes(peer);
			Assert.IsTrue(string.IsNullOrEmpty(attributes.Label), "Test control must be unnamed for this assertion.");
			Assert.IsTrue(string.IsNullOrEmpty(attributes.RoleDescription),
				"An unnamed element must NOT receive aria-roledescription (FR-014 — not a name substitute).");
		}

		/// <summary>
		/// T031 (FR-028): AccessKey maps to AriaAttributes.AccessKey (→ HTML accesskey) and must NOT be
		/// folded into KeyShortcuts (aria-keyshortcuts). AcceleratorKey alone drives KeyShortcuts.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_AccessKey_And_AcceleratorKey_Then_Separated()
		{
			var button = new Button { Content = "Save" };
			AutomationProperties.SetAcceleratorKey(button, "Ctrl+S");
			AutomationProperties.SetAccessKey(button, "S");

			await UITestHelper.Load(button);

			var peer = button.GetOrCreateAutomationPeer();
			Assert.IsNotNull(peer, "Button should have an automation peer");

			var attributes = AriaMapper.GetAriaAttributes(peer);
			Assert.AreEqual("Ctrl+S", attributes.KeyShortcuts, "aria-keyshortcuts must come from AcceleratorKey only.");
			Assert.AreEqual("S", attributes.AccessKey, "AccessKey must map to the HTML accesskey value, not aria-keyshortcuts.");
			Assert.IsFalse((attributes.KeyShortcuts ?? string.Empty).Contains("S", StringComparison.Ordinal) &&
				(attributes.KeyShortcuts ?? string.Empty).Contains(" "),
				"AccessKey must not be concatenated into aria-keyshortcuts.");
		}
#endif

#if __SKIA__
		/// <summary>
		/// T019/T020 (WASM seam, handed off): On the WASM DOM path, a control with an AutomationId
		/// must surface it as the <c>xamlautomationid</c> attribute on its semantic element — NOT as
		/// aria-label. Validates the DOM side of the AutomationId/name split end to end in the
		/// browser. Depends on the WASM runtime addSemanticElement seam (separate xamlAutomationId
		/// arg); will pass once that seam lands.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_AutomationId_On_Wasm_Then_XamlAutomationId_Attribute_Is_Set()
		{
			const string automationId = "wasm-button-automation-id";

			var button = new Button { Content = "Click me" };
			AutomationProperties.SetAutomationId(button, automationId);

			await UITestHelper.Load(button);
			button.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(button), timeoutMS: 5000, message: "Timed out waiting for the semantic element to be created.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(automationId, GetSemanticAttribute(button, "xamlautomationid"), "Semantic element should expose the AutomationId as the xamlautomationid attribute.");

			var ariaLabel = GetSemanticAttribute(button, "aria-label");
			Assert.AreNotEqual(automationId, ariaLabel, "aria-label must not be sourced from the AutomationId on the DOM path.");
		}

		/// <summary>
		/// FR-030 hygiene (WASM DOM seam): a control with NO accessible name (no Name, no Content,
		/// no LabeledBy) must have NO aria-label attribute at all — not an empty aria-label="".
		/// Emitting an empty value is worse than omitting it: some screen readers announce "blank",
		/// and an empty value explicitly clears the name rather than letting other name sources apply.
		/// The create-path factory functions must mirror the generic setters' omit-when-empty guard.
		/// Asserts both that the attribute reads as empty AND that it is genuinely absent.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Nameless_Control_On_Wasm_Then_No_AriaLabel_Attribute()
		{
			// A CheckBox with no Name and no Content — the only nameless case the factory checkbox
			// path can hit. An AutomationId is set so the semantic node carries SOME attribute and is
			// addressable, but the AutomationId must NOT leak into (an empty) aria-label.
			const string automationId = "NamelessCheck";

			var checkBox = new CheckBox();
			AutomationProperties.SetAutomationId(checkBox, automationId);

			await UITestHelper.Load(checkBox);
			await UITestHelper.WaitForIdle();
			checkBox.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(checkBox), timeoutMS: 5000,
				message: "Timed out waiting for the CheckBox semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(string.Empty, GetSemanticAttribute(checkBox, "aria-label"),
				"A nameless control must have no accessible name in aria-label.");
			Assert.IsFalse(SemanticElementHasAttribute(checkBox, "aria-label"),
				"A nameless control must have NO aria-label attribute at all (not an empty aria-label=\"\").");
		}

		/// <summary>
		/// Regression (FR-015, WASM DOM seam): a TextBlock kept for an explicit LiveSetting + AutomationId must
		/// emit BOTH aria-live and xamlautomationid on its semantic element. FR-015 initially routed every
		/// TextBlock through the bare Text element (textContent only), dropping these; the fix routes
		/// explicit-property TextBlocks through the generic path. Fails before the fix, passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_LiveRegion_TextBlock_On_Wasm_Then_AriaLive_And_XamlAutomationId_Are_Emitted()
		{
			const string automationId = "ButtonsStatus";

			var textBlock = new TextBlock { Text = "Ready" };
			AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Polite);
			AutomationProperties.SetAutomationId(textBlock, automationId);

			await UITestHelper.Load(textBlock);
			textBlock.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(textBlock), timeoutMS: 5000, message: "Timed out waiting for the semantic element to be created.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("polite", GetSemanticAttribute(textBlock, "aria-live"), "A LiveSetting=Polite TextBlock must emit aria-live=polite (regressed by FR-015's bare Text path).");
			Assert.AreEqual(automationId, GetSemanticAttribute(textBlock, "xamlautomationid"), "An AutomationId on a kept TextBlock must be emitted as xamlautomationid (regressed by FR-015's bare Text path).");
		}

		/// <summary>
		/// WASM DOM seam: when a TextBlock's accessible name is derived from its Text (no explicit
		/// AutomationProperties.Name) and the Text changes at runtime, the semantic element's
		/// aria-label must follow. This reproduces the live status-text defect ("Ready" -> "Fake
		/// button tapped") where the AOM kept the stale name: the source never raised a Name
		/// PropertyChanged event, so the re-sync handler never fired. TextBlock.OnTextChanged now
		/// raises NameProperty when the name comes from Text; the router updates aria-label.
		/// Fails before the fix (aria-label stays "Ready"), passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_LiveRegion_TextBlock_Text_Changes_Then_AriaLabel_Updates()
		{
			var textBlock = new TextBlock { Text = "Ready" };
			AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Polite);
			AutomationProperties.SetAutomationId(textBlock, "ButtonsStatus");

			await UITestHelper.Load(textBlock);
			textBlock.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(textBlock), timeoutMS: 5000, message: "Timed out waiting for the semantic element to be created.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("Ready", GetSemanticAttribute(textBlock, "aria-label"), "The initial accessible name (from Text) must be emitted as aria-label.");

			textBlock.Text = "Fake button tapped";
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitFor(() => GetSemanticAttribute(textBlock, "aria-label") == "Fake button tapped", timeoutMS: 5000,
				message: "Timed out waiting for aria-label to follow the runtime Text change.");

			Assert.AreEqual("Fake button tapped", GetSemanticAttribute(textBlock, "aria-label"),
				"A runtime Text change must update the semantic element's aria-label when the accessible name is derived from Text.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_LiveSetting_Changes_Then_AriaLive_Updates()
		{
			var region = new Grid { Width = 100, Height = 30 };
			AutomationProperties.SetName(region, "Status");
			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Assertive);

			await UITestHelper.Load(region);
			region.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(region), timeoutMS: 5000, message: "Timed out waiting for the semantic element to be created.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("assertive", GetSemanticAttribute(region, "aria-live"));

			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Polite);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(region, "aria-live") == "polite", timeoutMS: 5000,
				message: "aria-live must follow a runtime LiveSetting change to Polite.");

			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Off);
			await UITestHelper.WaitFor(() => !SemanticElementHasAttribute(region, "aria-live"), timeoutMS: 5000,
				message: "aria-live must be removed when LiveSetting changes to Off.");
			Assert.IsTrue(SemanticElementExists(region), "The named container must stay in the semantic tree.");

			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Assertive);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(region, "aria-live") == "assertive", timeoutMS: 5000,
				message: "aria-live must be restored when LiveSetting changes back from Off.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_TextBlock_Becomes_Live_Then_AriaLive_Is_Emitted()
		{
			var textBlock = new TextBlock { Text = "Ready" };
			var root = new StackPanel { Children = { textBlock } };

			await UITestHelper.Load(root);
			textBlock.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitForIdle();

			AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Polite);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(textBlock, "aria-live") == "polite", timeoutMS: 5000,
				message: "A TextBlock that becomes a live region at runtime must emit aria-live.");

			AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Off);
			await UITestHelper.WaitFor(() => !SemanticElementHasAttribute(textBlock, "aria-live"), timeoutMS: 5000,
				message: "aria-live must be removed when the TextBlock stops being a live region.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_ItemStatus_Changes_Then_AriaBusy_Updates()
		{
			var region = new Grid { Width = 100, Height = 30 };
			AutomationProperties.SetName(region, "Results");
			AutomationProperties.SetItemStatus(region, "Ready");

			await UITestHelper.Load(region);
			region.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(region), timeoutMS: 5000, message: "Timed out waiting for the semantic element to be created.");
			await UITestHelper.WaitForIdle();

			Assert.IsFalse(SemanticElementHasAttribute(region, "aria-busy"));

			AutomationProperties.SetItemStatus(region, "Loading");
			await UITestHelper.WaitFor(() => GetSemanticAttribute(region, "aria-busy") == "true", timeoutMS: 5000,
				message: "A busy ItemStatus set at runtime must emit aria-busy=true.");

			AutomationProperties.SetItemStatus(region, "Ready");
			await UITestHelper.WaitFor(() => !SemanticElementHasAttribute(region, "aria-busy"), timeoutMS: 5000,
				message: "aria-busy must be removed when ItemStatus is no longer busy.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Peer_Overrides_ItemStatus_Then_AriaBusy_Follows_The_Peer()
		{
			var region = new ItemStatusOverrideGrid { Width = 100, Height = 30, PeerItemStatus = "Busy" };
			AutomationProperties.SetName(region, "Results");
			AutomationProperties.SetItemStatus(region, "Ready");

			await UITestHelper.Load(region);
			region.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(region), timeoutMS: 5000, message: "Timed out waiting for the semantic element to be created.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("true", GetSemanticAttribute(region, "aria-busy"), "aria-busy at creation must come from the peer's ItemStatus.");

			// A DP change passes the attached value; the runtime update must still agree with the peer.
			region.PeerItemStatus = "Ready";
			AutomationProperties.SetItemStatus(region, "Loading");
			await UITestHelper.WaitFor(() => !SemanticElementHasAttribute(region, "aria-busy"), timeoutMS: 5000,
				message: "aria-busy on a runtime change must come from the peer's ItemStatus, like at creation.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Unnamed_Live_Container_Changes_Then_Aria_Follows()
		{
			// No Name/LabeledBy: the Grid has no automation peer, yet it is emitted as a live region.
			var region = new Grid { Width = 100, Height = 30 };
			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Polite);

			await UITestHelper.Load(region);
			Assert.IsNull(region.GetOrCreateAutomationPeer());

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(region), timeoutMS: 5000, message: "Timed out waiting for the live region node.");

			AutomationProperties.SetItemStatus(region, "Loading");
			await UITestHelper.WaitFor(() => GetSemanticAttribute(region, "aria-busy") == "true", timeoutMS: 5000,
				message: "aria-busy must follow ItemStatus on a container without a peer.");

			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Assertive);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(region, "aria-live") == "assertive", timeoutMS: 5000,
				message: "aria-live must follow LiveSetting on a container without a peer.");

			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Off);
			await UITestHelper.WaitFor(() => !SemanticElementExists(region), timeoutMS: 5000,
				message: "A container that is semantic only as a live region must leave the tree when LiveSetting is Off.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Named_Container_Toggles_LiveSetting_Then_Node_And_Focus_Are_Kept()
		{
			var button = new Button { Content = "Inside" };
			var region = new Grid { Children = { button } };
			AutomationProperties.SetName(region, "Status");

			await UITestHelper.Load(region);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(button), timeoutMS: 5000, message: "Timed out waiting for the semantic tree.");

			button.Focus(FocusState.Keyboard);
			var buttonId = GetSemanticElementId(button);
			await UITestHelper.WaitFor(() => ActiveElementId() == buttonId, timeoutMS: 5000, message: "DOM focus did not reach the button.");
			InvokeBrowserJs($"(function(){{document.getElementById('{GetSemanticElementId(region)}').dataset.marker='kept';return '';}})()");

			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Polite);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(region, "aria-live") == "polite", timeoutMS: 5000,
				message: "aria-live must be applied when the named container becomes live.");

			Assert.AreEqual("kept", GetSemanticAttribute(region, "data-marker"), "The container node must be updated in place, not re-created.");
			Assert.AreEqual(buttonId, ActiveElementId(), "Browser focus must stay on the focused descendant.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Container_Becomes_Live_Then_Reading_Order_And_Focus_Are_Kept()
		{
			var first = new Button { Content = "First" };
			var second = new Button { Content = "Second" };
			var inner = new Button { Content = "Inner" };
			var region = new Grid { Children = { inner } };
			var last = new Button { Content = "Last" };
			var host = new StackPanel
			{
				Children =
				{
					first,
					second,
					new StackPanel { Children = { region, last } },
				}
			};
			AutomationProperties.SetName(host, "Host");

			await UITestHelper.Load(host);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(last), timeoutMS: 5000, message: "Timed out waiting for the semantic tree.");

			inner.Focus(FocusState.Keyboard);
			var innerId = GetSemanticElementId(inner);
			await UITestHelper.WaitFor(() => ActiveElementId() == innerId, timeoutMS: 5000, message: "DOM focus did not reach the inner button.");

			// The unnamed Grid becomes semantic, so it is re-created; its pruned parent and siblings must not move it.
			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Polite);
			await UITestHelper.WaitFor(() => SemanticElementExists(region), timeoutMS: 5000, message: "The container must join the semantic tree.");

			var order = InvokeBrowserJs($"(function(){{return Array.from(document.getElementById('{GetSemanticElementId(host)}').children).map(c => c.id).join(',');}})()");
			Assert.AreEqual(
				string.Join(",", GetSemanticElementId(first), GetSemanticElementId(second), GetSemanticElementId(region), GetSemanticElementId(last)),
				order,
				"The re-created container must keep its reading-order position.");
			Assert.AreEqual(GetSemanticElementId(region), InvokeBrowserJs($"(function(){{return document.getElementById('{innerId}').parentElement.id;}})()"));
			Assert.AreEqual(innerId, ActiveElementId(), "Browser focus must be restored to the focused descendant.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Detached_Element_Gets_LiveSetting_Then_Tree_And_Focus_Are_Kept()
		{
			var button = new Button { Content = "Focused" };

			await UITestHelper.Load(button);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(button), timeoutMS: 5000, message: "Timed out waiting for the semantic tree.");

			button.Focus(FocusState.Keyboard);
			var buttonId = GetSemanticElementId(button);
			await UITestHelper.WaitFor(() => ActiveElementId() == buttonId, timeoutMS: 5000, message: "DOM focus did not reach the button.");
			InvokeBrowserJs($"(function(){{document.getElementById('{buttonId}').dataset.marker='kept';return '';}})()");

			// Neither element is in the tree: attaching them later reads the setting, so nothing may be rebuilt now.
			AutomationProperties.SetLiveSetting(new Grid(), AutomationLiveSetting.Polite);
			AutomationProperties.SetLiveSetting(new TextBlock { Text = "Detached" }, AutomationLiveSetting.Assertive);
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("kept", GetSemanticAttribute(button, "data-marker"), "The semantic tree must not be rebuilt for a detached element.");
			Assert.AreEqual(buttonId, ActiveElementId(), "Browser focus must stay on the focused button.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Focus_Is_Outside_App_Then_LiveSetting_Change_Does_Not_Take_It()
		{
			var inner = new Button { Content = "Inner" };
			var region = new Grid { Children = { inner } };

			await UITestHelper.Load(region);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(inner), timeoutMS: 5000, message: "Timed out waiting for the semantic tree.");

			inner.Focus(FocusState.Keyboard);
			var innerId = GetSemanticElementId(inner);
			await UITestHelper.WaitFor(() => ActiveElementId() == innerId, timeoutMS: 5000, message: "DOM focus did not reach the inner button.");

			// The user moves to HTML outside the app: XAML focus stays on the inner button.
			InvokeBrowserJs("(function(){const i=document.createElement('input');i.id='uno-test-outside';document.body.appendChild(i);i.focus();return '';})()");
			try
			{
				Assert.AreEqual("uno-test-outside", ActiveElementId());

				AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Polite);
				await UITestHelper.WaitFor(() => SemanticElementExists(region), timeoutMS: 5000, message: "The container must join the semantic tree.");
				await UITestHelper.WaitForIdle();

				Assert.AreEqual("uno-test-outside", ActiveElementId(), "Re-creating the subtree must not pull browser focus back into the app.");
			}
			finally
			{
				InvokeBrowserJs("(function(){document.getElementById('uno-test-outside')?.remove();return '';})()");
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_TextBox_Focused_Then_Native_Input_Blur_Keeps_Xaml_Focus()
		{
			var textBox = new TextBox { Width = 200 };

			await UITestHelper.Load(textBox);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(textBox), timeoutMS: 5000, message: "Timed out waiting for the semantic tree.");

			textBox.Focus(FocusState.Keyboard);
			var inputId = GetSemanticElementId(textBox);
			await UITestHelper.WaitFor(() => ActiveElementId() == inputId, timeoutMS: 5000, message: "DOM focus did not reach the semantic input.");
			// With WebAssembly threading, the native input's blur is applied later: wait for it.
			await UITestHelper.WaitForIdle();

			Assert.AreSame(textBox, Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(textBox.XamlRoot), "Moving browser focus to the TextBox's semantic input must not unfocus it.");
			Assert.AreEqual(inputId, ActiveElementId());
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_TextBox_Is_Composing_Then_Container_ReAdd_Waits_For_CompositionEnd()
		{
			var textBox = new TextBox { Width = 200 };
			var region = new Grid { Children = { textBox } };

			await UITestHelper.Load(region);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(textBox), timeoutMS: 5000, message: "Timed out waiting for the semantic tree.");

			textBox.Focus(FocusState.Keyboard);
			var inputId = GetSemanticElementId(textBox);
			await UITestHelper.WaitFor(() => ActiveElementId() == inputId, timeoutMS: 5000, message: "DOM focus did not reach the semantic input.");
			InvokeBrowserJs($"(function(){{const t=document.getElementById('{inputId}');t.dataset.marker='kept';t.dispatchEvent(new CompositionEvent('compositionstart'));return '';}})()");

			AutomationProperties.SetLiveSetting(region, AutomationLiveSetting.Polite);
			await UITestHelper.WaitForIdle();

			Assert.IsFalse(SemanticElementExists(region), "The container must not be re-created while the input is composing.");
			Assert.AreEqual("kept", GetSemanticAttribute(textBox, "data-marker"), "The composing input must not be re-created.");
			Assert.AreEqual(inputId, ActiveElementId());

			InvokeBrowserJs($"(function(){{document.getElementById('{inputId}').dispatchEvent(new CompositionEvent('compositionend',{{data:''}}));return '';}})()");
			await UITestHelper.WaitFor(() => SemanticElementExists(region), timeoutMS: 5000, message: "The deferred re-add must run once the composition ends.");
			Assert.AreEqual(GetSemanticElementId(region), InvokeBrowserJs($"(function(){{return document.getElementById('{inputId}').parentElement.id;}})()"));
			Assert.AreEqual(inputId, ActiveElementId(), "Browser focus must be restored to the re-created input.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Realized_ListViewItem_AccessibilityView_Changes_Then_Node_Keeps_Its_Position()
		{
			var listView = new ListView { ItemsSource = new[] { "Alpha", "Beta" }, Height = 200 };
			AutomationProperties.SetName(listView, "Items");

			await UITestHelper.Load(listView);
			await UITestHelper.WaitFor(() => listView.ContainerFromIndex(1) is not null, timeoutMS: 5000, message: "Items were not realized.");
			var first = (ListViewItem)listView.ContainerFromIndex(0);
			var second = (ListViewItem)listView.ContainerFromIndex(1);

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(first) && SemanticElementExists(second), timeoutMS: 5000, message: "Timed out waiting for the realized item nodes.");

			var order = $"(function(){{return Array.from(document.getElementById('{GetSemanticElementId(listView)}').children).map(c => c.id).join(',');}})()";
			var expectedOrder = string.Join(",", GetSemanticElementId(first), GetSemanticElementId(second));
			Assert.AreEqual(expectedOrder, InvokeBrowserJs(order));
			InvokeBrowserJs($"(function(){{document.getElementById('{GetSemanticElementId(first)}').dataset.marker='kept';return '';}})()");

			AutomationProperties.SetLiveSetting(first, AutomationLiveSetting.Polite);
			await UITestHelper.WaitForRender();
			Assert.AreEqual("polite", GetSemanticAttribute(first, "aria-live"));

			Assert.AreEqual(AccessibilityView.Content, AutomationProperties.GetAccessibilityView(first));
			AutomationProperties.SetAccessibilityView(first, AccessibilityView.Control);
			await UITestHelper.WaitForRender();

			Assert.AreEqual("kept", GetSemanticAttribute(first, "data-marker"), "A realized item must be updated in place by its region.");
			Assert.AreEqual(expectedOrder, InvokeBrowserJs(order), "The realized item must keep its reading-order position.");
			Assert.AreEqual("polite", GetSemanticAttribute(first, "aria-live"));

			AutomationProperties.SetLiveSetting(first, AutomationLiveSetting.Off);
			await UITestHelper.WaitForRender();
			Assert.IsFalse(SemanticElementHasAttribute(first, "aria-live"));
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Realized_TextBlock_Toggles_LiveSetting_Then_AriaLive_Updates()
		{
			var textBlock = new TextBlock { Text = "Status" };
			AutomationProperties.SetName(textBlock, "Status");
			var repeater = new ItemsRepeater { ItemsSource = new[] { textBlock } };
			AutomationProperties.SetName(repeater, "Statuses");
			AutomationProperties.SetAccessibilityView(repeater, AccessibilityView.Content);

			await UITestHelper.Load(new ScrollViewer { Content = repeater, Height = 200 });
			await UITestHelper.WaitForRender();
			Assert.AreSame(textBlock, repeater.TryGetElement(0));

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitForRender(frameCount: 3);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(textBlock, "aria-posinset") == "1", timeoutMS: 5000,
				message: "Timed out waiting for the realized text item.");

			AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Polite);
			await UITestHelper.WaitForRender();
			await UITestHelper.WaitFor(() => GetSemanticAttribute(textBlock, "aria-live") == "polite", timeoutMS: 5000,
				message: "The realized text item must gain aria-live.");

			AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Off);
			await UITestHelper.WaitForRender();
			await UITestHelper.WaitFor(() => SemanticElementExists(textBlock) && !SemanticElementHasAttribute(textBlock, "aria-live"), timeoutMS: 5000,
				message: "The realized text item must remain present and clear aria-live.");
		}

		private static string ActiveElementId()
			=> InvokeBrowserJs("(function(){return document.activeElement ? document.activeElement.id : '';})()");

		/// <summary>
		/// WASM DOM seam: same Name-from-Text propagation as above, but for a NON-live TextBlock
		/// (kept as a semantic node via an explicit LandmarkType, which takes the generic path and
		/// therefore carries an aria-label). Confirms the fix is not scoped to live regions: any
		/// TextBlock whose accessible name is derived from Text must re-sync aria-label when the
		/// Text changes. Fails before the fix (aria-label stays "Initial"), passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_NonLive_TextBlock_Text_Changes_Then_AriaLabel_Updates()
		{
			var textBlock = new TextBlock { Text = "Initial" };
			AutomationProperties.SetLandmarkType(textBlock, AutomationLandmarkType.Custom);

			await UITestHelper.Load(textBlock);
			textBlock.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(textBlock), timeoutMS: 5000, message: "Timed out waiting for the semantic element to be created.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("Initial", GetSemanticAttribute(textBlock, "aria-label"), "The initial accessible name (from Text) must be emitted as aria-label.");

			textBlock.Text = "Updated";
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitFor(() => GetSemanticAttribute(textBlock, "aria-label") == "Updated", timeoutMS: 5000,
				message: "Timed out waiting for aria-label to follow the runtime Text change.");

			Assert.AreEqual("Updated", GetSemanticAttribute(textBlock, "aria-label"),
				"A runtime Text change must update the semantic element's aria-label when the accessible name is derived from Text.");
		}

		/// <summary>
		/// T057 (FR-031, WASM): a virtualized container (NavigationView's MenuItemsHost ItemsRepeater)
		/// whose items are already realized when accessibility is enabled must still emit a semantic node
		/// per item. Before the build-time registration + backfill fix, CreateAOM pruned the repeater and
		/// never registered the virtualized region (OnChildAdded is suppressed during the build), so the
		/// whole nav was absent from the AT tree. This loads the NavigationView, THEN enables accessibility
		/// (the broken flow), and asserts each destination emits. Fails before the fix, passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_NavigationView_Items_Realized_Before_Enable_Then_Each_Emits_Semantic_Node()
		{
			var home = new NavigationViewItem { Content = "Home" };
			var settings = new NavigationViewItem { Content = "Settings" };
			var nav = new NavigationView
			{
				PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
				IsPaneOpen = true,
				IsSettingsVisible = false,
				IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
				Width = 400,
				Height = 400,
			};
			nav.MenuItems.Add(home);
			nav.MenuItems.Add(settings);

			await UITestHelper.Load(nav);
			await UITestHelper.WaitForIdle();

			// Enable accessibility AFTER the items are realized — the flow that was broken.
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(home), timeoutMS: 5000,
				message: "Timed out waiting for the NavigationView item semantic node (T057 backfill).");
			await UITestHelper.WaitForIdle();

			Assert.IsTrue(SemanticElementExists(home), "NavigationView item 'Home' must emit a semantic node when accessibility is enabled after load.");
			Assert.IsTrue(SemanticElementExists(settings), "NavigationView item 'Settings' must emit a semantic node when accessibility is enabled after load.");
		}

		/// <summary>
		/// A virtualized region without a selection model (NavigationView's menu ItemsRepeater) must keep
		/// a selected item's aria-selected, both when it emits the item and when it re-emits it.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_NavigationView_Item_Is_Selected_Then_Its_Node_Keeps_Aria_Selected()
		{
			var home = new NavigationViewItem { Content = "Home" };
			var settings = new NavigationViewItem { Content = "Settings" };
			var nav = new NavigationView
			{
				PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
				IsPaneOpen = true,
				IsSettingsVisible = false,
				IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
				Width = 400,
				Height = 400,
			};
			nav.MenuItems.Add(home);
			nav.MenuItems.Add(settings);
			nav.SelectedItem = settings;

			await UITestHelper.Load(nav);
			await UITestHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(settings), timeoutMS: 5000, message: "Timed out waiting for the NavigationView item semantic node.");
			// Let the region's queued item updates run.
			await UITestHelper.WaitForRender(frameCount: 5);

			Assert.AreEqual("true", GetSemanticAttribute(settings, "aria-selected"), "The region must keep a selected item's aria-selected.");

			AutomationProperties.SetAccessibilityView(settings, AccessibilityView.Raw);
			AutomationProperties.SetAccessibilityView(settings, AccessibilityView.Content);
			await UITestHelper.WaitForRender(frameCount: 5);

			Assert.IsTrue(SemanticElementExists(settings), "The item must be emitted again once it is no longer Raw.");
			Assert.AreEqual("true", GetSemanticAttribute(settings, "aria-selected"), "A re-emitted item must keep its aria-selected.");
		}

		/// <summary>
		/// T058 (FR-032, WASM): a Collapsed element must NOT be emitted to the AT tree (WinUI parity —
		/// Collapsed is absent from UIA), while a Visible sibling still emits. Guards the visibility-prune
		/// in the semantic-tree walk; the positive guard ensures the prune is not vacuously over-broad.
		/// Uses a typed Button (the SemanticElementFactory path that never threaded visibility).
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Element_Collapsed_Then_No_Semantic_Node_While_Visible_Sibling_Emits()
		{
			var hidden = new Button { Content = "HiddenBtn", Visibility = Visibility.Collapsed };
			var visible = new Button { Content = "VisibleBtn" };
			var panel = new StackPanel();
			panel.Children.Add(hidden);
			panel.Children.Add(visible);

			await UITestHelper.Load(panel);
			await UITestHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(visible), timeoutMS: 5000,
				message: "Timed out waiting for the visible button's semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.IsTrue(SemanticElementExists(visible), "A visible Button must emit a semantic node.");
			Assert.IsFalse(SemanticElementExists(hidden), "A Collapsed Button must NOT emit a semantic node (FR-032/T058).");
		}

		/// <summary>
		/// T057 follow-up (FR-031, WASM): the virtualized backfill/handlers must NOT emit decorative
		/// AccessibilityView=Raw repeater children. A NavigationViewItemSeparator realized in the menu
		/// ItemsRepeater must produce NO semantic node, while a real item still does. Guards the
		/// IsSemanticElement gate added to EmitRealizedItem. Fails before the gate, passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_NavigationView_Has_Raw_Separator_Then_It_Is_Not_Emitted()
		{
			var item = new NavigationViewItem { Content = "Home" };
			var separator = new NavigationViewItemSeparator();
			var nav = new NavigationView
			{
				PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
				IsPaneOpen = true,
				IsSettingsVisible = false,
				IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
				Width = 400,
				Height = 400,
			};
			nav.MenuItems.Add(item);
			nav.MenuItems.Add(separator);

			await UITestHelper.Load(nav);
			await UITestHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(item), timeoutMS: 5000,
				message: "Timed out waiting for the NavigationView item semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.IsTrue(SemanticElementExists(item), "A real NavigationView item must emit a semantic node.");
			Assert.IsFalse(SemanticElementExists(separator), "A decorative NavigationViewItemSeparator (AccessibilityView=Raw) must NOT be emitted as a semantic node (FR-031).");
		}

		/// <summary>
		/// T058 lazy re-emit (FR-032, WASM): an element Collapsed at AOM-build time is pruned (no node),
		/// but when it later flips Visibility=Collapsed->Visible it MUST be re-emitted — no other post-build
		/// path creates a node and there is no show-counterpart to HideSemanticElement. A visible sibling
		/// confirms the build completed before asserting the collapsed one is absent. Fails before the lazy
		/// re-emit (element stays unexposed forever), passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Collapsed_Element_Becomes_Visible_Then_Semantic_Node_Is_Emitted()
		{
			var visibleSibling = new Button { Content = "VisibleSibling" };
			var toggling = new Button { Content = "TogglingBtn", Visibility = Visibility.Collapsed };
			var panel = new StackPanel();
			panel.Children.Add(visibleSibling);
			panel.Children.Add(toggling);

			await UITestHelper.Load(panel);
			await UITestHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(visibleSibling), timeoutMS: 5000,
				message: "Timed out waiting for the visible sibling's semantic node (build completion).");
			await UITestHelper.WaitForIdle();

			// Collapsed at build time => pruned (T058). The sibling above proves the AOM build finished.
			Assert.IsFalse(SemanticElementExists(toggling), "A Collapsed Button must not be emitted while collapsed.");

			// Flip to Visible => must be re-emitted by the lazy re-emit path in OnSizeOrOffsetChanged.
			toggling.Visibility = Visibility.Visible;
			await UITestHelper.WaitFor(() => SemanticElementExists(toggling), timeoutMS: 5000,
				message: "Timed out waiting for the re-emitted semantic node after Collapsed->Visible.");
			await UITestHelper.WaitForIdle();

			Assert.IsTrue(SemanticElementExists(toggling), "A Button that flips Collapsed->Visible must be re-emitted to the AT tree (T058 lazy re-emit).");
		}

		/// <summary>
		/// Focus-sync (FR-031, WASM): when XAML focus moves to a NavigationViewItem (a virtualized-container
		/// item emitted via the region path), DOM/AT focus must land on the ITEM's own semantic node, not its
		/// container ancestor. Before the fix, ResolveToSemanticHandle missed the item (tracked in the region,
		/// not _semanticParentMap) and walked up, so document.activeElement was the container. Fails before,
		/// passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_NavigationViewItem_Focused_Then_Its_Own_Semantic_Node_Receives_DOM_Focus()
		{
			var home = new NavigationViewItem { Content = "Home" };
			var settings = new NavigationViewItem { Content = "Settings" };
			var nav = new NavigationView
			{
				PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
				IsPaneOpen = true,
				IsSettingsVisible = false,
				IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
				Width = 400,
				Height = 400,
			};
			nav.MenuItems.Add(home);
			nav.MenuItems.Add(settings);

			await UITestHelper.Load(nav);
			await UITestHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(settings), timeoutMS: 5000,
				message: "Timed out waiting for the NavigationView item semantic node.");

			// Move XAML focus to the second destination.
			settings.Focus(FocusState.Keyboard);
			await UITestHelper.WaitForIdle();

			var expectedId = GetSemanticElementId(settings);

			// Root cause: DOM/AT focus must be on the item's OWN node, not the container ancestor.
			await UITestHelper.WaitFor(
				() => InvokeBrowserJs("(function(){return document.activeElement ? document.activeElement.id : '';})()") == expectedId,
				timeoutMS: 5000,
				message: "DOM focus did not move to the NavigationViewItem's own semantic node (focus-sync resolution gap).");

			var activeId = InvokeBrowserJs("(function(){return document.activeElement ? document.activeElement.id : '';})()");
			Assert.AreEqual(expectedId, activeId,
				"A focused NavigationViewItem's own DOM node must be document.activeElement, not its container ancestor.");
		}

		/// <summary>
		/// FR-031 (WASM): a decorative AccessibilityView=Raw ItemsRepeater (e.g. RadioButtons' InnerRepeater)
		/// must NOT be registered/emitted as a virtualized listbox region — doing so exposes a phantom
		/// listbox as clutter. The walkers instead recurse into it so non-decorative items still emit. A
		/// visible sibling confirms the build completed. Fails before the container Raw-gate, passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Repeater_Is_AccessibilityView_Raw_Then_Not_Emitted_As_Listbox()
		{
			var sibling = new Button { Content = "Sibling" };
			var repeater = new ItemsRepeater { ItemsSource = new[] { "Alpha", "Beta" } };
			AutomationProperties.SetAccessibilityView(repeater, AccessibilityView.Raw);
			var panel = new StackPanel();
			panel.Children.Add(sibling);
			panel.Children.Add(repeater);

			await UITestHelper.Load(panel);
			await UITestHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(sibling), timeoutMS: 5000,
				message: "Timed out waiting for the visible sibling's semantic node (build completion).");
			await UITestHelper.WaitForIdle();

			Assert.IsTrue(SemanticElementExists(sibling), "A visible Button sibling must emit a semantic node.");
			Assert.IsFalse(SemanticElementExists(repeater),
				"A decorative AccessibilityView=Raw ItemsRepeater must not be emitted as a virtualized listbox (FR-031).");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_AccessibilityView_Changes_Then_Wasm_Semantic_Membership_Is_Rebuilt()
		{
			var button = new Button { Content = "Membership target" };
			AutomationProperties.SetAccessibilityView(button, AccessibilityView.Raw);

			await UITestHelper.Load(button);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitForIdle();
			Assert.IsFalse(SemanticElementExists(button));

			AutomationProperties.SetAccessibilityView(button, AccessibilityView.Content);
			await UITestHelper.WaitFor(
				() => SemanticElementExists(button),
				timeoutMS: 5000,
				message: "AccessibilityView Raw-to-Content did not add the semantic element.");

			AutomationProperties.SetAccessibilityView(button, AccessibilityView.Raw);
			await UITestHelper.WaitFor(
				() => !SemanticElementExists(button),
				timeoutMS: 5000,
				message: "AccessibilityView Content-to-Raw did not remove the semantic element.");
		}

		/// <summary>
		/// FR-014: main/navigation/search are top-level landmarks identified by role alone — an unnamed
		/// Main must keep role=main. Only region/form (incl. Custom→region) require a name; an unnamed
		/// region must NOT emit a role. Guards against over-gating every landmark on a name.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Unnamed_Main_Landmark_Then_Role_Kept_But_Unnamed_Region_Dropped()
		{
			// Explicit sizes on the empty Borders so the StackPanel has a measurable footprint.
			var main = new Border { Width = 100, Height = 20 };
			AutomationProperties.SetLandmarkType(main, AutomationLandmarkType.Main);
			var unnamedRegion = new Border { Width = 100, Height = 20 };
			AutomationProperties.SetLandmarkType(unnamedRegion, AutomationLandmarkType.Custom);
			var panel = new StackPanel();
			panel.Children.Add(main);
			panel.Children.Add(unnamedRegion);

			await UITestHelper.Load(panel);
			await UITestHelper.WaitForIdle();
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(main), timeoutMS: 5000,
				message: "Timed out waiting for the Main landmark semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("main", GetSemanticAttribute(main, "role"),
				"An unnamed Main landmark must keep role=main (top-level landmark, no name required).");
			Assert.AreEqual(string.Empty, GetSemanticAttribute(unnamedRegion, "role"),
				"An unnamed Custom (region) landmark must NOT emit a role (region requires a name).");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_LandmarkType_Changes_Then_Role_Is_Gated_And_Restored()
		{
			var button = new Button { Width = 100, Height = 30 };

			await UITestHelper.Load(button);
			button.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(button), timeoutMS: 5000,
				message: "Timed out waiting for the Button semantic node.");

			Assert.AreEqual(string.Empty, GetSemanticAttribute(button, "role"),
				"A native button uses its implicit HTML role before a landmark override is applied.");

			AutomationProperties.SetLandmarkType(button, AutomationLandmarkType.Custom);
			await UITestHelper.WaitForIdle();
			Assert.AreNotEqual("region", GetSemanticAttribute(button, "role"),
				"An unnamed Custom landmark must not become an unnamed region.");

			AutomationProperties.SetLandmarkType(button, AutomationLandmarkType.Main);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(button, "role") == "main", timeoutMS: 5000,
				message: "Timed out waiting for the live Main landmark role.");

			AutomationProperties.SetLandmarkType(button, AutomationLandmarkType.None);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(button, "role") == "button", timeoutMS: 5000,
				message: "Timed out waiting for the control role to be restored.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_LocalizedLandmarkType_Changes_Then_RoleDescription_Updates()
		{
			var button = new Button { Content = "Open", Width = 100, Height = 30 };
			AutomationProperties.SetLandmarkType(button, AutomationLandmarkType.Main);

			try
			{
				await UITestHelper.Load(button);
				button.GetOrCreateAutomationPeer();

				EnableAccessibilityThroughDom();
				await UITestHelper.WaitFor(() => SemanticElementExists(button), timeoutMS: 5000,
					message: "Timed out waiting for the Button semantic node.");

				AutomationProperties.SetLocalizedLandmarkType(button, "Primary content");
				await UITestHelper.WaitFor(
					() => GetSemanticAttribute(button, "aria-roledescription") == "Primary content",
					timeoutMS: 5000,
					message: "Timed out waiting for the live landmark role description.");

				AutomationProperties.SetLocalizedLandmarkType(button, "Updated content");
				await UITestHelper.WaitFor(
					() => GetSemanticAttribute(button, "aria-roledescription") == "Updated content",
					timeoutMS: 5000,
					message: "Timed out waiting for the updated landmark role description.");

				AutomationProperties.SetLocalizedLandmarkType(button, string.Empty);
				await UITestHelper.WaitFor(
					() => !SemanticElementHasAttribute(button, "aria-roledescription"),
					timeoutMS: 5000,
					message: "Timed out waiting for the landmark role description to be removed.");
			}
			finally
			{
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		/// <summary>
		/// T021 (FR-019, WASM): when AutomationProperties.LabeledBy points to an element that has its own
		/// semantic node, the labelled control must emit aria-labelledby as an IDREF to that labeller's
		/// uno-semantics-{handle} node — distinct from aria-label. The labeller (a Named TextBlock) is
		/// placed first so its semantic node already exists when the labelled Button is built, so the
		/// creation-time IDREF emits deterministically. Fails before T021 (LabelledBy was never populated),
		/// passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_LabeledBy_Semantic_Element_Then_AriaLabelledBy_References_Labeller()
		{
			// Named TextBlock => kept as a semantic node (IsSemanticElement true). Placed first so its
			// node exists before the labelled Button is built.
			var labeller = new TextBlock { Text = "Email address" };
			AutomationProperties.SetName(labeller, "Email address");

			var labelled = new Button { Content = "Edit" };
			AutomationProperties.SetLabeledBy(labelled, labeller);

			var panel = new StackPanel();
			panel.Children.Add(labeller);
			panel.Children.Add(labelled);

			await UITestHelper.Load(panel);
			labeller.GetOrCreateAutomationPeer();
			labelled.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(labeller) && SemanticElementExists(labelled), timeoutMS: 5000,
				message: "Timed out waiting for both the labeller and labelled semantic nodes.");
			await UITestHelper.WaitForIdle();

			var expectedIdRef = GetSemanticElementId(labeller);
			Assert.AreEqual(expectedIdRef, GetSemanticAttribute(labelled, "aria-labelledby"),
				"aria-labelledby must reference the labeller's uno-semantics-{handle} node.");
		}

		/// <summary>
		/// T021 (FR-019/FR-022, WASM): aria-labelledby must NOT be a dangling IDREF. When LabeledBy points
		/// to an element that has NO semantic node (an AccessibilityView=Raw Border is never emitted),
		/// the labelled control must not carry an aria-labelledby attribute at all. Guards the
		/// HasSemanticElement gate.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_LabeledBy_NonSemantic_Element_Then_No_Dangling_AriaLabelledBy()
		{
			// AccessibilityView=Raw => excluded from the AT tree (IsSemanticElement false), so it has no
			// uno-semantics node to reference.
			var nonSemanticLabeller = new Border();
			AutomationProperties.SetAccessibilityView(nonSemanticLabeller, AccessibilityView.Raw);

			var labelled = new Button { Content = "Edit" };
			AutomationProperties.SetLabeledBy(labelled, nonSemanticLabeller);

			var panel = new StackPanel();
			panel.Children.Add(nonSemanticLabeller);
			panel.Children.Add(labelled);

			await UITestHelper.Load(panel);
			labelled.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(labelled), timeoutMS: 5000,
				message: "Timed out waiting for the labelled semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.IsFalse(SemanticElementExists(nonSemanticLabeller),
				"An AccessibilityView=Raw Border must not have a semantic node (test precondition).");
			Assert.AreEqual(string.Empty, GetSemanticAttribute(labelled, "aria-labelledby"),
				"aria-labelledby must not be emitted when the labeller has no semantic node (no dangling IDREF).");
		}

		/// <summary>
		/// T028 (FR-025, WASM): a NAMED Custom landmark whose LocalizedLandmarkType is set must emit
		/// aria-roledescription; an UNNAMED landmark must NOT (roledescription is not a name substitute,
		/// FR-014). Asserts the DOM end of the broadened roledescription source.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Named_Landmark_Then_RoleDescription_Emitted_But_Unnamed_Omitted()
		{
			// Borders need an explicit footprint — UITestHelper.Load gates on non-zero ActualSize.
			var named = new Border { Width = 100, Height = 20 };
			AutomationProperties.SetLandmarkType(named, AutomationLandmarkType.Custom);
			AutomationProperties.SetName(named, "Filters");
			AutomationProperties.SetLocalizedLandmarkType(named, "filter panel");

			var unnamed = new Border { Width = 100, Height = 20 };
			AutomationProperties.SetLandmarkType(unnamed, AutomationLandmarkType.Custom);
			AutomationProperties.SetLocalizedLandmarkType(unnamed, "filter panel");

			var panel = new StackPanel();
			panel.Children.Add(named);
			panel.Children.Add(unnamed);

			await UITestHelper.Load(panel);
			await UITestHelper.WaitForIdle();
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(named), timeoutMS: 5000,
				message: "Timed out waiting for the named landmark semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("filter panel", GetSemanticAttribute(named, "aria-roledescription"),
				"A named Custom landmark must emit aria-roledescription from its LocalizedLandmarkType (FR-025).");
			Assert.AreEqual(string.Empty, GetSemanticAttribute(unnamed, "aria-roledescription"),
				"An unnamed landmark must NOT emit aria-roledescription (FR-014 — not a name substitute).");
		}

		/// <summary>
		/// T031 (FR-028, WASM): position-in-set "N of M" must NEVER be concatenated into aria-label. A
		/// plain Button carries posinset/setsize on its peer but role=button does not support
		/// aria-posinset; the old code appended ", 2 of 3" to the label. Assert the label stays clean.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_PositionInSet_On_NonSupporting_Role_Then_Label_Has_No_NofM()
		{
			var button = new Button { Content = "Next" };
			AutomationProperties.SetName(button, "Next");
			AutomationProperties.SetPositionInSet(button, 2);
			AutomationProperties.SetSizeOfSet(button, 3);

			await UITestHelper.Load(button);
			await UITestHelper.WaitForIdle();
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(button), timeoutMS: 5000,
				message: "Timed out waiting for the Button semantic node.");
			await UITestHelper.WaitForIdle();

			var ariaLabel = GetSemanticAttribute(button, "aria-label");
			Assert.AreEqual("Next", ariaLabel,
				"aria-label must stay the resolved name; position 'N of M' must never be concatenated into it (FR-028).");
			Assert.IsFalse(ariaLabel.Contains("of", StringComparison.OrdinalIgnoreCase),
				"aria-label must not contain any 'N of M' position text (FR-028).");
		}

		/// <summary>
		/// T031 (FR-028, WASM): a live region must NOT be force-set to aria-atomic="true". aria-live is
		/// emitted but aria-atomic is left at the browser default (absent). Guards the removed force-set.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_LiveRegion_Then_AriaLive_Set_But_No_AriaAtomic()
		{
			var status = new TextBlock { Text = "Ready" };
			AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
			AutomationProperties.SetName(status, "Status");

			await UITestHelper.Load(status);
			await UITestHelper.WaitForIdle();
			status.GetOrCreateAutomationPeer();
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(status), timeoutMS: 5000,
				message: "Timed out waiting for the live-region semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("polite", GetSemanticAttribute(status, "aria-live"),
				"A LiveSetting=Polite element must emit aria-live=polite.");
			Assert.AreEqual(string.Empty, GetSemanticAttribute(status, "aria-atomic"),
				"aria-atomic must NOT be force-set on a live region (FR-028 — browser default applies).");
		}

		/// <summary>
		/// T028 (FR-025, WASM): aria-roledescription must NOT restate the default role. A named Button with
		/// no authored AutomationProperties.LocalizedControlType must carry no aria-roledescription (the peer
		/// GetLocalizedControlType() defaults to "button" — emitting that is an ARIA anti-pattern). Only an
		/// explicitly-authored localized type yields a roledescription.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Named_Control_Without_Authored_LocalizedType_Then_No_RoleDescription()
		{
			var button = new Button { Content = "Save" };
			AutomationProperties.SetName(button, "Save");

			await UITestHelper.Load(button);
			await UITestHelper.WaitForIdle();
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(button), timeoutMS: 5000,
				message: "Timed out waiting for the Button semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(string.Empty, GetSemanticAttribute(button, "aria-roledescription"),
				"A named control with no authored LocalizedControlType must not emit aria-roledescription (no role restatement).");
		}

		/// <summary>
		/// T028 (FR-025, WASM): an authored AutomationProperties.LocalizedControlType on a named control IS
		/// surfaced as aria-roledescription (the authored value, not the default role name).
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Named_Control_With_Authored_LocalizedType_Then_RoleDescription_Emitted()
		{
			var button = new Button { Content = "Play" };
			AutomationProperties.SetName(button, "Play");
			AutomationProperties.SetLocalizedControlType(button, "media button");

			await UITestHelper.Load(button);
			await UITestHelper.WaitForIdle();
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(button), timeoutMS: 5000,
				message: "Timed out waiting for the Button semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("media button", GetSemanticAttribute(button, "aria-roledescription"),
				"An authored LocalizedControlType must surface as aria-roledescription.");
		}

		/// <summary>
		/// T021 (FR-019, WASM) regression: aria-labelledby must resolve even when the labeller is built
		/// AFTER the labelled control (a following sibling). Create-time resolution is order-dependent —
		/// the labeller's node isn't registered yet — so a deferred pass at the end of CreateAOM re-resolves
		/// it. Fails before the backfill (aria-labelledby absent), passes after.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_LabeledBy_Following_Sibling_Then_AriaLabelledBy_Backfilled()
		{
			// Labelled control is added FIRST; its labeller is a following sibling built afterwards, so the
			// create-time gate (labeller not yet registered) is missed and only the deferred drain emits it.
			var labelled = new Button { Content = "Edit" };
			var labeller = new TextBlock { Text = "Email address" };
			AutomationProperties.SetName(labeller, "Email address");
			AutomationProperties.SetLabeledBy(labelled, labeller);

			var panel = new StackPanel();
			panel.Children.Add(labelled);
			panel.Children.Add(labeller);

			await UITestHelper.Load(panel);
			labeller.GetOrCreateAutomationPeer();
			labelled.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(labeller) && SemanticElementExists(labelled), timeoutMS: 5000,
				message: "Timed out waiting for both the labeller and labelled semantic nodes.");
			await UITestHelper.WaitForIdle();

			var expectedIdRef = GetSemanticElementId(labeller);
			Assert.AreEqual(expectedIdRef, GetSemanticAttribute(labelled, "aria-labelledby"),
				"aria-labelledby must be backfilled when the labeller is a following sibling built after the labelled control.");
		}

		/// <summary>
		/// T026/FR-023 (mapper): a field marked AutomationProperties.IsDataValidForForm=false must map to
		/// AriaAttributes.Invalid=true (inverted polarity); the default (valid) field must leave it false so
		/// no aria-invalid is emitted. Asserts the AriaMapper side of the seam on Skia.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_IsDataValidForForm_False_Then_AriaInvalid_Is_Set()
		{
			var invalidField = new TextBox { Text = "bad" };
			AutomationProperties.SetIsDataValidForForm(invalidField, false);

			var validField = new TextBox { Text = "good" };

			await UITestHelper.Load(new StackPanel { Children = { invalidField, validField } });

			var invalidPeer = FrameworkElementAutomationPeer.CreatePeerForElement(invalidField);
			Assert.IsNotNull(invalidPeer, "Invalid field should have an automation peer");
			Assert.IsTrue(AriaMapper.GetAriaAttributes(invalidPeer).Invalid, "aria-invalid must be set when IsDataValidForForm is false.");

			var validPeer = FrameworkElementAutomationPeer.CreatePeerForElement(validField);
			Assert.IsNotNull(validPeer, "Valid field should have an automation peer");
			Assert.IsFalse(AriaMapper.GetAriaAttributes(validPeer).Invalid, "aria-invalid must NOT be set for a field with the default (valid) IsDataValidForForm.");
		}

		/// <summary>
		/// T026/FR-023 (WASM DOM): an invalid form field must emit aria-invalid="true" on its semantic
		/// element, while a valid (default) field must omit the attribute entirely. Validates the DOM side
		/// of the inverted-polarity mapping end to end in the browser.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_IsDataValidForForm_False_On_Wasm_Then_AriaInvalid_Attribute_Is_Set()
		{
			var invalidField = new TextBox { Text = "bad" };
			AutomationProperties.SetIsDataValidForForm(invalidField, false);
			var validField = new TextBox { Text = "good" };

			await UITestHelper.Load(new StackPanel { Children = { invalidField, validField } });
			invalidField.GetOrCreateAutomationPeer();
			validField.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(invalidField) && SemanticElementExists(validField), timeoutMS: 5000,
				message: "Timed out waiting for the form-field semantic nodes.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("true", GetSemanticAttribute(invalidField, "aria-invalid"), "An invalid form field must emit aria-invalid=true.");
			Assert.AreEqual(string.Empty, GetSemanticAttribute(validField, "aria-invalid"), "A valid form field must NOT emit aria-invalid.");
		}

		/// <summary>
		/// T026/FR-023 (WASM DOM live-sync): toggling IsDataValidForForm at runtime must add aria-invalid
		/// when the field becomes invalid and remove it when it becomes valid again, within one update cycle.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_IsDataValidForForm_Toggled_On_Wasm_Then_AriaInvalid_Live_Syncs()
		{
			var field = new TextBox { Text = "value" };

			await UITestHelper.Load(field);
			field.GetOrCreateAutomationPeer();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(field), timeoutMS: 5000,
				message: "Timed out waiting for the form-field semantic node.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(string.Empty, GetSemanticAttribute(field, "aria-invalid"), "A valid field must start without aria-invalid.");

			AutomationProperties.SetIsDataValidForForm(field, false);
			await UITestHelper.WaitForIdle();
			Assert.AreEqual("true", GetSemanticAttribute(field, "aria-invalid"), "aria-invalid must be added when the field becomes invalid.");

			AutomationProperties.SetIsDataValidForForm(field, true);
			await UITestHelper.WaitForIdle();
			Assert.AreEqual(string.Empty, GetSemanticAttribute(field, "aria-invalid"), "aria-invalid must be removed when the field becomes valid again.");
		}






		private sealed class ItemStatusOverrideGrid : Grid
		{
			public string PeerItemStatus { get; set; } = string.Empty;

			protected override AutomationPeer OnCreateAutomationPeer() => new ItemStatusOverridePeer(this);
		}

		private sealed class ItemStatusOverridePeer(ItemStatusOverrideGrid owner) : FrameworkElementAutomationPeer(owner)
		{
			protected override string GetItemStatusCore() => owner.PeerItemStatus;
		}
#endif
	}
}
