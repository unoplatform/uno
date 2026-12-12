using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;
using Windows.UI.ViewManagement;

namespace Uno.UI.Tests.Windows_UI_ViewManagement
{
	[UITestClass]
	public class Given_ApplicationView
	{
		private const string ModeKey = "__Uno.PreferredLaunchWindowingMode";

		private object _originalMode;

		[TestInitialize]
		public void Init() => ApplicationData.Current.LocalSettings.Values.TryGetValue(ModeKey, out _originalMode);

		[TestCleanup]
		public void Cleanup()
		{
			if (_originalMode is null)
			{
				ApplicationData.Current.LocalSettings.Values.Remove(ModeKey);
			}
			else
			{
				ApplicationData.Current.LocalSettings.Values[ModeKey] = _originalMode;
			}
		}

		[TestMethod]
		public void When_PreferredLaunchWindowingMode_NotSet_Then_Auto()
		{
			ApplicationData.Current.LocalSettings.Values.Remove(ModeKey);

			ApplicationView.PreferredLaunchWindowingMode.Should().Be(ApplicationViewWindowingMode.Auto);
		}

		[TestMethod]
		public void When_PreferredLaunchWindowingMode_Invalid_Then_Auto()
		{
			ApplicationData.Current.LocalSettings.Values[ModeKey] = 99;
			ApplicationView.PreferredLaunchWindowingMode.Should().Be(ApplicationViewWindowingMode.Auto);

			ApplicationData.Current.LocalSettings.Values[ModeKey] = "FullScreen";
			ApplicationView.PreferredLaunchWindowingMode.Should().Be(ApplicationViewWindowingMode.Auto);
		}

		[TestMethod]
		[DataRow(ApplicationViewWindowingMode.FullScreen)]
		[DataRow(ApplicationViewWindowingMode.CompactOverlay)]
		[DataRow(ApplicationViewWindowingMode.Maximized)]
		public void When_PreferredLaunchWindowingMode_Set_Then_RoundTrips(ApplicationViewWindowingMode mode)
		{
			ApplicationView.PreferredLaunchWindowingMode = mode;

			ApplicationView.PreferredLaunchWindowingMode.Should().Be(mode);
		}

		[TestMethod]
		public void When_PreferredLaunchWindowingMode_SetUndefined_Then_Throws()
		{
			ApplicationView.PreferredLaunchWindowingMode = ApplicationViewWindowingMode.Maximized;

			Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ApplicationView.PreferredLaunchWindowingMode = (ApplicationViewWindowingMode)99);

			ApplicationView.PreferredLaunchWindowingMode.Should().Be(ApplicationViewWindowingMode.Maximized);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24288")]
		public void When_GetApplicationViewIdForWindow_Then_MatchesViewId()
		{
			var window = Windows.UI.Core.CoreWindow.GetForCurrentThread();

			ApplicationView.GetApplicationViewIdForWindow(window).Should().Be(ApplicationView.GetForCurrentView().Id);
		}

		[TestMethod]
		public void When_MainView_Then_IdIs1()
			=> ApplicationView.GetForCurrentView().Id.Should().Be(1);

		[TestMethod]
		public void When_SecondaryWindowView_Then_IdIsUnique()
		{
			var windowId = new Microsoft.UI.WindowId(9001);
			try
			{
				var secondary = ApplicationView.GetOrCreateForWindowId(windowId);

				secondary.Id.Should().NotBe(ApplicationView.GetForCurrentView().Id);
				ApplicationView.GetOrCreateForWindowId(windowId).Id.Should().Be(secondary.Id);
			}
			finally
			{
				ApplicationView.DestroyForWindowId(windowId);
			}
		}

		[TestMethod]
		public void When_GetApplicationViewIdForWindow_Null_Then_Throws()
		{
			var act = () => ApplicationView.GetApplicationViewIdForWindow(null);
			act.Should().Throw<ArgumentNullException>();
		}
	}
}
