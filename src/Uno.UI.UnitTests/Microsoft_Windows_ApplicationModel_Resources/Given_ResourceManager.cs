using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Uno.UI.Tests.Microsoft_Windows_ApplicationModel_Resources
{
	[UITestClass]
	public class Given_ResourceManager
	{
		[TestMethod]
		public void When_CreateResourceContext_Then_HasLanguageAndLayoutDirection()
		{
			var context = new ResourceManager().CreateResourceContext();

			context.QualifierValues.Should().ContainKey("Language");
			context.QualifierValues["LayoutDirection"].Should().BeOneOf("LTR", "RTL");
		}

		[TestMethod]
		public void When_CreateResourceContext_Then_ContextsAreIndependent()
		{
			var manager = new ResourceManager();
			var first = manager.CreateResourceContext();
			var second = manager.CreateResourceContext();

			first.QualifierValues["Language"] = "ar-SA";

			second.QualifierValues["Language"].Should().NotBe("ar-SA");
		}
	}
}
