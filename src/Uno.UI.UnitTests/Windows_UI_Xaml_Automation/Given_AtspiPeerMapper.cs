using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.X11;

namespace Uno.UI.Tests.Windows_UI_Xaml_Automation;

/// <summary>
/// Tests for <see cref="AtspiPeerMapper"/>, which maps a WinUI automation peer onto the node the
/// X11 AT-SPI bridge publishes.
/// </summary>
[UITestClass]
public class Given_AtspiPeerMapper
{
	[TestInitialize]
	public void Init() => UnitTestsApp.App.EnsureApplication();

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_RadioButton_Then_SelectionIsPublishedAsChecked()
	{
		var node = CreateNode(new RadioButton { IsChecked = true });

		Assert.AreEqual(44u, node.Role); // ATSPI_ROLE_RADIO_BUTTON
		Assert.IsTrue(node.HasToggle);
		Assert.IsTrue(node.Checked);
		Assert.IsFalse(node.Selectable);
		Assert.IsFalse(node.Selected);
		CollectionAssert.AreEqual(new[] { AtspiAction.Select }, ToArray(node));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_RadioButtonSelectionChanges_Then_CheckedFollows()
	{
		var node = CreateNode(new RadioButton());
		Assert.IsFalse(node.Checked);

		Assert.AreEqual("checked", AtspiPeerMapper.ApplySelected(node, true));
		Assert.IsTrue(node.Checked);
		Assert.IsFalse(node.Selected);

		Assert.AreEqual("checked", AtspiPeerMapper.ApplySelected(node, false));
		Assert.IsFalse(node.Checked);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_ListItemSelectionChanges_Then_SelectedFollows()
	{
		var node = CreateNode(new ListViewItem());
		Assert.IsTrue(node.Selectable);
		CollectionAssert.AreEqual(new[] { AtspiAction.Select }, ToArray(node));

		Assert.AreEqual("selected", AtspiPeerMapper.ApplySelected(node, true));
		Assert.IsTrue(node.Selected);
		Assert.IsFalse(node.Checked);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_InvokablePeer_Then_ActionIsClick()
	{
		CollectionAssert.AreEqual(new[] { AtspiAction.Click }, ToArray(CreateNode(new Button())));

		// A link is not a push button, but its Invoke pattern still makes it actionable.
		var link = CreateNode(new HyperlinkButton());
		Assert.AreEqual(88u, link.Role); // ATSPI_ROLE_LINK
		CollectionAssert.AreEqual(new[] { AtspiAction.Click }, ToArray(link));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_TogglePeer_Then_ActionIsToggle()
	{
		var checkBox = CreateNode(new CheckBox { IsChecked = true });
		Assert.IsTrue(checkBox.Checked);
		CollectionAssert.AreEqual(new[] { AtspiAction.Toggle }, ToArray(checkBox));

		var toggleButton = CreateNode(new ToggleButton());
		Assert.AreEqual(AtspiRoleMap.ToggleButtonRoleId, toggleButton.Role);
		CollectionAssert.AreEqual(new[] { AtspiAction.Toggle }, ToArray(toggleButton));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_PeerHasNoActionPattern_Then_NoAction()
		=> Assert.AreEqual(0, CreateNode(new TextBlock { Text = "Label" }).Actions.Count);

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_ComboBoxItem_Then_NameFollowsItemAutomationPeer()
	{
		var named = new ComboBoxItem { Content = "ignored" };
		AutomationProperties.SetName(named, "Durian");

		var comboBox = new ComboBox();
		comboBox.Items.Add("Apple");
		comboBox.Items.Add(new ComboBoxItem { Content = "Banana" });
		comboBox.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = "Cherry" } });
		comboBox.Items.Add(named);
		comboBox.Items.Add(42);
		comboBox.Items.Add(new ComboBoxItem());

		Assert.AreEqual("Apple", AtspiPeerMapper.GetComboBoxItemName(comboBox, comboBox.Items[0], 0));
		Assert.AreEqual("Banana", AtspiPeerMapper.GetComboBoxItemName(comboBox, comboBox.Items[1], 1));
		// UIElement content is named by its text, not its type name.
		Assert.AreEqual("Cherry", AtspiPeerMapper.GetComboBoxItemName(comboBox, comboBox.Items[2], 2));
		Assert.AreEqual("Durian", AtspiPeerMapper.GetComboBoxItemName(comboBox, comboBox.Items[3], 3));
		Assert.AreEqual("42", AtspiPeerMapper.GetComboBoxItemName(comboBox, comboBox.Items[4], 4));
		// No invented, unlocalized "item N" name.
		Assert.AreEqual(string.Empty, AtspiPeerMapper.GetComboBoxItemName(comboBox, comboBox.Items[5], 5));
	}

	private static AtspiNode CreateNode(Microsoft.UI.Xaml.UIElement element)
	{
		var peer = FrameworkElementAutomationPeer.CreatePeerForElement(element);
		var node = new AtspiNode { Path = "/test" };
		(node.Role, node.RoleName) = AtspiPeerMapper.GetRole(peer);
		AtspiPeerMapper.PopulateNode(node, peer);
		return node;
	}

	private static AtspiAction[] ToArray(AtspiNode node) => [.. node.Actions];
}
