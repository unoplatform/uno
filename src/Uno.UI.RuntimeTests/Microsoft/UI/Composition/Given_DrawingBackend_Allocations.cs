#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
#if HAS_UNO && __SKIA__
using System;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Colors = Microsoft.UI.Colors;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

/// <summary>
/// The managed memory a WebGPU repaint costs. Content is re-recorded whenever it changes (a selection moves, a caret
/// blinks), and the backend then builds the recording's geometry, so what each step allocates has to follow the
/// draw calls made, not the glyphs or fills they carry.
/// </summary>
[TestClass]
[RunsOnUIThread]
[BackendCondition(ConditionMode.Include, RuntimeTestBackends.WebGpu)]
public class Given_DrawingBackend_Allocations
{
#if HAS_UNO && __SKIA__
	private const int Width = 800, Height = 600;

	// Every bound below is on GROWTH: the bytes a large run adds over a small run of the same content, divided by
	// the items it adds. Fixed costs (the frame, the surface, the run's own objects) cancel, so the bounds hold
	// wherever those differ: a 64-bit runtime, WebAssembly's 32-bit references, and the Mono interpreter and AOT of
	// the mobile targets, none of which allocate per item where the desktop JIT does not.

	// Per glyph, a run keeps one copy of its instance (a geometry reference and a Vector2: 16 bytes on a 64-bit
	// runtime, 12 on WebAssembly); everything else is per run, or per batch of up to 256 glyphs (an op, a vertex
	// range and its site data: about 10 bytes a glyph). Measured: 26 to 28 on desktop, 17 on WebAssembly.
	private const double MaxBytesPerGlyph = 36;

	// Per character, on top of the glyph run above: the text engine's layout walk (about 50 bytes, which the Skia
	// backend pays as well) and the shared glyph-run builder's element (32 bytes on 64-bit). The test's text is
	// Latin in one font, so a character is a glyph on every target. Measured: 104 on desktop, 81 on WebAssembly.
	private const double MaxTextBytesPerCharacter = 200;

	// The recording keeps a command per DrawRect (the fill's corners, colour and clip: about 140 bytes), so only
	// building it is held to nothing per fill. Measured: 0.
	private const double MaxBuildBytesPerFill = 8;

	// A replay of unchanged content builds nothing, so it costs what a frame with nothing in it costs, plus its
	// reference to the recording.
	private const long MaxReplayOverEmptyFrame = 1024;

	// Between replaying 2,000 and 20,000 unchanged glyphs: the replay reads the built geometry and adds nothing per
	// glyph, so only noise of a few objects may differ.
	private const long MaxReplayGrowth = 1024;

	// A fill drawn as one large fan stages its vertices in the frame's scratch buffer, then uploads them. A rebuild of a
	// recording made of one such fill reuses the scratch and uploads the vertices from it: what it allocates is the op,
	// not the vertices again (two 32 MB arrays for the stroke below, one to stage it and one to pack it).
	private const long MaxLargeFanRebuildBytes = 4L * 1024 * 1024;

	// Fill content unique to this process and to each recording, retries included: the arena shares the geometry of
	// identical fill-only recordings, and content an earlier test recorded would leave nothing to build.
	private static readonly Windows.UI.Color _fillColor = Windows.UI.Color.FromArgb(255, (byte)Random.Shared.Next(256), (byte)Random.Shared.Next(256), (byte)Random.Shared.Next(256));
	private static int _fillPhase;

	[TestMethod]
	public async Task When_Glyph_Run_ReRecorded_Then_Allocation_Does_Not_Grow_Per_Glyph()
	{
		var factory = await LoadFactory();
		var shapes = GlyphShapes();
		var small = Placed(shapes, 2_000);
		var large = Placed(shapes, 20_000);

		var smallBytes = await MinBytes(() => RecordAndRender(factory, small));
		var largeBytes = await MinBytes(() => RecordAndRender(factory, large));

		var perGlyph = (largeBytes - smallBytes) / (double)(large.Length - small.Length);
		Assert.IsTrue(perGlyph <= MaxBytesPerGlyph, $"Re-recording and building a glyph run allocates {perGlyph:0.0} bytes per glyph ({smallBytes} B for {small.Length}, {largeBytes} B for {large.Length}); at most {MaxBytesPerGlyph} expected.");
	}

