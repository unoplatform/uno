using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.X11;
using Windows.UI.Input;
using PointerUpdateKind = Microsoft.UI.Input.PointerUpdateKind;

namespace Uno.UI.Tests.Windows_UI_Input;

/// <summary>
/// Tests for <see cref="X11PointerButtons"/>, the button state used when the X server has no XInput 2.
/// </summary>
[UITestClass]
public class Given_X11PointerButtons
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28110")]
	[DataRow(X11PointerButtons.LEFT, PointerUpdateKind.LeftButtonPressed, PointerUpdateKind.LeftButtonReleased)]
	[DataRow(X11PointerButtons.MIDDLE, PointerUpdateKind.MiddleButtonPressed, PointerUpdateKind.MiddleButtonReleased)]
	[DataRow(X11PointerButtons.RIGHT, PointerUpdateKind.RightButtonPressed, PointerUpdateKind.RightButtonReleased)]
	[DataRow(X11PointerButtons.XButton1, PointerUpdateKind.XButton1Pressed, PointerUpdateKind.XButton1Released)]
	[DataRow(X11PointerButtons.XButton2, PointerUpdateKind.XButton2Pressed, PointerUpdateKind.XButton2Released)]
	public void When_ButtonClicked_Then_UpdateKindMatches(int button, PointerUpdateKind pressedKind, PointerUpdateKind releasedKind)
	{
		var idle = X11PointerButtons.CreateMouseProperties(0);

		var mask = X11PointerButtons.Press(0, button);
		var pressed = X11PointerButtons.CreateMouseProperties(mask).SetUpdateKindFromPrevious(idle);

		mask = X11PointerButtons.Release(mask, button);
		var released = X11PointerButtons.CreateMouseProperties(mask).SetUpdateKindFromPrevious(pressed);

		Assert.AreEqual(pressedKind, pressed.PointerUpdateKind);
		Assert.IsTrue(pressed.HasPressedButton);
		Assert.AreEqual(releasedKind, released.PointerUpdateKind);
		Assert.IsFalse(released.HasPressedButton);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28110")]
	public void When_OtherButtonReleased_Then_XButtonStaysPressed()
	{
		var mask = X11PointerButtons.Press(0, X11PointerButtons.XButton1);
		mask = X11PointerButtons.Press(mask, X11PointerButtons.LEFT);
		mask = X11PointerButtons.Release(mask, X11PointerButtons.LEFT);

		var properties = X11PointerButtons.CreateMouseProperties(mask);

		Assert.IsTrue(properties.IsXButton1Pressed);
		Assert.IsFalse(properties.IsLeftButtonPressed);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28110")]
	public void When_Scrolled_Then_NoButtonIsPressed()
	{
		// The release of a scroll button is ignored, so its bit stays set.
		var mask = X11PointerButtons.Press(0, X11PointerButtons.SCROLL_DOWN);

		Assert.IsFalse(X11PointerButtons.CreateMouseProperties(mask).HasPressedButton);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28110")]
	public void When_NoButtonPressed_Then_MouseIsPrimaryAndInRange()
	{
		var properties = X11PointerButtons.CreateMouseProperties(0);

		Assert.IsTrue(properties.IsPrimary);
		Assert.IsTrue(properties.IsInRange);
	}
}
