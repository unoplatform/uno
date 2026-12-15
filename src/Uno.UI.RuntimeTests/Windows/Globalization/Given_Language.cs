using System.Globalization;
using Windows.Globalization;

namespace Uno.UI.RuntimeTests.Tests.Windows_Globalization;

[TestClass]
[RunsOnUIThread]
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
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25451")]
	public void When_CurrentInputMethodLanguageTag_On_Desktop()
	{
		var expected = string.IsNullOrEmpty(CultureInfo.CurrentCulture.Name) ? "en-US" : CultureInfo.CurrentCulture.Name;
		Language.CurrentInputMethodLanguageTag.Should().Be(expected);
		Language.TrySetInputMethodLanguageTag("en-US").Should().BeFalse();
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25451")]
	public void When_CurrentInputMethodLanguageTag_Invariant_Culture()
	{
		var previous = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
			Language.CurrentInputMethodLanguageTag.Should().Be("en-US");
		}
		finally
		{
			CultureInfo.CurrentCulture = previous;
		}
	}
}
