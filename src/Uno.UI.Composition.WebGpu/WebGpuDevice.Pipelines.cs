// The renderer's pipelines: what they are, and the order they are created in.
#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Silk.NET.WebGPU;
using Uno.UI.Composition.WebGpu.SilkCompat;

namespace Uno.UI.Composition.WebGpu;

internal sealed unsafe partial class WebGpuDevice
{
	private WebGpuPipeline _solid, _solidDepth, _roundedRect, _roundedRectDepth, _gradient, _gradientDepth, _image, _imageDepth, _imageDstIn, _imageDstInDepth, _depthPrepass;
	private WebGpuPipeline _coverageSheet, _coverageResolveSheet, _coverageResolveMask;
	private WebGpuPipeline _blur, _blurMask, _compositeSrcOver, _compositeBlend, _effectCombine, _colorFunc, _effectNoise, _clearRect;

	// The colour pipelines. The D ones carry depth state: a pipeline may only run in a pass whose attachments match it,
	// and only the window pass has a depth buffer.
	public RenderPipeline* SolidPipe => _solid.Handle;
	public RenderPipeline* SolidPipeD => _solidDepth.Handle;
	/// <summary>Analytic rounded-rect / border-ring fill (per-vertex SDF quad).</summary>
	public RenderPipeline* RrPipe => _roundedRect.Handle;
	public RenderPipeline* RrPipeD => _roundedRectDepth.Handle;
	public RenderPipeline* GradientPipe => _gradient.Handle;
	public RenderPipeline* GradientPipeD => _gradientDepth.Handle;
	public RenderPipeline* ImagePipe => _image.Handle;
	public RenderPipeline* ImagePipeD => _imageDepth.Handle;
	/// <summary>The image draw blended DstIn: a mask layer's composite.</summary>
	public RenderPipeline* ImageDstInPipe => _imageDstIn.Handle;
	public RenderPipeline* ImageDstInPipeD => _imageDstInDepth.Handle;
	/// <summary>Writes the occlusion depth buffer and nothing else.</summary>
	public RenderPipeline* DepthPrepassPipe => _depthPrepass.Handle;

	// Coverage bakes: signed area accumulates additively into a float sheet, which then resolves to alpha.
	public RenderPipeline* CoverageSheetPipe => _coverageSheet.Handle;
	public RenderPipeline* CoverageResolveSheetPipe => _coverageResolveSheet.Handle;
	public RenderPipeline* CoverageResolveMaskPipe => _coverageResolveMask.Handle;

	// Fullscreen effect passes, which take their bind group layout from the shader.
	/// <summary>Separable gaussian, single-sample.</summary>
	public RenderPipeline* BlurPipe => _blur.Handle;
	public BindGroupLayout* BlurBgl => _blur.BindGroupLayout;
	/// <summary>The same into a one-channel mask (shadow coverage).</summary>
	public RenderPipeline* BlurMaskPipe => _blurMask.Handle;
	public BindGroupLayout* BlurMaskBgl => _blurMask.BindGroupLayout;
	/// <summary>SrcOver of a texture: the effect evaluator's final draw.</summary>
	public RenderPipeline* CompositeSrcOver => _compositeSrcOver.Handle;
	public BindGroupLayout* CompositeBgl => _compositeSrcOver.BindGroupLayout;
	/// <summary>Two-texture blend: fg(0) over bg(3), full Porter-Duff + separable/non-separable.</summary>
	public RenderPipeline* CompositeBlend => _compositeBlend.Handle;
	/// <summary>group(0): fg tex, sampler, uniform (params.z = mode id), bg tex.</summary>
	public BindGroupLayout* CompositeBlendBgl => _compositeBlend.BindGroupLayout;
	/// <summary>Two-texture linear combine (CrossFade/ArithmeticComposite) + AlphaMask.</summary>
	public RenderPipeline* EffectCombine => _effectCombine.Handle;
	public BindGroupLayout* EffectCombineBgl => _effectCombine.BindGroupLayout;
	/// <summary>Single-input per-channel colour function (Contrast / GammaTransfer).</summary>
	public RenderPipeline* ColorFunc => _colorFunc.Handle;
	public BindGroupLayout* ColorFuncBgl => _colorFunc.BindGroupLayout;
	/// <summary>Procedural WhiteNoise generator (no input).</summary>
	public RenderPipeline* EffectNoise => _effectNoise.Handle;
	public BindGroupLayout* EffectNoiseBgl => _effectNoise.BindGroupLayout;
	/// <summary>Solid fill under a scissor: the damaged rect's clear on a partial repaint.</summary>
	public RenderPipeline* ClearRectPipe => _clearRect.Handle;
	public BindGroupLayout* ClearRectBgl => _clearRect.BindGroupLayout;

