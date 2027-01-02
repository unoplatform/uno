#if !WINAPPSDK
using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_Foundation
{
	[TestClass]
	public class Given_PointRectSize
	{
		[TestMethod]
		public void When_Point_ToString_Uses_Current_Culture()
		{
			var original = CultureInfo.CurrentCulture;
			try
			{
				CultureInfo.CurrentCulture = new CultureInfo("en-US");
				Assert.AreEqual("90,15.5", new Point(90, 15.5).ToString());

				CultureInfo.CurrentCulture = new CultureInfo("de-DE");
				Assert.AreEqual("90;15,5", new Point(90, 15.5).ToString());
			}
			finally
			{
				CultureInfo.CurrentCulture = original;
			}
		}

		[TestMethod]
		public void When_Rect_ToString_Uses_Current_Culture()
		{
			var original = CultureInfo.CurrentCulture;
			try
			{
				CultureInfo.CurrentCulture = new CultureInfo("de-DE");
				Assert.AreEqual("1;2,5;90;15", new Rect(1, 2.5, 90, 15).ToString());
			}
			finally
			{
				CultureInfo.CurrentCulture = original;
			}
		}

		[TestMethod]
		public void When_Size_Empty_ToString()
		{
			Assert.AreEqual("Empty", Size.Empty.ToString());
		}
	}
}
#endif
