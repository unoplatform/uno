using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextBox
{
	// Measured on native WinUI: the word being typed is flagged once the caret leaves it, not after a pause or when
	// focus moves away, and a word that is already flagged stays flagged while it is edited.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Word_Is_Finished_With_A_Space()
	{
		var SUT = await TypeMisspelledWord();

		Assert.IsFalse(await HasSquiggle(SUT), "the word being typed should have no squiggle yet");

		TypeText(SUT, " ");
		await WindowHelper.WaitForIdle();

		Assert.IsTrue(await HasSquiggle(SUT), "finishing the word with a space should show its squiggle");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Typing_Pauses()
	{
		var SUT = await TypeMisspelledWord();

		await Task.Delay(TimeSpan.FromSeconds(2));
		await WindowHelper.WaitForIdle();

		Assert.IsFalse(await HasSquiggle(SUT), "a pause in typing shouldn't flag the word being typed");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Caret_Leaves_The_Word()
	{
		var SUT = await TypeMisspelledWord();

		SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.Home, VirtualKeyModifiers.None));
		await WindowHelper.WaitForIdle();

		Assert.IsTrue(await HasSquiggle(SUT), "moving the caret away should show the squiggle");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Focus_Leaves_During_The_Word()
	{
		var SUT = await TypeMisspelledWord();

		var other = new Button { Content = "Other" };
		((Panel)SUT.Parent).Children.Add(other);
		await WindowHelper.WaitForIdle();
		other.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		Assert.IsFalse(await HasSquiggle(SUT), "losing focus shouldn't flag the word being typed");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Flagged_Word_Is_Edited()
	{
		var SUT = await TypeMisspelledWord();
		TypeText(SUT, " ");
		await WindowHelper.WaitForIdle();

		SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.Back, VirtualKeyModifiers.None));
		await WindowHelper.WaitForIdle();
		Assert.IsTrue(await HasSquiggle(SUT), "backspacing into a flagged word should keep its squiggle");

		TypeText(SUT, "s");
		await WindowHelper.WaitForIdle();
		Assert.IsTrue(await HasSquiggle(SUT), "typing onto a flagged word should keep its squiggle");
	}

	private static async Task<bool> HasSquiggle(TextBox textBox)
		=> FindTextAndSquiggleRows(await UITestHelper.ScreenShot(textBox)).highestSquiggleRow is not null;

	private static async Task<TextBox> TypeMisspelledWord()
	{
		var SUT = new TextBox
		{
			Width = 300,
			IsSpellCheckEnabled = true,
			Foreground = new SolidColorBrush(Colors.Black),
			Background = new SolidColorBrush(Colors.White),
			BorderThickness = new Thickness(0),
		};

		await UITestHelper.Load(new StackPanel { Children = { SUT } });
		SUT.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		TypeText(SUT, "Test squiggletesttest");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("Test squiggletesttest", SUT.Text);

		return SUT;
	}

	private static void TypeText(TextBox textBox, string text)
	{
		foreach (var c in text)
		{
			textBox.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(textBox, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: c));
		}
	}
}
