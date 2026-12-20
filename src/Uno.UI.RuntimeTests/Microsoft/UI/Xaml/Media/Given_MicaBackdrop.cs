using System.Reflection;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml.Media;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media;

[TestClass]
[RunsOnUIThread]
public class Given_MicaBackdrop
{
	[TestMethod]
	public void When_Kind_Set()
	{
		var backdrop = new MicaBackdrop();
		Assert.AreEqual(MicaKind.Base, backdrop.Kind);

		backdrop.Kind = MicaKind.BaseAlt;

		Assert.AreEqual(MicaKind.BaseAlt, backdrop.Kind);
		Assert.AreEqual(MicaKind.BaseAlt, backdrop.GetValue(MicaBackdrop.KindProperty));
	}

#if HAS_UNO
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24993")]
	public void When_Kind_Then_Not_Marked_NotImplemented()
	{
		// The Win32 and macOS hosts honor Kind, so using it must not raise UNO0001.
		var kind = typeof(MicaBackdrop).GetProperty(nameof(MicaBackdrop.Kind))!;
		var kindProperty = typeof(MicaBackdrop).GetProperty(nameof(MicaBackdrop.KindProperty))!;

		Assert.IsNull(kind.GetCustomAttribute<global::Uno.NotImplementedAttribute>());
		Assert.IsNull(kindProperty.GetCustomAttribute<global::Uno.NotImplementedAttribute>());
	}
#endif
}
