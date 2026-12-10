#nullable enable

using System.Reflection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Windows_UI_Xaml_Controls;

[UITestClass]
public class Given_PathIcon_Nullability
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27025")]
	public void When_PathIcon_Data_Is_Annotated_Nullable()
	{
		AssertNullable(typeof(PathIcon).GetProperty(nameof(PathIcon.Data))!);
		AssertNullable(typeof(PathIconSource).GetProperty(nameof(PathIconSource.Data))!);
	}

	private static void AssertNullable(PropertyInfo property)
	{
		var info = new NullabilityInfoContext().Create(property);

		Assert.AreEqual(NullabilityState.Nullable, info.ReadState);
		Assert.AreEqual(NullabilityState.Nullable, info.WriteState);
	}
}
