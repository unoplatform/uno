#nullable enable

using System.Reflection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Windows_UI_Xaml_Controls;

[UITestClass]
public class Given_PathIcon_Nullability
{
	// WinUI ships no nullable annotations, so Data must stay oblivious.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27025")]
	public void When_PathIcon_Data_Is_Nullable_Oblivious()
		=> AssertOblivious(typeof(PathIcon).GetProperty(nameof(PathIcon.Data))!);

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27025")]
	public void When_PathIconSource_Data_Is_Nullable_Oblivious()
		=> AssertOblivious(typeof(PathIconSource).GetProperty(nameof(PathIconSource.Data))!);

	private static void AssertOblivious(PropertyInfo property)
	{
		var info = new NullabilityInfoContext().Create(property);

		Assert.AreEqual(NullabilityState.Unknown, info.ReadState);
		Assert.AreEqual(NullabilityState.Unknown, info.WriteState);
	}
}
