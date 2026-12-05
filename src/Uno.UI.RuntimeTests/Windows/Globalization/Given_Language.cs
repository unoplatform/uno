using System.Globalization;
using Windows.Globalization;

namespace Uno.UI.RuntimeTests.Tests.Windows_Globalization;

[TestClass]
[RunsOnUIThread]
public class Given_Language
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25451")]
	public void When_CurrentInputMethodLanguageTag()
	{
		Language.CurrentInputMethodLanguageTag.Should().NotBeNull();
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaDesktop)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25451")]
	public void When_CurrentInputMethodLanguageTag_On_Desktop()
	{
		Language.CurrentInputMethodLanguageTag.Should().Be(CultureInfo.CurrentCulture.Name);
		Language.TrySetInputMethodLanguageTag("en-US").Should().BeFalse();
	}
}