	[TestMethod]
	public async Task When_Unchanged_Run_Replayed_Then_Nothing_Is_Allocated_Per_Glyph()
	{
		var factory = await LoadFactory();
		var shapes = GlyphShapes();
		using var small = Record(factory, Placed(shapes, 2_000));
		using var large = Record(factory, Placed(shapes, 20_000));

		using var empty = factory.CreateRecording().Finish();

		var emptyBytes = await MinBytes(() => Render(factory, empty));
		var smallBytes = await MinBytes(() => Render(factory, small));
		var largeBytes = await MinBytes(() => Render(factory, large));

		Assert.IsTrue(largeBytes - smallBytes <= MaxReplayGrowth, $"Replaying an unchanged recording allocates {smallBytes} B for 2,000 glyphs and {largeBytes} B for 20,000; at most {MaxReplayGrowth} B more expected.");
		Assert.IsTrue(largeBytes - emptyBytes <= MaxReplayOverEmptyFrame, $"Replaying an unchanged recording allocates {largeBytes} B, against {emptyBytes} B for a frame with nothing in it; at most {MaxReplayOverEmptyFrame} B more expected.");
	}

	[TestMethod]
	public async Task When_Fills_ReRecorded_Then_Building_Them_Allocates_Nothing_Per_Fill()
	{
		var factory = await LoadFactory();
		// Recorded outside the measure, and moved a little each time, retries included: the arena shares the geometry
		// of identical fill-only recordings, which would leave nothing to build.
		Task<long> BuildBytes(int count) => MinBytes(() => RecordFills(factory, count, ++_fillPhase, _fillColor), record => Render(factory, record));

		var small = await BuildBytes(1_000);
		var large = await BuildBytes(10_000);

		var perFill = (large - small) / 9_000.0;
		Assert.IsTrue(perFill <= MaxBuildBytesPerFill, $"Building recorded fills allocates {perFill:0.0} bytes per fill ({small} B for 1,000, {large} B for 10,000); at most {MaxBuildBytesPerFill} expected.");
	}

	[TestMethod]
	public async Task When_Long_Text_Selection_Changes_Then_Repaint_Allocation_Is_Bounded_Per_Character()
	{
		async Task<long> RepaintBytes(int length)
		{
			var text = new TextBlock { IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap, Text = Words(length) };
			var root = new ScrollViewer { Width = 480, Height = 320, Content = text };
			await UITestHelper.Load(root);
			var factory = root.Visual.CompositionTarget!.Renderer!;
			var k = 0;
			return await MinBytes(() =>
			{
				k++;
				text.Selection = new TextBlock.Range(k % 50, k % 50 + 3);
				factory.RenderOffscreen(480, 320, session => root.Visual.RenderRootVisual(session, offsetOverride: Vector2.Zero)).Dispose();
			});
		}

		var small = await RepaintBytes(2_000);
		var large = await RepaintBytes(20_000);

		var perCharacter = (large - small) / 18_000.0;
		Assert.IsTrue(perCharacter <= MaxTextBytesPerCharacter, $"A repaint after a selection change allocates {perCharacter:0.0} bytes per character ({small} B at 2,000 characters, {large} B at 20,000); at most {MaxTextBytesPerCharacter} expected.");
	}

	[TestMethod]
	public async Task When_Large_Fan_ReRecorded_Then_Its_Vertices_Are_Not_Allocated_Again()
	{
		var factory = await LoadFactory();
		// 2,500 polylines of 40 points, one stroke: one fan of about 600,000 vertices. Recorded outside the measure, in
		// a new colour each time, so no earlier build can be shared and each render rebuilds the fan.
		var zigzags = Zigzags(2_500);
		// The scratch is kept while large fills come less than a second apart: widened, so a slow machine's iterations
		// still count as consecutive.
		var device = Type.GetType("Uno.UI.Composition.WebGpu.WebGpuDevice, Uno.UI.Composition.WebGpu", throwOnError: true)!;
		var idle = device.GetProperty("BigScratchIdleTicks", BindingFlags.NonPublic | BindingFlags.Static)!;
		var savedIdle = (long)idle.GetValue(null)!;
		idle.SetValue(null, 60 * System.Diagnostics.Stopwatch.Frequency);
		long bytes;
		try
		{
			bytes = await MinBytes(() => RecordStroke(factory, zigzags, (byte)(++_fillPhase), 1.5f), record => Render(factory, record));
		}
		finally
		{
			idle.SetValue(null, savedIdle);
		}

		Assert.IsTrue(bytes <= MaxLargeFanRebuildBytes, $"Rebuilding a stroke of 2,500 polylines allocates {bytes} B; at most {MaxLargeFanRebuildBytes} B expected.");
	}

