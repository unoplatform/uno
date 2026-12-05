using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.X11;

namespace Uno.UI.Tests.Windows_UI_Xaml_Automation;

/// <summary>
/// Tests for <see cref="AtspiActionMap"/>: AT-SPI actions follow the automation patterns a peer
/// implements, with the default action (index 0) first.
/// </summary>
[UITestClass]
public class Given_AtspiActionMap
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_NoActionPattern_Then_NoAction()
		=> CollectionAssert.AreEqual(new AtspiAction[0], AtspiActionMap.GetActions(invoke: false, toggle: false, expandCollapse: false, select: false));

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_SinglePattern_Then_SingleAction()
	{
		CollectionAssert.AreEqual(new[] { AtspiAction.Click }, AtspiActionMap.GetActions(invoke: true, toggle: false, expandCollapse: false, select: false));
		CollectionAssert.AreEqual(new[] { AtspiAction.Toggle }, AtspiActionMap.GetActions(invoke: false, toggle: true, expandCollapse: false, select: false));
		CollectionAssert.AreEqual(new[] { AtspiAction.ExpandCollapse }, AtspiActionMap.GetActions(invoke: false, toggle: false, expandCollapse: true, select: false));
		CollectionAssert.AreEqual(new[] { AtspiAction.Select }, AtspiActionMap.GetActions(invoke: false, toggle: false, expandCollapse: false, select: true));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_SeveralPatterns_Then_EachIsAnActionInDefaultOrder()
	{
		// SplitButton: the primary part is the default action.
		CollectionAssert.AreEqual(
			new[] { AtspiAction.Click, AtspiAction.ExpandCollapse },
			AtspiActionMap.GetActions(invoke: true, toggle: false, expandCollapse: true, select: false));

		// ToggleSplitButton.
		CollectionAssert.AreEqual(
			new[] { AtspiAction.Toggle, AtspiAction.ExpandCollapse },
			AtspiActionMap.GetActions(invoke: false, toggle: true, expandCollapse: true, select: false));

		// TreeViewItem.
		CollectionAssert.AreEqual(
			new[] { AtspiAction.ExpandCollapse, AtspiAction.Select },
			AtspiActionMap.GetActions(invoke: false, toggle: false, expandCollapse: true, select: true));

		CollectionAssert.AreEqual(
			new[] { AtspiAction.Click, AtspiAction.Toggle, AtspiAction.ExpandCollapse, AtspiAction.Select },
			AtspiActionMap.GetActions(invoke: true, toggle: true, expandCollapse: true, select: true));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24380")]
	public void When_ActionIsNamed_Then_NameIsStable()
	{
		Assert.AreEqual("click", AtspiActionMap.GetName(AtspiAction.Click));
		Assert.AreEqual("toggle", AtspiActionMap.GetName(AtspiAction.Toggle));
		Assert.AreEqual("expand or collapse", AtspiActionMap.GetName(AtspiAction.ExpandCollapse));
		Assert.AreEqual("select", AtspiActionMap.GetName(AtspiAction.Select));
	}
}
