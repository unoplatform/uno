#nullable enable

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.WinAppSDKSyncGenerator.Tests;

[TestClass]
public class Given_UnoTargetsMapping
{
	private static UnoTargets UiLayer(params (ImplementedFor flavor, string[]? tokens)[] definitions)
		=> UnoTargetsMapping.GetImplementedTargets(definitions, isPerFlavorLibrary: false);

	private static UnoTargets WinRTLayer(params (ImplementedFor flavor, string[]? tokens)[] definitions)
		=> UnoTargetsMapping.GetImplementedTargets(definitions, isPerFlavorLibrary: true);

	[TestMethod]
	public void When_UI_Layer_Skia_Implemented_Then_All_Targets()
		=> Assert.AreEqual(UnoTargets.All, UiLayer((ImplementedFor.Skia, null)));

	[TestMethod]
	public void When_UI_Layer_Not_In_Skia_Then_No_Target()
		=> Assert.AreEqual(UnoTargets.None, UiLayer((ImplementedFor.NetStdReference, null)));

	[TestMethod]
	[DataRow(new string[0])]
	[DataRow(new[] { "__SKIA__" })]
	[DataRow(new[] { "__ANDROID__", "__SKIA__" })]
	public void When_UI_Layer_NotImplemented_On_Skia_Then_No_Target(string[] tokens)
		=> Assert.AreEqual(UnoTargets.None, UiLayer((ImplementedFor.Skia, tokens)));

	[TestMethod]
	public void When_UI_Layer_NotImplemented_Only_For_Non_Targets_Then_All_Targets()
		=> Assert.AreEqual(UnoTargets.All, UiLayer((ImplementedFor.Skia, new[] { "IS_UNIT_TESTS", "__NETSTD_REFERENCE__" })));

	[TestMethod]
	public void When_UI_Layer_NotImplemented_For_App_Symbols_Then_Those_Targets_Excluded()
		=> Assert.AreEqual(
			UnoTargets.Desktop,
			UiLayer((ImplementedFor.Skia, new[] { "__ANDROID__", "__APPLE_UIKIT__", "__WASM__" })));

	[TestMethod]
	public void When_WinRT_Layer_Then_Each_Flavor_Is_Its_Target()
		=> Assert.AreEqual(
			UnoTargets.Android | UnoTargets.iOS | UnoTargets.tvOS | UnoTargets.WebAssembly | UnoTargets.Desktop,
			WinRTLayer(
				(ImplementedFor.Android, null),
				(ImplementedFor.iOS, null),
				(ImplementedFor.tvOS, null),
				(ImplementedFor.WASM, null),
				(ImplementedFor.Skia, null)));

	[TestMethod]
	public void When_WinRT_Layer_Skia_Only_Then_Desktop_Only()
		=> Assert.AreEqual(UnoTargets.Desktop, WinRTLayer((ImplementedFor.Skia, null)));

	[TestMethod]
	public void When_WinRT_Layer_Reference_Only_Then_No_Target()
		=> Assert.AreEqual(UnoTargets.None, WinRTLayer((ImplementedFor.NetStdReference, null)));

	[TestMethod]
	public void When_WinRT_Layer_NotImplemented_For_Some_Flavors_Then_Only_Those_Excluded()
	{
		var tokens = new[] { "__APPLE_UIKIT__", "__WASM__", "__NETSTD_REFERENCE__" };

		var targets = WinRTLayer(
			(ImplementedFor.Android, tokens),
			(ImplementedFor.iOS, tokens),
			(ImplementedFor.tvOS, tokens),
			(ImplementedFor.WASM, tokens),
			(ImplementedFor.Skia, tokens),
			(ImplementedFor.NetStdReference, tokens));

		Assert.AreEqual(UnoTargets.Android | UnoTargets.Desktop, targets);
	}

	[TestMethod]
	public void When_WinRT_Layer_NotImplemented_Without_Arguments_Then_No_Target()
		=> Assert.AreEqual(UnoTargets.None, WinRTLayer((ImplementedFor.Android, Array.Empty<string>()), (ImplementedFor.Skia, Array.Empty<string>())));

	[TestMethod]
	[DataRow(UnoTargets.All, "all targets")]
	[DataRow(UnoTargets.None, "no target")]
	[DataRow(UnoTargets.Android | UnoTargets.iOS, "Android, iOS")]
	[DataRow(UnoTargets.WebAssembly | UnoTargets.Desktop, "WebAssembly, Desktop")]
	public void When_Displayed(UnoTargets targets, string expected)
		=> Assert.AreEqual(expected, UnoTargetsMapping.ToDisplayString(targets));
}