	// Every pipeline, the ones a first frame most likely draws with first.
	private WebGpuPipeline[] _pipelines;
	private int _unsettled;
	private long _pipelinesStarted;

	// The shader modules the pipelines are built from, one per source. A module keeps its parsed program for as long as
	// it lives, and a pipeline no longer needs it once created, so they are released when the pipelines are built.
	private readonly Dictionary<string, nint> _modules = new();

	internal ShaderModule* Module(string wgsl)
	{
		lock (_modules)
		{
			if (_modules.TryGetValue(wgsl, out var existing))
			{
				return (ShaderModule*)existing;
			}

			var code = Utf8(wgsl);
			var w = new ShaderModuleWGSLDescriptor { Chain = new ChainedStruct { SType = SType.ShaderModuleWgslDescriptor }, Code = code };
			var d = new ShaderModuleDescriptor { NextInChain = (ChainedStruct*)&w };
			var module = Api.DeviceCreateShaderModule(Dev, &d);
			Marshal.FreeCoTaskMem((nint)code);
			_modules[wgsl] = (nint)module;
			return module;
		}
	}

	private void CreatePipelines()
	{
		var clipLayout = MakeClipPipeLayout();
		var straight = Blend(BlendFactor.SrcAlpha, BlendFactor.OneMinusSrcAlpha, BlendFactor.One, BlendFactor.OneMinusSrcAlpha);   // straight-alpha vertex colours
		var over = Blend(BlendFactor.One, BlendFactor.OneMinusSrcAlpha);   // premultiplied textures
		var replace = Blend(BlendFactor.One, BlendFactor.Zero);
		var dstIn = Blend(BlendFactor.Zero, BlendFactor.SrcAlpha);        // the destination keeps only where the texture has alpha
		var add = Blend(BlendFactor.One, BlendFactor.One);
		const VertexFormat F2 = VertexFormat.Float32x2, F3 = VertexFormat.Float32x3, F4 = VertexFormat.Float32x4;

		const string solid = ClipStructFn + ColoredWgsl;   // pos, colour, coverage uv
		_solid = new(this, solid, clipLayout, straight, ColorFormat, PipelineDepth.None, [F2, F4, F2]);
		_solidDepth = new(this, solid, clipLayout, straight, ColorFormat, PipelineDepth.Test, [F2, F4, F2]);

		const string roundedRect = ClipStructFn + RoundedRectWgsl;   // corner, local p, half size, radii, colour, inner half, inner centre, inner radii
		_roundedRect = new(this, roundedRect, clipLayout, straight, ColorFormat, PipelineDepth.None, [F2, F2, F2, F4, F4, F2, F2, F4]);
		_roundedRectDepth = new(this, roundedRect, clipLayout, straight, ColorFormat, PipelineDepth.Test, [F2, F2, F2, F4, F4, F2, F2, F4]);

		GradBgl = Bgl(UniformEntry(0, ShaderStage.Fragment, GradientUniformBytes), TextureEntry(1, TextureSampleType.Float), SamplerEntry(3));
		const string gradient = ClipStructFn + GradientWgsl;
		var gradientLayout = ColourLayout(GradBgl, ClipBgl, SiteBgl);
		_gradient = new(this, gradient, gradientLayout, straight, ColorFormat, PipelineDepth.None, [F2, F2]);
		_gradientDepth = new(this, gradient, gradientLayout, straight, ColorFormat, PipelineDepth.Test, [F2, F2]);

		ImgBgl = Bgl(TextureEntry(0, TextureSampleType.Float), SamplerEntry(1), UniformEntry(2, ShaderStage.Fragment, ImageUniformBytes));
		const string image = ClipStructFn + NonSeparableBlendWgsl + ImageWgsl;
		var imageLayout = ColourLayout(ImgBgl, ClipBgl, SiteBgl);
		_image = new(this, image, imageLayout, over, ColorFormat, PipelineDepth.None, [F2, F2]);
		_imageDepth = new(this, image, imageLayout, over, ColorFormat, PipelineDepth.Test, [F2, F2]);
		_imageDstIn = new(this, image, imageLayout, dstIn, ColorFormat, PipelineDepth.None, [F2, F2]);
		_imageDstInDepth = new(this, image, imageLayout, dstIn, ColorFormat, PipelineDepth.Test, [F2, F2]);

		_depthPrepass = new(this, DepthPrepassWgsl, PassOnlyLayout(), null, ColorFormat, PipelineDepth.Write, [F3]);

		CoverageSheetBgl = Bgl(StorageEntry(0, ShaderStage.Vertex), StorageEntry(1, ShaderStage.Vertex), UniformEntry(2, ShaderStage.Vertex, 16));
		_coverageSheet = new(this, CoverageSheetWgsl, Layout(CoverageSheetBgl), add, CoverageFormat, PipelineDepth.None, []);
		CoverageResolveSheetBgl = Bgl(TextureEntry(0, TextureSampleType.UnfilterableFloat));
		var resolveLayout = Layout(CoverageResolveSheetBgl);
		_coverageResolveSheet = new(this, CoverageResolveSheetWgsl, resolveLayout, null, ColorFormat, PipelineDepth.None, [F2, F2, F2]);
		_coverageResolveMask = new(this, CoverageResolveSheetWgsl, resolveLayout, null, MaskFormat, PipelineDepth.None, [F2, F2, F2]);

		// The effect-graph stages emit the composited pixel, so they replace.
		_blur = new(this, BlurWgsl, null, null, DefaultColorFormat, PipelineDepth.None, []);
		_blurMask = new(this, BlurWgsl, null, null, MaskFormat, PipelineDepth.None, []);
		_compositeSrcOver = new(this, CompositeWgsl, null, over, ColorFormat, PipelineDepth.None, []);
		_compositeBlend = new(this, NonSeparableBlendWgsl + CompositeBlendWgsl, null, replace, ColorFormat, PipelineDepth.None, []);
		_effectCombine = new(this, EffectCombineWgsl, null, replace, ColorFormat, PipelineDepth.None, []);
		_colorFunc = new(this, ColorFuncWgsl, null, replace, ColorFormat, PipelineDepth.None, []);
		_effectNoise = new(this, EffectNoiseWgsl, null, replace, ColorFormat, PipelineDepth.None, []);
		// Replace, so the fill writes the colour and its alpha exactly as a load-op clear would.
		_clearRect = new(this, ClearRectWgsl, null, replace, ColorFormat, PipelineDepth.None, []);

		_pipelines =
		[
			// Quick ones that text and every window pass need, then the window pass' own, then the rest.
			_coverageSheet, _coverageResolveMask, _depthPrepass,
			_solidDepth, _roundedRectDepth, _imageDepth, _gradientDepth,
			_clearRect, _solid, _roundedRect, _image, _gradient,
			_coverageResolveSheet, _blurMask, _blur, _imageDstInDepth, _imageDstIn,
			_compositeSrcOver, _compositeBlend, _effectCombine, _colorFunc, _effectNoise,
		];
		_pipelinesStarted = Stopwatch.GetTimestamp();
		_unsettled = _pipelines.Length;

		if (OperatingSystem.IsBrowser())
		{
			StartAll(_pipelines);
		}
		else if (WebGpuLoader.IsDawn)
		{
			// Two pipelines of one shader would both compile it, so the second is held back until the first has.
			var shaders = new HashSet<string>();
			var first = new List<WebGpuPipeline>();
			foreach (var pipeline in _pipelines)
			{
				pipeline.Announce();
				if (shaders.Add(pipeline.Shader))
				{
					first.Add(pipeline);
				}
			}

			_ = Task.Run(() => StartAll(first));
		}
		else
		{
			// wgpu-native has no background creation.
			foreach (var pipeline in _pipelines)
			{
				_ = pipeline.Handle;
				OnPipelineSettled(pipeline);
			}
		}

		CreateSamplers();
	}

