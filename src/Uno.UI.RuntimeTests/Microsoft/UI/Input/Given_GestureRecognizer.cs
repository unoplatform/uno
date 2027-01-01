#if HAS_UNO
using System.Runtime.InteropServices;
using Microsoft.UI.Input;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Input;

[TestClass]
public class Given_GestureRecognizer
{
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/19162")]
	public void When_Win32_Then_MultiTap_Window_Is_System_DoubleClickTime()
		=> Assert.AreEqual(GetDoubleClickTime() * 1000UL, GestureRecognizer.ResolvedMultiTapMaxDelayMicroseconds);

	[DllImport("user32.dll")]
	private static extern uint GetDoubleClickTime();
}
#endif
