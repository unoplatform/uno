#nullable enable

using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Windows_UI_Xaml;

[UITestClass]
public class Given_ResourceResolver_LazyAssemblyInitializer
{
	[TestMethod]
	public void When_Default_Style_Requested_Then_Pending_Initializer_Of_Type_Assembly_Runs()
	{
		var assemblyName = typeof(LazyStyledControl).Assembly.GetName().Name!;
		var runs = 0;
		ResourceResolver.RegisterLazyAssemblyInitializer(assemblyName, () =>
		{
			runs++;
			Style.RegisterDefaultStyleForType(typeof(LazyStyledControl).FullName!, new LazyStyleProvider());
		});

		var style = Style.GetDefaultStyleForType(typeof(LazyStyledControl));

		Assert.AreEqual(1, runs);
		Assert.IsNotNull(style);
		Assert.AreEqual(typeof(LazyStyledControl), style.TargetType);
	}

	[TestMethod]
	public void When_Dictionary_Requested_By_Uri_Then_Pending_Initializer_Of_Uri_Assembly_Runs_Once()
	{
		const string AssemblyName = "Uno.UI.UnitTests.LazyLibrary";
		const string Uri = "ms-appx:///" + AssemblyName + "/Themes/Lazy.xaml";
		var runs = 0;
		ResourceResolver.RegisterLazyAssemblyInitializer(AssemblyName, () =>
		{
			runs++;
			ResourceResolver.RegisterResourceDictionaryBySource(Uri, null!, () => new ResourceDictionary { ["LazyKey"] = "LazyValue" });
		});

		Assert.IsTrue(ResourceResolver.TryRetrieveDictionaryForSource(new Uri(Uri), out var first));
		Assert.IsTrue(ResourceResolver.TryRetrieveDictionaryForSource(new Uri(Uri), out _));

		Assert.AreEqual(1, runs);
		Assert.AreEqual("LazyValue", first["LazyKey"]);
	}

	[TestMethod]
	public void When_Dictionary_Of_Other_Assembly_Requested_Then_Pending_Initializer_Does_Not_Run()
	{
		const string AssemblyName = "Uno.UI.UnitTests.UnusedLazyLibrary";
		var runs = 0;
		ResourceResolver.RegisterLazyAssemblyInitializer(AssemblyName, () => runs++);

		Assert.IsFalse(ResourceResolver.TryRetrieveDictionaryForSource(new Uri("ms-appx:///Uno.UI.UnitTests.OtherLibrary/Themes/Other.xaml"), out _));

		Assert.AreEqual(0, runs);
		Assert.IsTrue(ResourceResolver.RunLazyAssemblyInitializer(AssemblyName));
		Assert.AreEqual(1, runs);
	}

	private sealed partial class LazyStyledControl : Control
	{
	}

	private sealed class LazyStyleProvider : IXamlResourceDictionaryProvider
	{
		public ResourceDictionary GetResourceDictionary()
			=> new() { [typeof(LazyStyledControl)] = new Style(typeof(LazyStyledControl)) };
	}
}
