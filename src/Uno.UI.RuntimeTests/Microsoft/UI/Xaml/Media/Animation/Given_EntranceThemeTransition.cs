using Microsoft.UI.Xaml.Media.Animation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_EntranceThemeTransition
{
	[TestMethod]
	public void When_Created_Then_Slides_Up_Without_Stagger()
	{
		EntranceThemeTransition transition = new();

		Assert.AreEqual(0d, transition.FromHorizontalOffset);
		Assert.AreEqual(28d, transition.FromVerticalOffset);
		Assert.IsFalse(transition.IsStaggeringEnabled);
	}
}
