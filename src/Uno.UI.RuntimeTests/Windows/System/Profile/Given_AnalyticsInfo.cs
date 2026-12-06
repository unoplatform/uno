using Windows.System.Profile;

namespace Uno.UI.RuntimeTests.Tests.Windows_System_Profile;

[TestClass]
public class Given_AnalyticsInfo
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27147")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaMacOS | RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaFrameBuffer | RuntimeTestPlatforms.SkiaWayland)]
	public void When_Desktop_Host_DeviceForm_Is_Desktop()
	{
		Assert.AreEqual("Desktop", AnalyticsInfo.DeviceForm);
	}
}
