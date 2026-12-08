#nullable enable

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using SkiaSharp;
using Uno.Foundation.Logging;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// Opt-in screen recording of the frames the host presents, for consoles where no system capture API is
/// available to a UWP app (<c>AppRecordingManager</c> is desktop-only). Enabled by a <c>LocalState\uno-record</c>
/// file holding the duration in seconds, optionally followed by <c>manual</c> (then the demo script's
/// <c>record start</c> starts it) and <c>fps=N</c> (encodes at most N frames a second, to leave the app its CPU). Frames are JPEG-encoded off the render thread into <c>LocalState\capture\</c>:
/// <c>frames.mjpeg</c>, <c>frames.idx</c> (presentation times) and a <c>done</c> marker once finished.
/// </summary>
internal sealed class UwpFrameRecorder
{
	internal const string FlagFileName = "uno-record";
	private const int JpegQuality = 88;
	private const int MaxQueuedFrames = 12;

	private readonly string _folder;
	private readonly TimeSpan _duration;
	private readonly BlockingCollection<Frame> _queue = new(MaxQueuedFrames);
	private readonly ConcurrentBag<byte[]> _pool = new();
	private readonly object _writeGate = new();
	private readonly Thread[] _encoders;
	private readonly double _minIntervalMs;

	private FileStream? _data;
	private StreamWriter? _index;
	private long _startTimestamp;
	private int _state; // 0 armed, 1 recording, 2 stopped
	private int _sequence;
	private int _dropped;
	private Timer? _stopTimer;
	private long _copyTicks;
	private long _encodeTicks;

	private double _lastKeptMs = double.MinValue;

	private UwpFrameRecorder(string folder, TimeSpan duration, bool manual, double maxFps)
	{
		_minIntervalMs = maxFps > 0 ? 1000 / maxFps - 2 : 0;
		_folder = folder;
		_duration = duration;
		AutoStart = !manual;
		_encoders = new Thread[Math.Clamp(Environment.ProcessorCount / 2, 2, 4)];
	}

	/// <summary>The process-wide recorder, or <see langword="null"/> when recording isn't enabled.</summary>
	public static UwpFrameRecorder? Current { get; private set; }

	/// <summary>Starts on the first presented frame instead of waiting for <see cref="Start"/>.</summary>
	public bool AutoStart { get; }

	/// <summary>Whether the next presented frame should be captured. Render thread.</summary>
	public bool WantsFrame
	{
		get
		{
			if (Volatile.Read(ref _state) == 0 && AutoStart)
			{
				Start();
			}

			return Volatile.Read(ref _state) == 1;
		}
	}

