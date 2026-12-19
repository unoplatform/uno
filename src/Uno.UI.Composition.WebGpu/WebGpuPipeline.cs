#nullable disable
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Silk.NET.WebGPU;

namespace Uno.UI.Composition.WebGpu;

/// <summary>What a pipeline does with the window pass' occlusion depth buffer.</summary>
internal enum PipelineDepth
{
	/// <summary>It runs in passes without one.</summary>
	None,

	/// <summary>It keeps a fragment only where its site is at or in front of whatever opaque site last covered that pixel.</summary>
	Test,

	/// <summary>It writes depth and no colour: each pixel ends up with the depth of the last opaque site that covered it.</summary>
	Write,
}

/// <summary>
/// A render pipeline that can be created in the background. <see cref="Handle"/> waits for this one only, so a frame
/// starts as soon as the pipelines it draws with exist.
/// </summary>
internal sealed unsafe class WebGpuPipeline
{
	private static readonly byte* _vertexEntry = WebGpuDevice.Utf8("vs"), _fragmentEntry = WebGpuDevice.Utf8("fs");

	private readonly WebGpuDevice _device;
	private readonly nint _layout;
	private readonly BlendState? _blend;
	private readonly TextureFormat _format;
	private readonly PipelineDepth _depth;
	private readonly VertexFormat[] _attributes;
	private readonly object _gate = new();
	private nint _handle;
	private nint _bindGroupLayout;
	private bool _pending;

	/// <param name="layout">Null to derive the layout from the shader.</param>
	/// <param name="attributes">The attributes of its one vertex buffer, packed in order; none for a fullscreen triangle.</param>
	public WebGpuPipeline(WebGpuDevice device, string shader, PipelineLayout* layout, BlendState? blend, TextureFormat format, PipelineDepth depth, VertexFormat[] attributes)
	{
		_device = device;
		Shader = shader;
		_layout = (nint)layout;
		_blend = blend;
		_format = format;
		_depth = depth;
		_attributes = attributes;
	}

	public string Shader { get; }

	/// <summary>False while it is being created in the background.</summary>
	public bool IsSettled
	{
		get
		{
			lock (_gate)
			{
				return !_pending;
			}
		}
	}

	public RenderPipeline* Handle
	{
		get
		{
			var handle = Volatile.Read(ref _handle);
			return (RenderPipeline*)(handle != 0 ? handle : Wait());
		}
	}

	/// <summary>The layout of group 0, for a pipeline that derives its layout from the shader.</summary>
	public BindGroupLayout* BindGroupLayout
	{
		get
		{
			if (Volatile.Read(ref _bindGroupLayout) == 0)
			{
				var pipeline = Handle;
				lock (_gate)
				{
					if (_bindGroupLayout == 0)
					{
						Volatile.Write(ref _bindGroupLayout, (nint)_device.Api.RenderPipelineGetBindGroupLayout(pipeline, 0));
					}
				}
			}

			return (BindGroupLayout*)_bindGroupLayout;
		}
	}

	private nint Wait()
	{
		lock (_gate)
		{
			// The browser reports on the thread that would be waiting here. It also returns from a synchronous creation at
			// once and compiles on its side, so there a pipeline that isn't ready is created again.
			while (_pending && !OperatingSystem.IsBrowser())
			{
				Monitor.Wait(_gate);
			}

			// Not created in the background, or that failed: creating it here reports why.
			if (_handle == 0)
			{
				Volatile.Write(ref _handle, (nint)Create(null));
			}

			return _handle;
		}
	}

	/// <summary>Makes <see cref="Handle"/> wait for a <see cref="Start"/> still to come.</summary>
	public void Announce()
	{
		lock (_gate)
		{
			_pending = true;
		}
	}

	/// <summary>Creates the pipeline in the background.</summary>
	public void Start()
	{
		var self = GCHandle.Alloc(this);
		try
		{
			Create((void*)GCHandle.ToIntPtr(self));
		}
		catch
		{
			self.Free();
			Settle(0);
			throw;
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnCreated(CreatePipelineAsyncStatus status, RenderPipeline* pipeline, byte* message, void* userdata)
	{
		var self = GCHandle.FromIntPtr((nint)userdata);
		var target = (WebGpuPipeline)self.Target;
		self.Free();
		target.Settle((nint)pipeline);
	}

	private void Settle(nint pipeline)
	{
		lock (_gate)
		{
			if (_handle == 0)
			{
				Volatile.Write(ref _handle, pipeline);
			}
			else if (pipeline != 0)
			{
				// Created again by a draw that couldn't wait.
				_device.Api.RenderPipelineRelease((RenderPipeline*)pipeline);
			}

			_pending = false;
			Monitor.PulseAll(_gate);
		}

		_device.OnPipelineSettled(this);
	}

	private RenderPipeline* Create(void* backgroundUserdata)
	{
		var module = _device.Module(Shader);
		var attributes = stackalloc VertexAttribute[Math.Max(1, _attributes.Length)];
		ulong stride = 0;
		for (var i = 0; i < _attributes.Length; i++)
		{
			attributes[i] = new VertexAttribute { Format = _attributes[i], Offset = stride, ShaderLocation = (uint)i };
			stride += _attributes[i] switch { VertexFormat.Float32x4 => 16u, VertexFormat.Float32x3 => 12u, _ => 8u };
		}

		var buffer = new VertexBufferLayout { ArrayStride = stride, StepMode = VertexStepMode.Vertex, AttributeCount = (nuint)_attributes.Length, Attributes = attributes };
		var blend = _blend.GetValueOrDefault();
		var target = new ColorTargetState
		{
			Format = _format,
			Blend = _blend.HasValue ? &blend : null,
			WriteMask = _depth == PipelineDepth.Write ? ColorWriteMask.None : ColorWriteMask.All,
		};
		var fragment = new FragmentState { Module = module, EntryPoint = _fragmentEntry, TargetCount = 1, Targets = &target };
		var stencil = new StencilFaceState { Compare = CompareFunction.Always, FailOp = StencilOperation.Keep, DepthFailOp = StencilOperation.Keep, PassOp = StencilOperation.Keep };
		var depth = new DepthStencilState
		{
			Format = WebGpuDevice.DepthFormat,
			DepthWriteEnabled = _depth == PipelineDepth.Write,
			DepthCompare = _depth == PipelineDepth.Write ? CompareFunction.Greater : CompareFunction.GreaterEqual,
			StencilFront = stencil,
			StencilBack = stencil,
			StencilReadMask = 0xFFFFFFFF,
			StencilWriteMask = 0xFFFFFFFF,
		};
		var descriptor = new RenderPipelineDescriptor
		{
			Vertex = new VertexState { Module = module, EntryPoint = _vertexEntry, BufferCount = _attributes.Length == 0 ? 0u : 1u, Buffers = _attributes.Length == 0 ? null : &buffer },
			Fragment = &fragment,
			Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, FrontFace = FrontFace.Ccw, CullMode = CullMode.None },
			Multisample = new MultisampleState { Count = 1, Mask = uint.MaxValue, AlphaToCoverageEnabled = 0 },
			DepthStencil = _depth == PipelineDepth.None ? null : &depth,
			Layout = (PipelineLayout*)_layout,
		};

		if (backgroundUserdata == null)
		{
			return _device.Api.DeviceCreateRenderPipeline(_device.Dev, &descriptor);
		}

		_device.Api.DeviceCreateRenderPipelineAsync(_device.Dev, &descriptor, new PfnCreateRenderPipelineAsyncCallback(&OnCreated), backgroundUserdata);
		return null;
	}
}