	private static void StartAll(IReadOnlyList<WebGpuPipeline> pipelines)
	{
		foreach (var pipeline in pipelines)
		{
			pipeline.Announce();
			pipeline.Start();
		}
	}

	/// <summary>
	/// True once no pipeline a frame is likely to draw with is still being created. The browser cannot wait for one in the
	/// middle of a frame, so its first frames are held until then.
	/// </summary>
	internal bool ArePipelinesReady
	{
		get
		{
			if (!_arePipelinesReady)
			{
				// Up to the effects, which few apps use: a draw that needs one earlier creates it itself.
				foreach (var pipeline in _pipelines.AsSpan(0, Array.IndexOf(_pipelines, _coverageResolveSheet) + 1))
				{
					if (!pipeline.IsSettled)
					{
						return false;
					}
				}

				_arePipelinesReady = true;
			}

			return true;
		}
	}

	private bool _arePipelinesReady;

	/// <summary>Waits until every pipeline exists and what was needed to create them is freed.</summary>
	internal void WaitForPipelines() => _pipelinesCreated.Wait();

	private readonly ManualResetEventSlim _pipelinesCreated = new();

	internal void OnPipelineSettled(WebGpuPipeline pipeline)
	{
		var isLast = Interlocked.Decrement(ref _unsettled) == 0;
		if (OperatingSystem.IsBrowser() || !WebGpuLoader.IsDawn)
		{
			if (isLast)
			{
				OnPipelinesCreated();
			}
		}
		else if (isLast)
		{
			// Off Dawn's thread, which may hold its locks while it calls back.
			_ = Task.Run(OnPipelinesCreated);
		}
		else
		{
			StartNext(pipeline);
		}
	}

