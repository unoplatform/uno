using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Uno.UI.Tests.Foundation
{
	[UITestClass]
	public class Given_StartupStubs
	{
		[TestMethod]
		public void When_SizeHelper_FromDimensions()
		{
			Assert.AreEqual(new Size(3, 4), SizeHelper.FromDimensions(3f, 4f));
		}

		[TestMethod]
		public void When_SizeHelper_Empty()
		{
			Assert.IsTrue(SizeHelper.GetIsEmpty(SizeHelper.Empty));
			Assert.IsFalse(SizeHelper.GetIsEmpty(new Size(0, 0)));
			Assert.AreEqual(double.NegativeInfinity, SizeHelper.Empty.Width);
			Assert.AreEqual(double.NegativeInfinity, SizeHelper.Empty.Height);
		}

		[TestMethod]
		public void When_SizeHelper_FromDimensions_NaN()
		{
			var nan = SizeHelper.FromDimensions(float.NaN, float.NaN);
			Assert.IsTrue(double.IsNaN(nan.Width));
			Assert.IsFalse(SizeHelper.GetIsEmpty(nan));
		}
	}
}
