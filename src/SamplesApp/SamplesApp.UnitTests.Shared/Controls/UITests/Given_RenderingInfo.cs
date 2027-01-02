#nullable enable

#if HAS_UNO
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SampleControl.Presentation;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests;

namespace SamplesApp.Tests;

[TestClass]
[RunsOnUIThread]
public class Given_RenderingInfo
{
	[TestMethod]
	[DataRow(GraphicsContextKind.Vulkan, null, null, "GPU", "Skia", "Vulkan, GPU")]
	[DataRow(GraphicsContextKind.Software, null, null, null, "Skia", "Software")]
	[DataRow(GraphicsContextKind.WebGpu, "Dawn", "D3D12", "GPU", "WebGPU", "Dawn on D3D12, GPU")]
	[DataRow(GraphicsContextKind.WebGpu, null, null, null, "WebGPU", "", DisplayName = "WebGPU in the browser")]
	public void When_Described_Names_Renderer_And_Details(GraphicsContextKind kind, string? library, string? nativeApi, string? adapter, string expectedName, string expectedDetails)
	{
		GraphicsDescription description = new(kind, library, nativeApi, adapter);

		Assert.AreEqual(expectedName, RenderingInfo.GetRendererName(description));
		Assert.AreEqual(expectedDetails, RenderingInfo.GetDetails(description));
	}

	[TestMethod]
	public void When_Window_Is_Rendered_Title_Names_The_Negotiated_Renderer()
	{
		var expected = RuntimeTestsBackendHelper.CurrentBackend == RuntimeTestBackends.WebGpu ? "WebGPU" : "Skia";

		StringAssert.StartsWith(SampleChooserViewModel.DefaultAppTitle, $"Uno Samples ({expected} ");
	}
}
#endif
