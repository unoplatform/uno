#nullable enable

using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextBox
{
	// CharacterCasing cases only text that is entered. Text an app sets keeps its case, as measured on WinUI.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Text_Set_From_Code_Keeps_Its_Case()
	{
		var SUT = new TextBox { Width = 300, CharacterCasing = CharacterCasing.Upper };
		var textChanging = new List<string>();
		SUT.TextChanging += (s, e) => textChanging.Add(s.Text);
		WindowHelper.WindowContent = SUT;
		await WindowHelper.WaitForLoaded(SUT);

		SUT.Text = "abc Def";
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("abc Def", SUT.Text);
		CollectionAssert.AreEqual(new[] { "abc Def" }, textChanging);

		SUT.Select(SUT.Text.Length, 0);
		SUT.SelectedText = " ghi";
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("abc Def ghi", SUT.Text);

		SUT.CharacterCasing = CharacterCasing.Lower;
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("abc Def ghi", SUT.Text, "the text already there keeps its case");

		SUT.Text = "ABC";
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("ABC", SUT.Text);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Bound_Text_Keeps_Its_Case()
	{
		var source = new TextBox { Text = "abc" };
		var SUT = (TextBox)XamlReader.Load("<TextBox xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' CharacterCasing='Upper' Text='xaml text' />");
		var panel = new StackPanel { Children = { source, SUT } };
		WindowHelper.WindowContent = panel;
		await WindowHelper.WaitForLoaded(SUT);
		Assert.AreEqual("xaml text", SUT.Text);

		SUT.SetBinding(TextBox.TextProperty, new Binding { Source = source, Path = new PropertyPath("Text"), Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("abc", SUT.Text);

		source.Text = "xyz";
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("xyz", SUT.Text);
		Assert.AreEqual("xyz", source.Text, "the binding source gets the text back as it was");
	}
}
