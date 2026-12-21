using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
public class Given_GeneratorPosition
{
	[TestMethod]
	public void When_Constructed_Then_Index_And_Offset_Set()
	{
		var position = new GeneratorPosition(3, 2);

		Assert.AreEqual(3, position.Index);
		Assert.AreEqual(2, position.Offset);
	}

	[TestMethod]
	public void When_Compared_Then_Equal_By_Value()
	{
		var position = new GeneratorPosition(3, 2);

		Assert.IsTrue(position == new GeneratorPosition(3, 2));
		Assert.IsTrue(position != new GeneratorPosition(3, 1));
		Assert.IsTrue(position.Equals((object)new GeneratorPosition(3, 2)));
		Assert.IsFalse(position.Equals((object)new GeneratorPosition(4, 2)));
		Assert.AreEqual(position.GetHashCode(), new GeneratorPosition(3, 2).GetHashCode());
	}
}
