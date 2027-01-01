using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Tests.App.Xaml;
using Uno.UI.Tests.Helpers;
using Windows.Foundation;
using Windows.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using _ResourceLoader = Windows.ApplicationModel.Resources.ResourceLoader;
using Uno.UI.Helpers;
using Uno.UI.Tests.Windows_UI_Xaml_Markup.XUidTests.Controls;

namespace Uno.UI.Tests.Windows_UI_Xaml_Markup.XUidTests
{
	[UITestClass]
	public class Given_xUid
	{
		[TestInitialize]
		public void Init()
		{
			UnitTestsApp.App.EnsureApplication();
		}

		[TestMethod]
		public void When_EmptyXUid()
		{
			var SUT = new When_Empty_XUid();
			var conv = (TestEmptyConverter)SUT.Resources["TestEmptyConverterText"];

			Assert.IsNull(conv.ValueIfNotNull);
			Assert.AreEqual("Test", conv.ValueIfNull);
		}

		[TestMethod]
		public void When_AttachedProperty()
		{
			var SUT = new When_XUid_And_AttachedProperty();

			Assert.AreEqual("Localized value", ToolTipService.GetToolTip(SUT.button1));
			Assert.AreEqual("Localized value", ToolTipService.GetToolTip(SUT.button2));
		}

		[TestMethod]
		public void When_Resource_Missing_In_Current_Language()
		{
			var SUT = new When_XUid_Resource_Missing_In_Current_Language();

			Assert.IsTrue(double.IsNaN(SUT.button.Width));
			Assert.AreEqual(100, SUT.buttonWithLiteral.Width);
		}

		[TestMethod]
		public void When_AttachedProperty_And_Conversion()
		{
			var SUT = new When_XUid_And_AttachedProperty_And_Conversion();

			Assert.AreEqual(
				Windows.System.VirtualKey.Enter,
				When_XUid_And_AttachedProperty_And_Conversion_KeyboardShortcutManager.GetVirtualKey(SUT.button2Convert));
		}
	}
}
