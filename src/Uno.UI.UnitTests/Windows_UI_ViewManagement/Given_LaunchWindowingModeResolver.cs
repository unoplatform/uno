using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Xaml.Core;
using Windows.UI.ViewManagement;

namespace Uno.UI.Tests.Windows_UI_ViewManagement;

[UITestClass]
public class Given_LaunchWindowingModeResolver
{
	private static LaunchWindowingDecision Resolve(ApplicationViewWindowingMode mode, bool isMainWindow = true, bool alreadyApplied = false, bool hasOverlappedPresenter = true)
		=> LaunchWindowingModeResolver.Resolve(mode, isMainWindow, alreadyApplied, hasOverlappedPresenter);

	[TestMethod]
	[DataRow(ApplicationViewWindowingMode.Auto, nameof(LaunchWindowingDecision.Keep))]
	[DataRow(ApplicationViewWindowingMode.PreferredLaunchViewSize, nameof(LaunchWindowingDecision.Keep))]
	[DataRow(ApplicationViewWindowingMode.FullScreen, nameof(LaunchWindowingDecision.FullScreen))]
	[DataRow(ApplicationViewWindowingMode.Maximized, nameof(LaunchWindowingDecision.Maximize))]
	[DataRow(ApplicationViewWindowingMode.CompactOverlay, nameof(LaunchWindowingDecision.CompactOverlayUnsupported))]
	public void When_MainWindowFirstShow_Then_ModeIsResolved(ApplicationViewWindowingMode mode, string expected)
		=> Assert.AreEqual(expected, Resolve(mode).ToString());

	[TestMethod]
	public void When_NotMainWindow_Then_Skipped()
		=> Assert.AreEqual(LaunchWindowingDecision.NotMainWindow, Resolve(ApplicationViewWindowingMode.FullScreen, isMainWindow: false));

	[TestMethod]
	public void When_AlreadyApplied_Then_Skipped()
		=> Assert.AreEqual(LaunchWindowingDecision.AlreadyApplied, Resolve(ApplicationViewWindowingMode.FullScreen, alreadyApplied: true));

	[TestMethod]
	public void When_CustomPresenter_Then_Kept()
		=> Assert.AreEqual(LaunchWindowingDecision.CustomPresenter, Resolve(ApplicationViewWindowingMode.FullScreen, hasOverlappedPresenter: false));

	[TestMethod]
	public void When_NotMainWindowAndAlreadyApplied_Then_NotMainWins()
		=> Assert.AreEqual(LaunchWindowingDecision.NotMainWindow, Resolve(ApplicationViewWindowingMode.Maximized, isMainWindow: false, alreadyApplied: true));
}
