using Microsoft.UI.Xaml.Media.Animation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_RepositionThemeTransition
{
	[TestMethod]
	public void When_Created_Then_Staggers()
	{
		RepositionThemeTransition transition = new();

		Assert.IsTrue(transition.IsStaggeringEnabled);
	}
}
