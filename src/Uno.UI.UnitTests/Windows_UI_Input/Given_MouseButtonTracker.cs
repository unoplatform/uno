#nullable enable

using System.Linq;
using Microsoft.UI.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.AppleUIKit;

namespace Uno.UI.Tests.Windows_UI_Input;

/// <summary>
/// The masks are the ones UIKit reports for a real button sequence, including its late updates on release.
/// </summary>
[TestClass]
public class Given_MouseButtonTracker
{
	private const ulong Left = 1 << 0;
	private const ulong Right = 1 << 1;
	private const ulong Middle = 1 << 2;
	private const ulong XButton1 = 1 << 3;
	private const ulong XButton2 = 1 << 4;

	private readonly MouseButtonTracker _tracker = new();

	[TestMethod]
	[DataRow(Left, PointerUpdateKind.LeftButtonPressed, PointerUpdateKind.LeftButtonReleased)]
	[DataRow(Right, PointerUpdateKind.RightButtonPressed, PointerUpdateKind.RightButtonReleased)]
	[DataRow(Middle, PointerUpdateKind.MiddleButtonPressed, PointerUpdateKind.MiddleButtonReleased)]
	[DataRow(XButton1, PointerUpdateKind.XButton1Pressed, PointerUpdateKind.XButton1Released)]
	[DataRow(XButton2, PointerUpdateKind.XButton2Pressed, PointerUpdateKind.XButton2Released)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Click_With_Stale_Mask_On_Release(ulong button, PointerUpdateKind pressed, PointerUpdateKind released)
	{
		AssertChanges(_tracker.OnContact(button), new MouseButtonChange(MouseButtonAction.Press, button, pressed));
		Assert.IsTrue(_tracker.IsInContact);

		AssertChanges(_tracker.OnContactEnded(button), new MouseButtonChange(MouseButtonAction.Release, 0, released));
		Assert.IsFalse(_tracker.IsInContact);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Click_With_Empty_Mask()
	{
		AssertChanges(_tracker.OnContact(0), new MouseButtonChange(MouseButtonAction.Press, Left, PointerUpdateKind.LeftButtonPressed));
		AssertChanges(_tracker.OnContact(0), new MouseButtonChange(MouseButtonAction.Move, Left, PointerUpdateKind.Other));
		AssertChanges(_tracker.OnContactEnded(0), new MouseButtonChange(MouseButtonAction.Release, 0, PointerUpdateKind.LeftButtonReleased));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Drag_Then_Buttons_Are_Kept()
	{
		_tracker.OnContact(Left);

		AssertChanges(_tracker.OnContact(Left), new MouseButtonChange(MouseButtonAction.Move, Left, PointerUpdateKind.Other));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Second_Button_Then_Raised_As_Move()
	{
		_tracker.OnContact(Left);

		AssertChanges(_tracker.OnContact(Left | Right), new MouseButtonChange(MouseButtonAction.Move, Left | Right, PointerUpdateKind.RightButtonPressed));
		AssertChanges(_tracker.OnContact(Right), new MouseButtonChange(MouseButtonAction.Move, Right, PointerUpdateKind.LeftButtonReleased));
		AssertChanges(_tracker.OnContactEnded(Right), new MouseButtonChange(MouseButtonAction.Release, 0, PointerUpdateKind.RightButtonReleased));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_First_Button_Release_Only_Seen_On_End()
	{
		_tracker.OnContact(Left);
		_tracker.OnContact(Left | Right);

		AssertChanges(
			_tracker.OnContactEnded(Right),
			new MouseButtonChange(MouseButtonAction.Move, Right, PointerUpdateKind.LeftButtonReleased),
			new MouseButtonChange(MouseButtonAction.Release, 0, PointerUpdateKind.RightButtonReleased));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Buttons_Change_Together_Then_One_Change_Per_Button()
	{
		AssertChanges(
			_tracker.OnContact(Left | Right),
			new MouseButtonChange(MouseButtonAction.Press, Left, PointerUpdateKind.LeftButtonPressed),
			new MouseButtonChange(MouseButtonAction.Move, Left | Right, PointerUpdateKind.RightButtonPressed));

		AssertChanges(
			_tracker.OnContactEnded(Left | Right),
			new MouseButtonChange(MouseButtonAction.Move, Right, PointerUpdateKind.LeftButtonReleased),
			new MouseButtonChange(MouseButtonAction.Release, 0, PointerUpdateKind.RightButtonReleased));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Button_Swapped_Then_Contact_Is_Kept()
	{
		_tracker.OnContact(Left);

		AssertChanges(
			_tracker.OnContact(Right),
			new MouseButtonChange(MouseButtonAction.Move, Left | Right, PointerUpdateKind.RightButtonPressed),
			new MouseButtonChange(MouseButtonAction.Move, Right, PointerUpdateKind.LeftButtonReleased));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Reset_Then_Late_End_Is_Ignored()
	{
		_tracker.OnContact(Left);
		_tracker.Reset();

		Assert.IsFalse(_tracker.IsInContact);
		AssertChanges(_tracker.OnContactEnded(Left));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Unknown_Button_Then_Contact_Without_Button_Is_Not_Raised()
	{
		const ulong sixthButton = 1 << 5;

		AssertChanges(_tracker.OnContact(sixthButton));
		Assert.IsFalse(_tracker.IsInContact);
		AssertChanges(_tracker.OnContactEnded(sixthButton));
	}

	private static void AssertChanges(System.Collections.Generic.IReadOnlyList<MouseButtonChange> actual, params MouseButtonChange[] expected)
		=> CollectionAssert.AreEqual(expected, actual.ToArray());
}
