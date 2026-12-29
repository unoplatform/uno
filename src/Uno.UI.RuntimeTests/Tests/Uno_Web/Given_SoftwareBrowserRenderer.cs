#if HAS_UNO
#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;

namespace Uno.UI.RuntimeTests.Tests.Uno_Web;

[TestClass]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
public class Given_SoftwareBrowserRenderer
{
	// Drives the renderer's own script on a canvas of its own, so the test does not depend on which renderer the app uses.
	// Growing the heap is permanent for the run: one growth step, which later tests reuse.
	private const string BlitAfterHeapGrowthScript = """
		(function () {
			const renderer = globalThis.Uno.UI.Runtime.SoftwareBrowserRenderer;
			const canvas = document.createElement('canvas');
			canvas.id = 'uno-software-renderer-heap-growth-test';
			canvas.width = 2;
			canvas.height = 2;
			document.body.appendChild(canvas);
			let pixels = 0;
			const blocks = [];
			try {
				const created = renderer.tryCreateInstance(canvas.id);
				if (!created.success) {
					return 'create failed: ' + created.error;
				}
				pixels = renderer.resizePixelBuffer(created.instance, 2, 2);
				for (let i = 0; i < 4; i++) {
					Module.HEAPU8.set([10, 20, 30, 255], pixels + i * 4);
				}

				const heapBefore = Module.HEAPU8.buffer;
				while (Module.HEAPU8.buffer === heapBefore && blocks.length < 256) {
					const block = Module._malloc(4 * 1024 * 1024);
					if (!block) {
						return 'allocation failed after ' + blocks.length + ' blocks of 4 MB';
					}
					blocks.push(block);
				}
				if (Module.HEAPU8.buffer === heapBefore) {
					return 'the heap did not grow after ' + blocks.length + ' blocks of 4 MB';
				}

				renderer.blitSoftware(created.instance, 2, 2);
				return Array.from(canvas.getContext('2d').getImageData(0, 0, 1, 1).data).join(',');
			} catch (e) {
				return 'threw: ' + e;
			} finally {
				blocks.forEach(block => Module._free(block));
				if (pixels) {
					Module._free(pixels);
				}
				canvas.remove();
			}
		})()
		""";

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27698")]
	public void When_Heap_Grows_Before_Blit()
	{
		// With threading the heap is shared: growing it detaches nothing, and the software renderer is never created.
		if (Uno.Foundation.WebAssemblyThreading.IsThreadingEnabled)
		{
			return;
		}

		var pixel = WasmSemanticDomHelper.InvokeBrowserJs(BlitAfterHeapGrowthScript);

		Assert.AreEqual("10,20,30,255", pixel);
	}
}
#endif
