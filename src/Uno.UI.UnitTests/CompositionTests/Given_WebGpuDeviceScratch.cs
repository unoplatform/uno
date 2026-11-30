#nullable enable

using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Composition.WebGpu;

namespace Uno.UI.Tests.CompositionTests;

// A frame's scratch vertex buffer past the pool's limit is kept while large fills keep coming, with a timer to release
// it. Disposing the device drops it, and a frame finishing after that must not keep it again: the timer would root
// the device and the buffer.
[UITestClass]
public class Given_WebGpuDeviceScratch
{
	private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;

	[TestMethod]
	public void When_A_Scratch_Is_Returned_After_Dispose_Then_Nothing_Is_Kept()
	{
		var device = ScratchOnlyDevice();
		var maxPooled = (int)typeof(WebGpuDevice).GetField("MaxPooledVerts", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
		var big = new VertBuf { A = new float[maxPooled * 2] };
		var savedIdle = WebGpuDevice.BigScratchIdleTicks;
		// Wide enough that the two returns below always fall within it.
		WebGpuDevice.BigScratchIdleTicks = System.Diagnostics.Stopwatch.Frequency * 60;
		try
		{
			// Two large fills in a row: the second keeps the buffer and arms the release timer.
			ReturnLarge(device, big);
			ReturnLarge(device, big);
			Assert.IsNotNull(Field(device, "_bigScratch"), "Two large fills in a row didn't keep the scratch.");
			Assert.IsNotNull(Field(device, "_bigScratchTimer"), "Keeping the scratch didn't arm the timer.");

			device.Dispose();
			Assert.IsNull(Field(device, "_bigScratch"));
			Assert.IsNull(Field(device, "_bigScratchTimer"));

			// Frames that were still running when the device was disposed.
			ReturnLarge(device, big);
			ReturnLarge(device, big);
			Assert.IsNull(Field(device, "_bigScratch"), "A scratch returned after Dispose was kept.");
			Assert.IsNull(Field(device, "_bigScratchTimer"), "A scratch returned after Dispose re-armed the timer.");
		}
		finally
		{
			WebGpuDevice.BigScratchIdleTicks = savedIdle;
			(Field(device, "_bigScratchTimer") as System.Threading.Timer)?.Dispose();
		}
	}

	[TestMethod]
	public void When_Disposed_Twice_Then_It_Does_Not_Throw()
	{
		var device = ScratchOnlyDevice();

		device.Dispose();
		device.Dispose();
	}

	// The constructor needs a GPU device. The scratch path only uses the vertex pool and its lock, and Dispose skips
	// the pools a device without a GPU never made.
	private static WebGpuDevice ScratchOnlyDevice()
	{
		var device = (WebGpuDevice)RuntimeHelpers.GetUninitializedObject(typeof(WebGpuDevice));
		typeof(WebGpuDevice).GetField("_vertsPool", Instance)!.SetValue(device, new Stack<VertBuf>());
		return device;
	}

	private static void ReturnLarge(WebGpuDevice device, VertBuf verts)
	{
		verts.HighWater = verts.A.Length;
		device.ReturnScratch(verts);
	}

	private static object? Field(WebGpuDevice device, string name)
		=> typeof(WebGpuDevice).GetField(name, Instance)!.GetValue(device);
}
