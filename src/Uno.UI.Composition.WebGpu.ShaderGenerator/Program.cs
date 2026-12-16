using System;
using System.Collections.Generic;
using System.IO;
using Silk.NET.WebGPU;
using Uno.Dawn;
using Uno.UI.Composition.WebGpu;
using Uno.UI.Composition.WebGpu.SilkCompat;

// Usage: <d3d12|vulkan> <output file>            compiles the shaders
//        <d3d12|vulkan> <file> --verify          checks that the renderer finds every shader it needs in the file
if (args is not [("d3d12" or "vulkan") and var backend, var file, .. var options])
{
	Console.Error.WriteLine("Usage: <d3d12|vulkan> <file> [--verify]");
	return 1;
}

// Read when the instance is created.
Environment.SetEnvironmentVariable("UNO_WEBGPU_BACKENDS", backend == "d3d12" ? "dx12" : backend);
var verify = options is ["--verify"];
if (verify)
{
	WebGpuShaderCache.OpenAppFile = _ => File.OpenRead(file);
}
else
{
	WebGpuShaderCache.IsRecording = true;
}

// Every device the file has to serve: Dawn works around some GPUs in how it compiles shaders, and windows differ in format.
foreach (var workarounds in backend == "d3d12" ? DawnLibrary.ShaderWorkarounds : [Array.Empty<string>()])
{
	foreach (var format in new[] { TextureFormat.Bgra8Unorm, TextureFormat.Rgba8Unorm })
	{
		CreatePipelines(format, workarounds);
	}
}

if (verify)
{
	Console.WriteLine($"{WebGpuShaderCache.Hits} shaders found in {file}, {WebGpuShaderCache.Misses} missing");
	return WebGpuShaderCache.Misses == 0 && WebGpuShaderCache.Hits > 0 ? 0 : 1;
}

if (WebGpuShaderCache.Misses == 0)
{
	Console.Error.WriteLine("Dawn compiled no shader.");
	return 1;
}

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
var temporary = $"{file}.{Environment.ProcessId}.tmp";   // heads built at the same time generate it at the same time
var count = WebGpuShaderCache.Save(temporary);
File.Move(temporary, file, overwrite: true);
Console.WriteLine($"{count} shaders in {file}, {new FileInfo(file).Length:N0} bytes");
return 0;

static unsafe void CreatePipelines(TextureFormat format, IReadOnlyList<string> workarounds)
{
	Xlate.DeviceToggles = workarounds;
	var context = WebGpuInitDevice.CreateWithoutWindow(format);
	var device = new WebGpuDevice(context);
	device.WaitForPipelines();
	foreach (var presented in new[] { format, format == TextureFormat.Bgra8Unorm ? TextureFormat.Bgra8UnormSrgb : TextureFormat.Rgba8UnormSrgb })
	{
		var blit = WebGpuSwapChainContext.CreateBlitPipeline(context.Dev, presented, out var module);
		device.Api.RenderPipelineRelease(blit);
		device.Api.ShaderModuleRelease(module);
	}

	device.Dispose();
}
