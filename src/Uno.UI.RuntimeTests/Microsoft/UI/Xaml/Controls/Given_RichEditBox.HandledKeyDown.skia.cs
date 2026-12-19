#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// On WinUI a key handled by PreviewKeyDown or by keyboard accelerator processing (which runs before the
// control's own OnKeyDown) neither reaches the control's key handling nor produces text input.
public partial class Given_RichEditBox
{
	[TestMethod]
	[DataRow(VirtualKey.X, false)]
	[DataRow(VirtualKey.Enter, false)]
	[DataRow(VirtualKey.Back, false)]
	[DataRow(VirtualKey.X, true)]
	[DataRow(VirtualKey.Enter, true)]
	[DataRow(VirtualKey.Back, true)]
	public async Task When_Key_Handled_Before_RichEditBox_Then_Document_Unchanged(VirtualKey key, bool handleInPreviewKeyDown)
	{
		var SUT = new RichEditBox();
		SUT.Document.SetText(TextSetOptions.None, "abc");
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
		SUT.Document.Selection.SetRange(3, 3);
		await WindowHelper.WaitForIdle();

		InjectKeyTap(key);
		await WindowHelper.WaitForIdle();

		SUT.Document.GetText(TextGetOptions.None, out var text);
		Assert.AreEqual("abc\r", text);
	}

	[TestMethod]
	public async Task When_ProcessKeyboardAccelerators_Does_Not_Handle_Then_Typed()
	{
		var SUT = new RichEditBox();
		SUT.Document.SetText(TextSetOptions.None, "abc");
		var raised = false;
		SUT.ProcessKeyboardAccelerators += (s, e) => raised = true;
		await UITestHelper.Load(SUT);
		SUT.Focus(FocusState.Keyboard);
		SUT.Document.Selection.SetRange(3, 3);
		await WindowHelper.WaitForIdle();

		InjectKeyTap(VirtualKey.X);
		await WindowHelper.WaitForIdle();

		SUT.Document.GetText(TextGetOptions.None, out var text);
		Assert.IsTrue(raised);
		Assert.AreEqual("abcx\r", text);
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
