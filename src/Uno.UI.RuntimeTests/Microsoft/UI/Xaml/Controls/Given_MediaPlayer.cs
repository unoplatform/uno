using _MediaPlayer = Windows.Media.Playback.MediaPlayer; // alias to avoid same name root namespace from ios/macos

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.WinAppSDK)]
public class Given_MediaPlayer
{
	[TestMethod]
	public void When_CommandManager_Then_Belongs_To_Its_Player_And_Can_Be_Disabled()
	{
		_MediaPlayer player = new();

		Assert.AreEqual(player, player.CommandManager.MediaPlayer);
		Assert.IsTrue(player.CommandManager.IsEnabled);

		player.CommandManager.IsEnabled = false;

		Assert.IsFalse(player.CommandManager.IsEnabled);
	}
}
