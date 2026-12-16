using System.Runtime.CompilerServices;

// The occlusion cull is a pure function over draw ops, tested without a device.
[assembly: InternalsVisibleTo("Uno.UI.UnitTests")]

// It creates the pipelines to compile their shaders ahead of time.
[assembly: InternalsVisibleTo("Uno.UI.Composition.WebGpu.ShaderGenerator")]
