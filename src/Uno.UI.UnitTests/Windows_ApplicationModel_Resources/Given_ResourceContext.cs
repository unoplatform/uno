using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.ApplicationModel.Resources.Core;

namespace Uno.UI.Tests.Windows_ApplicationModel_Resources
{
	[UITestClass]
	public class Given_ResourceContext
	{
		[TestMethod]
		public void When_GetForCurrentView_Then_DoesNotThrow()
		{
			var context = ResourceContext.GetForCurrentView();

			context.Should().NotBeNull();
			context.Languages.Should().NotBeNull();
			context.QualifierValues.Should().NotBeNull();
		}

		[TestMethod]
		public void When_GetForViewIndependentUse_Then_DoesNotThrow()
			=> ResourceContext.GetForViewIndependentUse().Should().NotBeNull();

		[TestMethod]
		public void When_LanguagesSetAfterQualifierValuesRead_Then_QualifierValuesFollow()
		{
			var context = new ResourceContext { Languages = ["en-US"] };
			context.QualifierValues["LayoutDirection"].Should().Be("LTR");

			context.Languages = ["ar-SA"];

			context.QualifierValues["LayoutDirection"].Should().Be("RTL");
		}

		[TestMethod]
		[DataRow("en-US", "LTR")]
		[DataRow("ar-SA", "RTL")]
		[DataRow("he-IL", "RTL")]
		public void When_LanguageSet_Then_LayoutDirectionFollowsIt(string language, string expected)
		{
			var context = new ResourceContext { Languages = [language] };

			context.QualifierValues["Language"].Should().Be(language);
			context.QualifierValues["LayoutDirection"].Should().Be(expected);
		}

		[TestMethod]
		public void When_GetForCurrentView_Then_EachCallReturnsAnIndependentSnapshot()
		{
			var first = ResourceContext.GetForCurrentView();
			first.Languages = ["ar-SA"];

			var second = ResourceContext.GetForCurrentView();

			second.Should().NotBeSameAs(first);
			second.QualifierValues["LayoutDirection"].Should().NotBe("RTL");
		}

		[TestMethod]
		[DataRow("")]
		[DataRow(null)]
		public void When_EmptyLanguageTag_Then_LayoutDirectionIsLtr(string language)
		{
			var context = new ResourceContext { Languages = [language] };

			context.QualifierValues["LayoutDirection"].Should().Be("LTR");
		}

		[TestMethod]
		[DataRow("ar", true)]
		[DataRow("ar-SA", true)]
		[DataRow("HE-il", true)]
		[DataRow("en-US", false)]
		[DataRow("not a language", false)]
		public void When_CultureCannotBeResolved_Then_PrimarySubtagDecidesDirection(string tag, bool expected)
			=> Microsoft.Windows.ApplicationModel.Resources.ResourceContext.IsRightToLeftSubtag(tag).Should().Be(expected);

		[TestMethod]
		public void When_UnknownLanguageTag_Then_LayoutDirectionIsLtr()
		{
			var context = new ResourceContext { Languages = ["not a language"] };

			context.QualifierValues["LayoutDirection"].Should().Be("LTR");
			// The second call is served from the per-tag cache.
			new ResourceContext { Languages = ["not a language"] }.QualifierValues["LayoutDirection"].Should().Be("LTR");
		}
	}
}
