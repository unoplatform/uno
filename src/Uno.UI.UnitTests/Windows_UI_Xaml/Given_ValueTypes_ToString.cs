using System;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Uno.UI.Tests.Windows_UI_Xaml
{
	[UITestClass]
	public class Given_ValueTypes_ToString
	{
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27150")]
		public void When_ToString_Matches_WinUI()
		{
			var previousCulture = CultureInfo.CurrentCulture;
			try
			{
				CultureInfo.CurrentCulture = new CultureInfo("de-DE");

				Assert.AreEqual("00:00:01.5000000", new Duration(TimeSpan.FromSeconds(1.5)).ToString());
				Assert.AreEqual("00:00:01.5000000", KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.5)).ToString());
				Assert.AreEqual("1.5,2,3,4", new Thickness(1.5, 2, 3, 4).ToString());
				Assert.AreEqual("1.5,2,3,4", new CornerRadius(1.5, 2, 3, 4).ToString());
				Assert.AreEqual("1.5*", new GridLength(1.5, GridUnitType.Star).ToString());
				Assert.AreEqual("1*", new GridLength(1, GridUnitType.Star).ToString());
				Assert.AreEqual("2.5", new GridLength(2.5).ToString());
				Assert.AreEqual("Auto", GridLength.Auto.ToString());
				Assert.AreEqual("1,5,2", new Size(1.5, 2).ToString());
			}
			finally
			{
				CultureInfo.CurrentCulture = previousCulture;
			}
		}
	}
}
