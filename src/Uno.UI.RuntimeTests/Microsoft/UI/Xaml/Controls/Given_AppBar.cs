using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_AppBar
{
	private const int TransitionTimeout = 5000;

	[TestMethod]
	public async Task When_IsOpen_Changes_Then_Events_Follow_The_Transition()
	{
		var (appBar, log) = await LoadWithLogAsync();

		appBar.IsOpen = true;
		log.Add("set");
		await TestServices.WindowHelper.WaitFor(() => log.Contains("Opened"), TransitionTimeout);

		appBar.IsOpen = false;
		log.Add("set");
		await TestServices.WindowHelper.WaitFor(() => log.Contains("Closed"), TransitionTimeout);

		Assert.AreEqual("Opening,set,state,Opened,Closing,set,state,Closed", string.Join(",", log));
	}

	[TestMethod]
	public async Task When_Closed_While_Opening_Then_Opened_Is_Not_Raised()
	{
		var (appBar, log) = await LoadWithLogAsync();

		appBar.IsOpen = true;
		appBar.IsOpen = false;
		await TestServices.WindowHelper.WaitFor(() => log.Contains("Closed"), TransitionTimeout);
		await Task.Delay(500);

		Assert.AreEqual("Opening,Closing,state,Closed", string.Join(",", log));
	}

	[TestMethod]
	public async Task When_Reopened_In_Closed_Then_Opened_Is_Not_Raised_Again()
	{
		var (appBar, log) = await LoadWithLogAsync();

		appBar.IsOpen = true;
		await TestServices.WindowHelper.WaitFor(() => log.Contains("Opened"), TransitionTimeout);
		log.Clear();

		appBar.Closed += (_, _) => appBar.IsOpen = true;
		appBar.IsOpen = false;
		await TestServices.WindowHelper.WaitFor(() => log.Count(e => e == "state") == 2, TransitionTimeout);
		await Task.Delay(500);

		// AppBar::OnDisplayModesStateChanged resets m_isChangingOpenedState after raising Closed, which also
		// drops the flag the reopening has just set.
		Assert.IsTrue(appBar.IsOpen);
		Assert.AreEqual("Closing,state,Closed,Opening,state", string.Join(",", log));
	}

	private static async Task<(AppBar appBar, List<string> log)> LoadWithLogAsync()
	{
		var appBar = new AppBar { Content = new Border { Height = 100 }, VerticalAlignment = VerticalAlignment.Top };
		TestServices.WindowHelper.WindowContent = new Grid { Children = { appBar } };
		await TestServices.WindowHelper.WaitForLoaded(appBar);
		await TestServices.WindowHelper.WaitForIdle();

		List<string> log = new();
		var layoutRoot = (FrameworkElement)VisualTreeHelper.GetChild(appBar, 0);
		VisualStateManager.GetVisualStateGroups(layoutRoot).Single(g => g.Name == "DisplayModeStates").CurrentStateChanged += (_, _) => log.Add("state");
		appBar.Opening += (_, _) => log.Add("Opening");
		appBar.Opened += (_, _) => log.Add("Opened");
		appBar.Closing += (_, _) => log.Add("Closing");
		appBar.Closed += (_, _) => log.Add("Closed");
		return (appBar, log);
	}

	// Everything below asserts on members of the port itself - AppBar.XcpRound, Popup.IsSubMenu
	// and the private storyboard fields. Native WinUI exposes none of them, so these tests
	// only compile and run against Uno.
#if HAS_UNO
	[TestMethod]
	public async Task When_Template_Applied_Then_Overlay_Storyboards_Are_Resolved()
	{
		var appBar = new AppBar();

		TestServices.WindowHelper.WindowContent = appBar;
		await TestServices.WindowHelper.WaitForLoaded(appBar);
		await TestServices.WindowHelper.WaitForIdle();

		// The animations are x:Key'd entries of LayoutRoot.Resources rather than named template
		// parts, so only a resource lookup finds them. Read back the fields the port assigns.
		Assert.IsNotNull(GetStoryboard(appBar, "m_overlayOpeningStoryboard"), "OverlayOpeningAnimation was not resolved.");
		Assert.IsNotNull(GetStoryboard(appBar, "m_overlayClosingStoryboard"), "OverlayClosingAnimation was not resolved.");
	}

	[TestMethod]
	public void When_XcpRound_Then_Halves_Round_Up()
	{
		// XcpRound is floor(x + 0.5), so halves always go up - unlike Math.Round, which
		// rounds them to even, and unlike MidpointRounding.AwayFromZero on negatives.
		Assert.AreEqual(1d, AppBar.XcpRound(0.5));
		Assert.AreEqual(2d, AppBar.XcpRound(1.5));
		Assert.AreEqual(3d, AppBar.XcpRound(2.5));
		Assert.AreEqual(0d, AppBar.XcpRound(-0.5));
		Assert.AreEqual(-1d, AppBar.XcpRound(-1.5));
		Assert.AreEqual(-2d, AppBar.XcpRound(-2.5));
	}

	[TestMethod]
	public void When_Popup_Is_SubMenu_Then_It_Counts_As_LightDismiss()
	{
		var popup = new Popup { IsLightDismissEnabled = false };

		Assert.IsFalse(popup.IsSelfOrAncestorLightDismiss());

		popup.IsSubMenu = true;

		// A sub-menu popup is always hosted by a light-dismiss parent menu, so the AppBar
		// must not build a second, competing light-dismiss layer inside it.
		Assert.IsTrue(popup.IsSelfOrAncestorLightDismiss());
	}

	private static Storyboard GetStoryboard(AppBar appBar, string fieldName)
	{
		var field = typeof(AppBar).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.IsNotNull(field, $"{fieldName} no longer exists on AppBar.");
		return (Storyboard)field.GetValue(appBar);
	}
#endif
}
