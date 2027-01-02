using Windows.System.Profile;

namespace Uno.UI.RuntimeTests.Tests.Windows_System_Profile;

[TestClass]
public class Given_AnalyticsInfo
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27147")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.FrameBuffer | RuntimeTestPlatforms.Wayland)]
	public void When_Desktop_Host_DeviceForm_Is_Desktop()
	{
		Assert.AreEqual("Desktop", AnalyticsInfo.DeviceForm);
	}
}