	private void OnPipelinesCreated()
	{
		lock (_modules)
		{
			foreach (var module in _modules.Values)
			{
				Api.ShaderModuleRelease((ShaderModule*)module);
			}

			_modules.Clear();
		}

		var shaders = WebGpuLoader.IsDawn ? $", shaders: {WebGpuShaderCache.Hits} reused, {WebGpuShaderCache.Misses} compiled" : "";
		Console.WriteLine($"[webgpu] {_pipelines.Length} pipelines created in {Stopwatch.GetElapsedTime(_pipelinesStarted).TotalMilliseconds:F0} ms{shaders}");
		WebGpuShaderCache.Trim();
		_pipelinesCreated.Set();
	}

	// Starts the pipelines held back for this one's shader, off Dawn's thread too.
	private void StartNext(WebGpuPipeline settled)
	{
		List<WebGpuPipeline> next = null;
		var isFirst = true;
		foreach (var pipeline in _pipelines)
		{
			if (pipeline.Shader != settled.Shader)
			{
				continue;
			}

			if (isFirst && pipeline != settled)
			{
				return;   // it was held back itself
			}

			if (!isFirst)
			{
				(next ??= new()).Add(pipeline);
			}

			isFirst = false;
		}

		if (next is not null)
		{
			_ = Task.Run(() => StartAll(next));
		}
	}
}