	public static void TryInitialize(string applicationDataRootPath)
	{
		try
		{
			var localState = Path.Combine(applicationDataRootPath, "LocalState");
			var flag = Path.Combine(localState, FlagFileName);
			if (Current is not null || !File.Exists(flag))
			{
				return;
			}

			var parts = File.ReadAllText(flag).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
			var seconds = parts.Length > 0 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 60;
			var manual = Array.Exists(parts, p => p.Equals("manual", StringComparison.OrdinalIgnoreCase));
			var fpsPart = Array.Find(parts, p => p.StartsWith("fps=", StringComparison.OrdinalIgnoreCase));
			var maxFps = fpsPart is not null && double.TryParse(fpsPart[4..], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0;

			var folder = Path.Combine(localState, "capture");
			if (Directory.Exists(folder))
			{
				Directory.Delete(folder, recursive: true);
			}

			Directory.CreateDirectory(folder);
			Current = new UwpFrameRecorder(folder, TimeSpan.FromSeconds(seconds), manual, maxFps);
		}
		catch (Exception e)
		{
			typeof(UwpFrameRecorder).LogWarn()?.Warn($"Screen recording is unavailable: {e.Message}");
		}
	}

	/// <summary>Starts recording, if it hasn't started yet. Any thread.</summary>
	public void Start()
	{
		if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
		{
			return;
		}

		_data = new FileStream(Path.Combine(_folder, "frames.mjpeg"), FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
		_index = new StreamWriter(new FileStream(Path.Combine(_folder, "frames.idx"), FileMode.Create, FileAccess.Write, FileShare.Read), Encoding.UTF8);
		_startTimestamp = Stopwatch.GetTimestamp();
		WriteIndex($"start {DateTimeOffset.Now:O}");

		for (var i = 0; i < _encoders.Length; i++)
		{
			_encoders[i] = new Thread(EncodeLoop) { IsBackground = true, Name = $"Uno UWP recorder {i}", Priority = ThreadPriority.BelowNormal };
			_encoders[i].Start();
		}

		_stopTimer = new Timer(_ => Stop(), null, _duration, Timeout.InfiniteTimeSpan);
	}

	/// <summary>Stops recording and finishes the files on a background thread. Any thread.</summary>
	public void Stop()
	{
		if (Interlocked.CompareExchange(ref _state, 2, 1) != 1)
		{
			return;
		}

		var end = ElapsedMs;
		_stopTimer?.Dispose();
		_queue.CompleteAdding();

		new Thread(() =>
		{
			foreach (var encoder in _encoders)
			{
				encoder.Join();
			}

			WriteIndex($"end {end:0.0} frames {_sequence} dropped {_dropped}");
			_index!.Dispose();
			_data!.Dispose();
			var frames = Math.Max(1, _sequence);
			File.WriteAllText(
				Path.Combine(_folder, "done"),
				$"{_sequence} frames, {_dropped} dropped, copy {Stopwatch.GetElapsedTime(0, _copyTicks).TotalMilliseconds / frames:0.00} ms/frame, " +
				$"encode {Stopwatch.GetElapsedTime(0, _encodeTicks).TotalMilliseconds / frames:0.00} ms/frame on {_encoders.Length} threads");
		})
		{ IsBackground = true, Name = "Uno UWP recorder finish" }.Start();
	}

	/// <summary>A labelled timestamp in the index, for finding cut points later. Any thread.</summary>
	public void Mark(string label)
	{
		if (Volatile.Read(ref _state) == 1)
		{
			WriteIndex($"mark {ElapsedMs:0.0} {label}");
		}
	}

	/// <summary>
	/// Whether a frame presented at <paramref name="time"/> should be encoded under the fps cap. The last frame
	/// before the window goes idle is always kept (<paramref name="force"/>), so the video ends on the right state.
	/// </summary>
	public bool ShouldKeep(double time, bool force) => force || time - _lastKeptMs >= _minIntervalMs;

	/// <summary>Copies a BGRA frame presented at <paramref name="time"/> for encoding. Render thread; drops the frame when encoding lags.</summary>
	public unsafe void OnFrame(nint pixels, int rowPitch, int width, int height, double time)
	{
		if (Volatile.Read(ref _state) != 1)
		{
			return;
		}

		var rowBytes = width * 4;
		var size = rowBytes * height;
		if (!_pool.TryTake(out var buffer) || buffer.Length != size)
		{
			buffer = new byte[size];
		}

		_lastKeptMs = time;
		var copyStart = Stopwatch.GetTimestamp();
		fixed (byte* dst = buffer)
		{
			for (var y = 0; y < height; y++)
			{
				Buffer.MemoryCopy((byte*)pixels + (long)y * rowPitch, dst + (long)y * rowBytes, rowBytes, rowBytes);
			}
		}

		Interlocked.Add(ref _copyTicks, Stopwatch.GetTimestamp() - copyStart);
		var frame = new Frame(Interlocked.Increment(ref _sequence), time, buffer, width, height);
		try
		{
			if (!_queue.TryAdd(frame))
			{
				Interlocked.Increment(ref _dropped);
				_pool.Add(buffer);
			}
		}
		catch (InvalidOperationException)
		{
			// Stopped meanwhile.
		}
	}

	/// <summary>Milliseconds since recording started.</summary>
	public double ElapsedMs => Stopwatch.GetElapsedTime(_startTimestamp).TotalMilliseconds;

	private void EncodeLoop()
	{
		foreach (var frame in _queue.GetConsumingEnumerable())
		{
			try
			{
				var encodeStart = Stopwatch.GetTimestamp();
				var handle = GCHandle.Alloc(frame.Pixels, GCHandleType.Pinned);
				try
				{
					using var pixmap = new SKPixmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), handle.AddrOfPinnedObject(), frame.Width * 4);
					using var jpeg = pixmap.Encode(new SKJpegEncoderOptions(JpegQuality, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore));
					if (jpeg is not null)
					{
						lock (_writeGate)
						{
							var offset = _data!.Position;
							jpeg.SaveTo(_data);
							_index!.WriteLine($"frame {frame.Sequence} {frame.TimeMs:0.0} {offset} {jpeg.Size} {frame.Width}x{frame.Height}");
						}
					}
				}
				finally
				{
					handle.Free();
					Interlocked.Add(ref _encodeTicks, Stopwatch.GetTimestamp() - encodeStart);
				}
			}
			catch (Exception e)
			{
				this.LogError()?.Error("Encoding a recorded frame failed", e);
			}

			_pool.Add(frame.Pixels);
		}
	}

	private void WriteIndex(string line)
	{
		lock (_writeGate)
		{
			_index?.WriteLine(line);
			_index?.Flush();
		}
	}

	private readonly record struct Frame(int Sequence, double TimeMs, byte[] Pixels, int Width, int Height);
}
