#nullable enable
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI.Core;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.Tests.Windows_UI_Input;

[UITestClass]
public class Given_InputInjector_KeyboardTarget
{
	[TestMethod]
	public void When_Original_Window_Closed_Then_Keys_Go_To_Shown_Window()
		=> InputInjectorTestThread.Run(() =>
		{
			var closed = Register(isVisible: false);
			var shown = Register(isVisible: true);

			Assert.AreSame(shown, InputInjector.ResolveKeyboardTarget(closed));
		});

	[TestMethod]
	public void When_No_Window_Active_Then_Shown_Original_Is_Kept()
		=> InputInjectorTestThread.Run(() =>
		{
			var original = Register(isVisible: true);
			Register(isVisible: true);

			Assert.AreSame(original, InputInjector.ResolveKeyboardTarget(original));
		});

	[TestMethod]
	public void When_A_Window_Is_Active_Then_It_Wins()
		=> InputInjectorTestThread.Run(() =>
		{
			var original = Register(isVisible: true);
			var active = Register(isVisible: true, isActive: true);

			Assert.AreSame(active, InputInjector.ResolveKeyboardTarget(original));
		});

	[TestMethod]
	public void When_No_Window_Shown_Then_Original_Is_Kept()
		=> InputInjectorTestThread.Run(() =>
		{
			var original = Register(isVisible: false);
			Register(isVisible: false);

			Assert.AreSame(original, InputInjector.ResolveKeyboardTarget(original));
		});

	private static FakeTarget Register(bool isVisible, bool isActive = false)
	{
		var target = new FakeTarget(isVisible, isActive);
		InputInjector.SetTargetForCurrentThread(target);
		return target;
	}

	private sealed class FakeTarget(bool isVisible, bool isActive) : IInputInjectorTarget
	{
		public bool IsActive => isActive;

		public bool IsVisible => isVisible;

		public void InjectPointerAdded(PointerEventArgs args) { }

		public void InjectPointerUpdated(PointerEventArgs args) { }

		public void InjectPointerRemoved(PointerEventArgs args) { }

		public void InjectKeyDown(KeyEventArgs args) { }

		public void InjectKeyUp(KeyEventArgs args) { }
	}
}
