#nullable enable

#if HAS_UNO
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SampleControl.Presentation;
using Uno.UI.RuntimeTests;

namespace SamplesApp.Tests;

[TestClass]
[RunsOnUIThread]
public class Given_RenderingInfo
{
	[TestMethod]
	public void When_Window_Is_Rendered_Title_Names_The_Negotiated_Renderer()
	{
		var expected = RuntimeTestsBackendHelper.CurrentBackend == RuntimeTestBackends.WebGpu ? "WebGPU" : "Skia";

		StringAssert.StartsWith(SampleChooserViewModel.DefaultAppTitle, $"Uno Samples ({expected} ");
	}
}
#endif
