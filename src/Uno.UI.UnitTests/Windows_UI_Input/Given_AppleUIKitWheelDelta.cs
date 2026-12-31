#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime.AppleUIKit;

namespace Uno.UI.Tests.Windows_UI_Input;

/// <summary>
/// UIKit reports a scroll as the translation of the content; WinUI as a wheel rotation, positive up and right.
/// </summary>
[TestClass]
public class Given_AppleUIKitWheelDelta
{
	[TestMethod]
	[DataRow(0, 10, 10, false, DisplayName = "Content moves down: wheel up")]
	[DataRow(0, -10, -10, false, DisplayName = "Content moves up: wheel down")]
	[DataRow(-10, 0, 10, true, DisplayName = "Content moves left: wheel right")]
	[DataRow(10, 0, -10, true, DisplayName = "Content moves right: wheel left")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Translated_Then_Scrolls_Like_UIScrollView(double x, double y, int expectedDelta, bool expectedHorizontal)
	{
		Assert.AreEqual((expectedDelta, expectedHorizontal), AppleUIKitWheelDelta.FromTranslation(x, y, isReversed: false));
		Assert.AreEqual((-expectedDelta, expectedHorizontal), AppleUIKitWheelDelta.FromTranslation(x, y, isReversed: true));
	}

	[TestMethod]
	[DataRow(10, 10, false)]
	[DataRow(14, 10, false)]
	[DataRow(16, 10, true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Diagonal_Then_Dominant_Axis(double x, double y, bool expectedHorizontal)
		=> Assert.AreEqual(expectedHorizontal, AppleUIKitWheelDelta.FromTranslation(x, y, isReversed: false).IsHorizontal);

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4091")]
	public void When_Fractional_Then_Rounded()
		=> Assert.AreEqual((-36, false), AppleUIKitWheelDelta.FromTranslation(0, -35.99, isReversed: false));
}