	[TestMethod]
	public async Task When_An_Op_Is_Larger_Than_A_Chunk_Then_It_And_The_Ops_Around_It_Are_Drawn()
	{
		var factory = await LoadFactory();

		// The stroke of 2,500 polylines is one op past an arena chunk, uploaded in a chunk of its own between the rects
		// packed before and after it: each has to be drawn from its own chunk and offset. It is replayed a second time
		// moved up so that its last polyline lands at y = 20, between the first replay's first two: its tail is checked too.
		var recorder = factory.CreateRecording();
		recorder.DrawRect(new Rect(0, 0, Width, Height), Colors.White);
		recorder.DrawRect(new Rect(600, 10, 40, 40), Colors.Blue);
		recorder.StrokePath(Zigzags(2_500), Colors.Red, 4f);
		recorder.DrawRect(new Rect(600, 100, 40, 40), Colors.Lime);
		using var record = recorder.Finish();
		using var texture = factory.RenderOffscreen(Width, Height, session =>
		{
			record.Replay(session);
			session.Save();
			session.Translate(0, -20 * 2_499 + 10);
			record.Replay(session);
			session.Restore();
		});
		using var image = await factory.SnapshotAsync(texture);
		var pixels = new byte[Width * Height * 4];
		image.CopyPixels(pixels);

		Assert.IsTrue(Near(pixels, Width, 620, 30, Colors.Blue), "The rect packed before the stroke is wrong.");
		// On the first polyline's second segment, inside the 4 px pen; then the last polyline's, from the second replay;
		// then the background below it.
		Assert.IsTrue(Near(pixels, Width, 36, 11, Colors.Red), "The stroke's head is not drawn.");
		Assert.IsTrue(Near(pixels, Width, 36, 21, Colors.Red), "The stroke's tail is not drawn.");
		Assert.IsTrue(Near(pixels, Width, 36, 26, Colors.White), "The stroke is drawn out of place.");
		Assert.IsTrue(Near(pixels, Width, 620, 120, Colors.Lime), "The rect packed after the stroke is wrong.");
	}

