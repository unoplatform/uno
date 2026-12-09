using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Uno.UI.Extensions;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Windows.UI.ViewManagement;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_ViewManagement_ApplicationView
{
	[TestClass]
	public class Given_ApplicationView
	{
		public static Rect StartupVisibleBounds { get; set; }

		[Ignore]
		[TestMethod]
		public void When_StartupVisibleBounds_Has_Value()
		{
			Assert.IsFalse(RectHelper.GetIsEmpty(StartupVisibleBounds), $"VisibleBounds should not be empty");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void When_MainView_Then_IdIs1()
		{
#if HAS_UNO
			var view = ApplicationView.GetForCurrentView();

			Assert.AreEqual(1, view.Id);
			Assert.AreEqual(view.Id, ApplicationView.GetApplicationViewIdForWindow(global::Windows.UI.Core.CoreWindow.GetForCurrentThread()));
#endif
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.MacOS)]
		public void When_SecondWindow_Then_ViewIdIsUnique()
		{
#if HAS_UNO
			var secondWindow = new Window();
			try
			{
				var mainView = ApplicationView.GetForCurrentView();
				var secondView = ApplicationView.GetOrCreateForWindowId(secondWindow.AppWindow.Id);

				Assert.AreNotSame(mainView, secondView);
				Assert.AreNotEqual(mainView.Id, secondView.Id);
			}
			finally
			{
				secondWindow.Close();
			}
#endif
		}
	}
}
