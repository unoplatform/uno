#nullable enable
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

[TestClass]
[RunsOnUIThread]
public class Given_xUid
{
	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/17727")]
	public void When_xUid()
	{
		var SUT = new When_xUid();

		TestServices.WindowHelper.WindowContent = SUT;

		Assert.AreEqual("en-US Value for When_xUid", SUT.defaultResolver.Text);
		Assert.AreEqual("en-US Value for When_xUid_Explicit in TopLevelNamedRuntimeTests", SUT.namedResolver.Text);
		Assert.AreEqual("en-US Value for SomePrefix/When_xUid_With_Prefix", SUT.defaultResolverWithPrefix.Text);
		Assert.AreEqual(new Uri("https://platform.uno/"), SUT.hyperlinkWithNavigateUri.NavigateUri);
		Assert.AreEqual("en-US Value for When_xUid_NavigateUri.Content", SUT.hyperlinkWithNavigateUri.Content);

		// resw entries override XAML literals for any property type, matching WinUI behavior
		// (WinUI: ObjectWriter::InitiatePropertyReplacementIfNeeded replaces the XAML write).
		Assert.AreEqual(new Uri("https://platform.uno/override/"), SUT.hyperlinkWithNavigateUriOverride.NavigateUri);
		Assert.AreEqual("en-US Value for When_xUid_NavigateUri_Override.Content", SUT.hyperlinkWithNavigateUriOverride.Content);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI doesn't resolve an x:Uid containing dots.
	public void When_xUid_Dotted()
	{
		var SUT = new When_xUid_Dotted();

		Assert.AreEqual(new Uri("https://platform.uno/dotted/"), SUT.hyperlink.NavigateUri);
		Assert.AreEqual("en-US Value for When_xUid_Dotted.Inner.Content", SUT.hyperlink.Content);
	}

	[TestMethod]
	[PlatformSensitive]
	public void When_xUid_On_Root()
	{
		var SUT = new When_xUid_On_Root();
		Assert.AreEqual("en-US Value for When_xUid_Root.Title", SUT.Title);
	}
}