	// Content large enough to cross what a build splits it into: glyphs past several 1 MB vertex chunks and spread
	// over several atlas pages, and rects past one coalesced op and one chunk. Every item is checked against what it
	// is known to draw, so a range bound to the wrong chunk or a batch sampling the wrong page shows up as items
	// drawn wrong or not at all.
	[TestMethod]
	public async Task When_Content_Spans_Chunks_And_Atlas_Pages_Then_Every_Item_Is_Drawn()
	{
		var (wrongGlyphs, wrongRects) = await DrawChunkedScene(await LoadFactory());

		Assert.AreEqual(0, wrongGlyphs, $"{wrongGlyphs} of {ChunkedGlyphs} glyphs were drawn wrong.");
		Assert.AreEqual(0, wrongRects, $"{wrongRects} of {ChunkedRects} rects were drawn wrong.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)] // the browser's queue writes aren't batched
	public async Task When_A_Submit_Writes_More_Than_The_Upload_Cap_Then_It_Is_Staged_In_Parts()
	{
		var factory = await LoadFactory();

		// The desktop batches a submit's queue writes under 1 MB into one staging buffer, so a recording's vertex chunks
		// (each just under 1 MB) are batched. Past the device's buffer limit that buffer is invalid and wgpu aborts the
		// process at the submit: the batch is staged in parts of at most a cap. At a 1 MB cap, a scene of several vertex
		// chunks needs several parts, and every item is drawn right only if they all land, in order.
		var uploads = Type.GetType("Uno.UI.Composition.WebGpu.SilkCompat.Xlate, Uno.UI.Composition.WebGpu.Init", throwOnError: true)!;
		var cap = uploads.GetProperty("MaxBatchedUploadBytes", BindingFlags.NonPublic | BindingFlags.Static)!;
		var largest = uploads.GetProperty("LargestStagingBytes", BindingFlags.NonPublic | BindingFlags.Static)!;
		var savedCap = (int)cap.GetValue(null)!;
		var savedLargest = (long)largest.GetValue(null)!;
		const int Cap = 1 << 20;
		cap.SetValue(null, Cap);
		largest.SetValue(null, 0L);
		try
		{
			var (wrongGlyphs, wrongRects) = await DrawChunkedScene(factory);

			var staged = (long)largest.GetValue(null)!;
			Assert.AreEqual(0, wrongGlyphs, $"{wrongGlyphs} of {ChunkedGlyphs} glyphs were drawn wrong.");
			Assert.AreEqual(0, wrongRects, $"{wrongRects} of {ChunkedRects} rects were drawn wrong.");
			Assert.IsTrue(staged > 0, "No write was staged: the uploads were not batched.");
			Assert.IsTrue(staged <= Cap, $"A staging buffer of {staged} B was made; at most {Cap} B expected.");
		}
		finally
		{
			cap.SetValue(null, savedCap);
			largest.SetValue(null, savedLargest);
		}
	}

	[TestMethod]
	public async Task When_A_Recorded_Op_Is_Past_The_Buffer_Limit_Then_It_Alone_Is_Skipped()
	{
		var factory = await LoadFactory();

		// A buffer past the device's limit is refused rather than created invalid. With the limit lowered to 512 KB, a
		// recorded stroke of 200 polylines (about 1.5 MB of vertices) is refused; the per-frame fill and rects drawn
		// around it share the pass's buffers, which the refused op must not draw from.
		var pool = Type.GetType("Uno.UI.Composition.WebGpu.WebGpuBufferPool, Uno.UI.Composition.WebGpu", throwOnError: true)!;
		var limit = pool.GetProperty("MaxBufferBytes", BindingFlags.NonPublic | BindingFlags.Static)!;
		var savedLimit = (long)limit.GetValue(null)!;
		using var stroke = RecordStroke(factory, Zigzags(200), 255, 4f);
		var triangle = GeometryFactory.Current.CreatePathBuilder();
		triangle.MoveTo(new Vector2(600, 200));
		triangle.LineTo(new Vector2(640, 200));
		triangle.LineTo(new Vector2(600, 240));
		triangle.Close();
		var fill = triangle.Build();
		// The buffer limit's once-per-process log flag, cleared so that this refusal sets it: proof the stroke was refused,
		// not left out for another reason.
		var logged = pool.GetField("_bufferLimitLogged", BindingFlags.NonPublic | BindingFlags.Static)!;
		var savedLogged = (bool)logged.GetValue(null)!;
		logged.SetValue(null, false);
		ITexture texture;
		bool refused;
		limit.SetValue(null, 512L * 1024);
		try
		{
			texture = factory.RenderOffscreen(Width, Height, session =>
			{
				session.DrawRect(new Rect(0, 0, Width, Height), Colors.White);
				session.DrawPath(fill, Colors.Magenta);
				session.DrawRect(new Rect(600, 10, 40, 40), Colors.Blue);
				stroke.Replay(session);
				session.DrawRect(new Rect(600, 100, 40, 40), Colors.Lime);
			});
		}
		finally
		{
			// Restored before the await, during which the window's own frames are built.
			limit.SetValue(null, savedLimit);
			refused = (bool)logged.GetValue(null)!;
			logged.SetValue(null, savedLogged || refused);
		}

		using (texture)
		{
			using var image = await factory.SnapshotAsync(texture);
			var pixels = new byte[Width * Height * 4];
			image.CopyPixels(pixels);

			Assert.IsTrue(refused, "No buffer was refused.");
			Assert.IsTrue(Near(pixels, Width, 610, 215, Colors.Magenta), "The fill drawn before the refused stroke is missing.");
			Assert.IsTrue(Near(pixels, Width, 620, 30, Colors.Blue), "The rect drawn before the refused stroke is missing.");
			Assert.IsTrue(Near(pixels, Width, 620, 120, Colors.Lime), "The rect drawn after the refused stroke is missing.");
			// On the stroke's first segment (its 4 px pen covers the pixel), and on the background between polylines.
			Assert.IsTrue(Near(pixels, Width, 36, 11, Colors.White), "The refused stroke drew something.");
			Assert.IsTrue(Near(pixels, Width, 36, 20, Colors.White), "Something was drawn between the stroke's polylines.");
		}
	}

	[TestMethod]
	public async Task When_A_Bake_Is_Past_The_Storage_Binding_Limit_Then_It_Is_Skipped()
	{
		var factory = await LoadFactory();

		// A bake binds its edges whole as a storage buffer, whose limit is half the buffer limit: past it, the bind
		// group fails validation. With the binding limit lowered to 256 KB, 2,000 new glyphs of 32 edges each (about
		// 1 MB of edges, in one batch) are refused, and the rects drawn around them are still drawn.
		var pool = Type.GetType("Uno.UI.Composition.WebGpu.WebGpuBufferPool, Uno.UI.Composition.WebGpu", throwOnError: true)!;
		var limit = pool.GetProperty("MaxStorageBindingBytes", BindingFlags.NonPublic | BindingFlags.Static)!;
		var savedLimit = (long)limit.GetValue(null)!;
		const int Glyphs = 2_000, Columns = 50, Pitch = 14;
		var glyphs = new PathInstance[Glyphs];
		for (var i = 0; i < Glyphs; i++)
		{
			// Variants the other tests don't draw, so each glyph is baked here.
			glyphs[i] = new PathInstance(CellGlyph(hole: i % 9, variant: 4_000 + i), new Vector2(1 + (i % Columns) * Pitch, 1 + (i / Columns) * Pitch));
		}
		// The binding limit's own log flag: the buffer limit's may already be set.
		var logged = pool.GetField("_bindingLimitLogged", BindingFlags.NonPublic | BindingFlags.Static)!;
		var savedLogged = (bool)logged.GetValue(null)!;
		logged.SetValue(null, false);
		IRenderRecord record;
		ITexture texture;
		bool refused;
		limit.SetValue(null, 256L * 1024);
		try
		{
			// Recorded here too: no window frame may bake the glyphs while the limit is lowered.
			record = Record(factory, glyphs);
			texture = factory.RenderOffscreen(Width, Height, session =>
			{
				session.DrawRect(new Rect(0, 0, Width, Height), Colors.White);
				session.DrawRect(new Rect(720, 10, 40, 40), Colors.Blue);
				record.Replay(session);
				session.DrawRect(new Rect(720, 100, 40, 40), Colors.Lime);
			});
		}
		finally
		{
			limit.SetValue(null, savedLimit);
			refused = (bool)logged.GetValue(null)!;
			logged.SetValue(null, savedLogged || refused);
		}

		using (record)
		using (texture)
		{
			using var image = await factory.SnapshotAsync(texture);
			var pixels = new byte[Width * Height * 4];
			image.CopyPixels(pixels);

			Assert.IsTrue(refused, "No buffer was refused.");
			Assert.IsTrue(Near(pixels, Width, 740, 30, Colors.Blue), "The rect drawn before the refused bake is missing.");
			Assert.IsTrue(Near(pixels, Width, 740, 120, Colors.Lime), "The rect drawn after the refused bake is missing.");
		}
	}

	private const int ChunkedGlyphs = 12_000, ChunkedRects = 2_000;

	// Glyphs over three atlas pages and three vertex chunks, then rects past one op and one chunk: how many are drawn wrong.
	private static async Task<(int wrongGlyphs, int wrongRects)> DrawChunkedScene(IDrawingFactory factory)
	{

		// 12,000 glyphs of 12 x 12 pixels, each three by three cells with one cell left empty, at whole pixels. Each
		// differs from the others in its last edge by a small fraction, so each is an atlas entry of its own: about
		// 210 texels, so the glyphs need three pages, and 48 floats a quad, so their vertices need three chunks.
		const int Glyphs = ChunkedGlyphs, Columns = 100, Pitch = 14;
		var glyphs = new PathInstance[Glyphs];
		for (var i = 0; i < Glyphs; i++)
		{
			glyphs[i] = new PathInstance(CellGlyph(hole: i % 9, variant: i % 4000), new Vector2(1 + (i % Columns) * Pitch, 1 + (i / Columns) * Pitch));
		}
		var glyphWidth = Columns * Pitch;
		var glyphHeight = (Glyphs / Columns) * Pitch;
		var recorder = factory.CreateRecording();
		recorder.DrawRect(new Rect(0, 0, glyphWidth, glyphHeight), Colors.White);
		recorder.DrawPaths(glyphs, Colors.Black);
		var wrongGlyphs = await CountWrong(factory, recorder.Finish(), glyphWidth, glyphHeight, Glyphs, (pixels, i) =>
		{
			int x0 = 1 + (i % Columns) * Pitch, y0 = 1 + (i / Columns) * Pitch;
			for (var cell = 0; cell < 9; cell++)
			{
				var expected = cell == i % 9 ? Colors.White : Colors.Black;
				if (!Near(pixels, glyphWidth, x0 + (cell % 3) * 4 + 2, y0 + (cell / 3) * 4 + 2, expected))
				{
					return true;
				}
			}
			return false;
		});

		// 2,000 rects in five colours: past the 1,985 rects one op takes, and past one chunk.
		const int Rects = ChunkedRects, RectColumns = 50, RectPitch = 10;
		var palette = new[] { Colors.Red, Colors.Lime, Colors.Blue, Colors.Magenta, Colors.Cyan };
		var rectWidth = RectColumns * RectPitch;
		var rectHeight = (Rects / RectColumns) * RectPitch;
		recorder = factory.CreateRecording();
		recorder.DrawRect(new Rect(0, 0, rectWidth, rectHeight), Colors.White);
		for (var i = 0; i < Rects; i++)
		{
			recorder.DrawRect(new Rect((i % RectColumns) * RectPitch + 1, (i / RectColumns) * RectPitch + 1, 8, 8), palette[i % palette.Length]);
		}
		var wrongRects = await CountWrong(factory, recorder.Finish(), rectWidth, rectHeight, Rects,
			(pixels, i) => !Near(pixels, rectWidth, (i % RectColumns) * RectPitch + 5, (i / RectColumns) * RectPitch + 5, palette[i % palette.Length]));

		return (wrongGlyphs, wrongRects);
	}

	private static async Task<int> CountWrong(IDrawingFactory factory, IRenderRecord record, int width, int height, int count, Func<byte[], int, bool> isWrong)
	{
		using (record)
		{
			using var texture = factory.RenderOffscreen(width, height, session => record.Replay(session));
			using var image = await factory.SnapshotAsync(texture);
			var pixels = new byte[width * height * 4];
			image.CopyPixels(pixels);
			var wrong = 0;
			for (var i = 0; i < count; i++)
			{
				if (isWrong(pixels, i))
				{
					wrong++;
				}
			}
			return wrong;
		}
	}

	// BGRA, as snapshots are.
	private static bool Near(byte[] pixels, int width, int x, int y, Windows.UI.Color expected)
	{
		var at = (y * width + x) * 4;
		return Math.Abs(pixels[at] - expected.B) <= 40 && Math.Abs(pixels[at + 1] - expected.G) <= 40 && Math.Abs(pixels[at + 2] - expected.R) <= 40;
	}

	// Three by three cells of 4 pixels, one left empty; the last cell's far edge moved by a fraction too small to
	// see, so each variant has an outline (and so an atlas entry) of its own.
	private static IGeometry CellGlyph(int hole, int variant)
	{
		var builder = GeometryFactory.Current.CreatePathBuilder();
		var last = hole == 8 ? 7 : 8;
		for (var cell = 0; cell < 9; cell++)
		{
			if (cell == hole)
			{
				continue;
			}
			float x = (cell % 3) * 4, y = (cell / 3) * 4;
			var right = x + 4 + (cell == last ? (variant + 1) * 1e-5f : 0f);
			builder.MoveTo(new Vector2(x, y));
			builder.LineTo(new Vector2(right, y));
			builder.LineTo(new Vector2(right, y + 4));
			builder.LineTo(new Vector2(x, y + 4));
			builder.Close();
		}
		return builder.Build();
	}

	private static async Task<IDrawingFactory> LoadFactory()
	{
		var host = new Border { Width = 20, Height = 20, Background = new SolidColorBrush(Colors.White) };
		await UITestHelper.Load(host);
		return host.Visual.CompositionTarget!.Renderer!;
	}

	// The smallest of several runs, a frame between each: offscreen renders with no frame in between pile up on the
	// device. The first runs bake the atlas and warm the pools.
	private static Task<long> MinBytes(Action action)
		=> MinBytes<object?>(() => null, _ => action());

	// As above, with what the action works on made outside the measure and disposed after it.
	private static async Task<long> MinBytes<T>(Func<T> setup, Action<T> action)
	{
		var min = long.MaxValue;
		for (var i = 0; i < 6; i++)
		{
			await NextFrame();
			var subject = setup();
			var before = GC.GetAllocatedBytesForCurrentThread();
			action(subject);
			var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			(subject as IDisposable)?.Dispose();
			if (i >= 2)
			{
				min = Math.Min(min, bytes);
			}
		}
		return min;
	}

	private static async Task NextFrame()
	{
		try
		{
			await UITestHelper.WaitForRender(1, 200);
		}
		catch (Exception)
		{
			// No frame was due; the wait still let the device retire its work.
		}
	}

	// Glyph-sized outlines with curves, so they are drawn from the coverage atlas as text is.
	private static IGeometry[] GlyphShapes()
	{
		var shapes = new IGeometry[26];
		for (var i = 0; i < shapes.Length; i++)
		{
			var w = 4f + i % 5;
			var builder = GeometryFactory.Current.CreatePathBuilder();
			builder.MoveTo(new Vector2(0, 0));
			builder.CubicTo(new Vector2(w, -2), new Vector2(w + 1, 4 + i % 3), new Vector2(w, 9));
			builder.LineTo(new Vector2(1, 9));
			builder.Close();
			shapes[i] = builder.Build();
		}
		return shapes;
	}

	private static PathInstance[] Placed(IGeometry[] shapes, int count)
	{
		var placed = new PathInstance[count];
		for (var i = 0; i < count; i++)
		{
			placed[i] = new PathInstance(shapes[(i * 7) % shapes.Length], new Vector2((i % 80) * 9.37f, (i / 80) * 12 % Height));
		}
		return placed;
	}

	private static IRenderRecord Record(IDrawingFactory factory, PathInstance[] glyphs)
	{
		var recorder = factory.CreateRecording();
		recorder.DrawPaths(glyphs, Colors.Black);
		return recorder.Finish();
	}

	private static void RecordAndRender(IDrawingFactory factory, PathInstance[] glyphs)
	{
		using var record = Record(factory, glyphs);
		Render(factory, record);
	}

	// Polylines of 40 points, 20 px apart, the first at y = 10: one fan of about 240 vertices a polyline when stroked.
	private static IGeometry Zigzags(int count)
	{
		var builder = GeometryFactory.Current.CreatePathBuilder();
		for (var i = 0; i < count; i++)
		{
			builder.MoveTo(new Vector2(20, 10 + 20 * i));
			for (var k = 1; k <= 40; k++)
			{
				builder.LineTo(new Vector2(20 + 11 * k, 10 + 20 * i + (k % 2 == 0 ? 0 : 3)));
			}
		}
		return builder.Build();
	}

	private static IRenderRecord RecordStroke(IDrawingFactory factory, IGeometry geometry, byte red, float thickness)
	{
		var recorder = factory.CreateRecording();
		recorder.StrokePath(geometry, Windows.UI.Color.FromArgb(255, red, 0, 0), thickness);
		return recorder.Finish();
	}

	private static IRenderRecord RecordFills(IDrawingFactory factory, int count, int phase, Windows.UI.Color color)
	{
		var recorder = factory.CreateRecording();
		// A recording of rects alone is drawn straight into the first frame that replays it, and built only if a later
		// frame replays it too. A path makes it one that is built at once, which is what this measures.
		var path = GeometryFactory.Current.CreatePathBuilder();
		path.MoveTo(new Vector2(600, 200));
		path.LineTo(new Vector2(640, 200));
		path.LineTo(new Vector2(600, 240));
		path.Close();
		recorder.DrawPath(path.Build(), color);
		for (var i = 0; i < count; i++)
		{
			recorder.DrawRect(new Rect((i % 100) * 4 + phase / 64.0, (i / 100) * 4 % Height, 3, 3), color);
		}
		return recorder.Finish();
	}

	// The recording nested as a visual's content is, so it is built into geometry it keeps.
	private static void Render(IDrawingFactory factory, IRenderRecord record)
		=> factory.RenderOffscreen(Width, Height, session => record.Replay(session)).Dispose();

	private static string Words(int length)
	{
		var words = "lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor incididunt ut labore".Split(' ');
		var text = new StringBuilder();
		for (var i = 0; text.Length < length; i++)
		{
			text.Append(words[i * 7 % words.Length]).Append(' ');
		}
		text.Length = length;
		return text.ToString();
	}
#endif
}
