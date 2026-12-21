using Microsoft.UI.Xaml.Media.Animation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_ContentThemeTransition
{
	[TestMethod]
	public void When_Created_Then_Slides_Up()
	{
		ContentThemeTransition transition = new();

		Assert.AreEqual(0d, transition.HorizontalOffset);
		Assert.AreEqual(28d, transition.VerticalOffset);
	}
}
