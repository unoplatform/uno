using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.RuntimeTests.Tests.UnitTestsTests
{
	// Each test below fails if it runs: the condition of the class that runs it, or of the class that declares it, must skip it.
#pragma warning disable MSTEST0041 // A condition on a base class is the case under test.
	[Ignore("A base class's condition applies to the tests it declares.")]
	public abstract class Given_UnitTest_Inherited_Conditions_IgnoredBase
#pragma warning restore MSTEST0041
	{
		[TestMethod]
		public void When_Declared_In_An_Ignored_Class_Then_It_Is_Skipped()
			=> Assert.Fail("A base class's condition must apply to the tests it declares.");
	}

	[TestClass]
	public class Given_UnitTest_Inherited_Conditions_From_Base : Given_UnitTest_Inherited_Conditions_IgnoredBase
	{
	}

	public abstract class Given_UnitTest_Inherited_Conditions_Base
	{
		[TestMethod]
		public void When_Run_By_An_Ignored_Class_Then_It_Is_Skipped()
			=> Assert.Fail("A derived class's condition must apply to the tests it inherits.");
	}

	[TestClass]
	[Ignore("A derived class's condition applies to the tests it inherits.")]
	public class Given_UnitTest_Inherited_Conditions_From_Derived : Given_UnitTest_Inherited_Conditions_Base
	{
	}
}
