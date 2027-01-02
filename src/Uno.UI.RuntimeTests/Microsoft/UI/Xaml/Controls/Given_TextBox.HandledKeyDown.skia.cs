#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// On WinUI a key handled by PreviewKeyDown or by keyboard accelerator processing (which runs before the
// control's own OnKeyDown) neither reaches the control's key handling nor produces text input.
// Skia only: focusing a text control crashes the WinAppSDK test app (https://github.com/unoplatform/uno/issues/27020).
public partial class Given_TextBox
{
	[TestMethod]
	[PlatformSensitive]
	[DataRow(VirtualKey.X, false)]
	[DataRow(VirtualKey.Enter, false)]
	[DataRow(VirtualKey.Back, false)]
	[DataRow(VirtualKey.Delete, false)]
	[DataRow(VirtualKey.X, true)]
	[DataRow(VirtualKey.Enter, true)]
	[DataRow(VirtualKey.Back, true)]
	[DataRow(VirtualKey.Delete, true)]
	public async Task When_Key_Handled_Before_TextBox_Then_Text_Unchanged(VirtualKey key, bool handleInPreviewKeyDown)
	{
		using var _ = new TextBoxFeatureConfigDisposable();

		var SUT = new TextBox { Text = "abc", AcceptsReturn = true };
		if (handleInPreviewKeyDown)
		{
			SUT.PreviewKeyDown += (s, e) => e.Handled |= e.Key == key;
		}
		else
		{
			SUT.ProcessKeyboardAccelerators += (s, e) => e.Handled |= e.Key == key;
		}

		await UITestHelper.Load(SUT);
		SUT.Focus(FocusState.Keyboard);
		SUT.Select(1, 0);
		await WindowHelper.WaitForIdle();

		InjectKeyTap(key);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("abc", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_ProcessKeyboardAccelerators_Does_Not_Handle_Then_Typed()
	{
		using var _ = new TextBoxFeatureConfigDisposable();

		var SUT = new TextBox { Text = "abc" };
		var raised = false;
		SUT.ProcessKeyboardAccelerators += (s, e) => raised = true;
		await UITestHelper.Load(SUT);
		SUT.Focus(FocusState.Keyboard);
		SUT.Select(3, 0);
		await WindowHelper.WaitForIdle();

		InjectKeyTap(VirtualKey.X);
		await WindowHelper.WaitForIdle();

		Assert.IsTrue(raised);
		Assert.AreEqual("abcx", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_Inside_Control_Overriding_OnKeyDown_Then_Typed()
	{
		using var _ = new TextBoxFeatureConfigDisposable();

		var SUT = new TextBox { Text = "abc" };
		var outer = new KeyDownCountingControl { Content = SUT };
		await UITestHelper.Load(outer);
		SUT.Focus(FocusState.Keyboard);
		SUT.Select(3, 0);
		await WindowHelper.WaitForIdle();

		InjectKeyTap(VirtualKey.X);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("abcx", SUT.Text);
		Assert.AreEqual(1, outer.KeyDownCount);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27026")]
	[PlatformSensitive]
	public async Task When_KeyDown_Handler_Raises_Nested_Key_Then_Both_Edit_Text()
	{
		using var _ = new TextBoxFeatureConfigDisposable();

		var SUT = new TextBox();
		await UITestHelper.Load(SUT);
		SUT.Focus(FocusState.Programmatic);

		var nested = false;
		SUT.KeyDown += (_, e) =>
		{
			if (e.Key == VirtualKey.A && !nested)
			{
				nested = true;
				SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.B, VirtualKeyModifiers.None, unicodeKey: 'b'));
			}
		};

		SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.A, VirtualKeyModifiers.None, unicodeKey: 'a'));
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("ba", SUT.Text);
	}

	private sealed partial class KeyDownCountingControl : ContentControl
	{
		public int KeyDownCount { get; private set; }

		protected override void OnKeyDown(KeyRoutedEventArgs args)
		{
			base.OnKeyDown(args);
			KeyDownCount++;
		}
	}

	private static void InjectKeyTap(VirtualKey key)
	{
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("InputInjector.TryCreate() returned null.");
		injector.InjectKeyboardInput(new[]
		{
			new InjectedInputKeyboardInfo { VirtualKey = (ushort)key },
			new InjectedInputKeyboardInfo { VirtualKey = (ushort)key, KeyOptions = InjectedInputKeyOptions.KeyUp },
		});
	}
}
