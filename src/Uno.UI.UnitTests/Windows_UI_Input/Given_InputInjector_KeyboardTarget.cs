#nullable enable
using System;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI.Core;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.Tests.Windows_UI_Input;

[UITestClass]
public class Given_InputInjector_KeyboardTarget
{
	[TestMethod]
	public void When_Original_Window_Closed_Then_Keys_Go_To_Shown_Window()
		=> RunOnFreshThread(() =>
		{
			var closed = Register(isVisible: false);
			var shown = Register(isVisible: true);

			Assert.AreSame(shown, InputInjector.ResolveKeyboardTarget(closed));
		});

	[TestMethod]
	public void When_No_Window_Active_Then_Shown_Original_Is_Kept()
		=> RunOnFreshThread(() =>
		{
			var original = Register(isVisible: true);
			Register(isVisible: true);

			Assert.AreSame(original, InputInjector.ResolveKeyboardTarget(original));
		});

	[TestMethod]
	public void When_A_Window_Is_Active_Then_It_Wins()
		=> RunOnFreshThread(() =>
		{
			var original = Register(isVisible: true);
			var active = Register(isVisible: true, isActive: true);

			Assert.AreSame(active, InputInjector.ResolveKeyboardTarget(original));
		});

	[TestMethod]
	public void When_No_Window_Shown_Then_Original_Is_Kept()
		=> RunOnFreshThread(() =>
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

	// Targets are registered per thread, so a fresh thread starts from an empty list.
	private static void RunOnFreshThread(Action test)
	{
		Exception? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				test();
			}
			catch (Exception e)
			{
				failure = e;
			}
		});
		thread.Start();
		thread.Join();

		if (failure is not null)
		{
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
		}
	}

	private sealed class FakeTarget(bool isVisible, bool isActive) : IInputInjectorTarget
	{
		public bool IsActive => isActive;

		public bool IsVisible => isVisible;

		public Windows.Foundation.Size GetInjectionBounds(object? relativeRoot) => default;

		public void InjectPointerAdded(PointerEventArgs args) { }

		public void InjectPointerUpdated(PointerEventArgs args) { }

		public void InjectPointerRemoved(PointerEventArgs args) { }

		public void InjectKeyDown(KeyEventArgs args) { }

		public void InjectKeyUp(KeyEventArgs args) { }
	}
}
