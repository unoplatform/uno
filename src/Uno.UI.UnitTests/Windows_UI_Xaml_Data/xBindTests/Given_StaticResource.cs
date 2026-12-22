using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Uno.UI.Tests.Windows_UI_Xaml_Data.xBindTests.Controls;

namespace Uno.UI.Tests.Windows_UI_Xaml_Data.xBindTests
{
	[UITestClass]
	public class Given_StaticResource
	{
		[TestMethod]
		public void When_xBind_Resource()
		{
			var SUT = new StaticResource_Control();

			Assert.IsNull(SUT.mySource.Source);

			var source = new[] { 42 };
			SUT.MyProperty = source;

			SUT.ForceLoaded();

			Assert.AreSame(source, SUT.mySource.Source);
		}
	}
}
