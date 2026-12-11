#nullable enable

using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Data;

/// <summary>
/// x:Bind paths through members that a lookup by name on the runtime type of their source does not find.
/// </summary>
[TestClass]
[RunsOnUIThread]
[PlatformSensitive] // What can be looked up by name at runtime depends on the target: NativeAOT trims metadata.
public class Given_XBind_InterfaceMembers
{
	private const string NativeAotIssue = "https://github.com/unoplatform/uno/issues/27233";
	private const string InterfaceMemberIssue = "https://github.com/unoplatform/uno/issues/22223";

	[TestMethod]
	[GitHubWorkItem(InterfaceMemberIssue)]
	public async Task When_Count_Of_Array()
	{
		var vm = new XBindInterfaceMembersViewModel(new XBindExplicitlyNamed("first"));
		var sut = new XBind_InterfaceMembers(vm);

		try
		{
			await UITestHelper.Load(sut);

			Assert.AreEqual("2", sut.CountText.Text);
			Assert.AreEqual("2 items", sut.CountFunctionText.Text);

			vm.Items = new[] { "first", "second", "third" };
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual("3", sut.CountText.Text);
			Assert.AreEqual("3 items", sut.CountFunctionText.Text);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem(NativeAotIssue)]
	[GitHubWorkItem(InterfaceMemberIssue)]
	public async Task When_Explicit_Member()
	{
		var named = new XBindExplicitlyNamed("first");
		var sut = new XBind_InterfaceMembers(new XBindInterfaceMembersViewModel(named));

		try
		{
			await UITestHelper.Load(sut);

			Assert.AreEqual("first", sut.TitleText.Text);

			named.SetTitle("renamed");
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual("renamed", sut.TitleText.Text);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem(NativeAotIssue)]
	[GitHubWorkItem(InterfaceMemberIssue)]
	public async Task When_Explicit_Member_In_DataTemplate()
	{
		var named = new XBindExplicitlyNamed("first");
		var sut = new XBind_InterfaceMembers(new XBindInterfaceMembersViewModel(named));

		try
		{
			await UITestHelper.Load(sut);

			var text = sut.TemplatedHost.FindVisualChildByType<TextBlock>();

			Assert.AreEqual("first", text.Text);

			named.SetTitle("renamed");
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual("renamed", text.Text);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem(NativeAotIssue)]
	[GitHubWorkItem(InterfaceMemberIssue)]
	public async Task When_Explicit_Member_TwoWay()
	{
		var named = new XBindExplicitlyNamed("first");
		IXBindNamed source = named;
		source.Level = 3;

		var sut = new XBind_InterfaceMembers(new XBindInterfaceMembersViewModel(named));

		try
		{
			await UITestHelper.Load(sut);

			Assert.AreEqual(3, sut.LevelSlider.Value);

			sut.LevelSlider.Value = 7;
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(7, source.Level);

			source.Level = 5;
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(5, sut.LevelSlider.Value);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem(NativeAotIssue)]
	[GitHubWorkItem(InterfaceMemberIssue)]
	public async Task When_Explicit_Member_Leads_To_Another()
	{
		var named = new XBindExplicitlyNamed("first", new XBindExplicitlyNamed("child"));
		var sut = new XBind_InterfaceMembers(new XBindInterfaceMembersViewModel(named));

		try
		{
			await UITestHelper.Load(sut);

			Assert.AreEqual("child", sut.ChildTitleText.Text);

			named.SetChild(new XBindExplicitlyNamed("replaced"));
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual("replaced", sut.ChildTitleText.Text);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}
}
