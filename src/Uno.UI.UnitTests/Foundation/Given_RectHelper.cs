using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Uno.UI.Tests.Foundation
{
	[TestClass]
	public class Given_RectHelper
	{
		[TestMethod]
		public void When_Union_With_Empty()
		{
			var rect = new Rect(1, 2, 3, 4);

			Assert.AreEqual(rect, RectHelper.Union(Rect.Empty, rect));
			Assert.AreEqual(rect, RectHelper.Union(rect, Rect.Empty));
			Assert.IsTrue(RectHelper.Union(Rect.Empty, Rect.Empty).IsEmpty);
			Assert.AreEqual(new Rect(1, 0, 10, 6), RectHelper.Union(rect, new Rect(10, 0, 1, 1)));
		}

		[TestMethod]
		public void When_Union_With_Point()
		{
			// As RectHelperFactory::UnionWithPointImpl: the union with a zero-size rect at the point.
			Assert.AreEqual(new Rect(5, 6, 0, 0), RectHelper.Union(Rect.Empty, new Point(5, 6)));
			Assert.AreEqual(new Rect(1, 2, 9, 4), RectHelper.Union(new Rect(1, 2, 3, 4), new Point(10, 3)));
		}
	}
}
