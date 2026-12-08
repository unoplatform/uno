#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// Opt-in frame timing for comparing renderers on a console, where no profiler is attached. Enabled by a
/// <c>LocalState\uno-render-stats</c> file or <c>UNO_RENDER_STATS=1</c>; writes <c>LocalState\render-stats.log</c>
/// every <see cref="ReportInterval"/>. Render thread only.
/// </summary>
internal sealed class UwpRenderStats
{
	internal const string FlagFileName = "uno-render-stats";
	private const string LogFileName = "render-stats.log";
	private static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(2);

	private readonly StreamWriter _writer;
	private readonly double[] _work = new double[4096];
	private int _count;
	private double _presentTotal;
	private long _windowStart;
	private TimeSpan _cpuAtWindowStart;

	private UwpRenderStats(StreamWriter writer)
	{
		_writer = writer;
		Restart();
	}

	public static UwpRenderStats? TryCreate(string applicationDataRootPath)
	{
		try
		{
			var localState = Path.Combine(applicationDataRootPath, "LocalState");
			if (!File.Exists(Path.Combine(localState, FlagFileName)) && Environment.GetEnvironmentVariable("UNO_RENDER_STATS") != "1")
			{
				return null;
			}

			Directory.CreateDirectory(localState);
			var stream = new FileStream(Path.Combine(localState, LogFileName), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
			return new UwpRenderStats(new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true });
		}
		catch
		{
			return null;
		}
	}

	public void Write(string line) => _writer.WriteLine($"{DateTimeOffset.Now:HH:mm:ss.fff} {line}");

	/// <summary>
	/// Records one frame: <paramref name="frameTicks"/> for the whole frame request, of which
	/// <paramref name="presentTicks"/> went to presenting (the copy to the back buffer and the vsync wait).
	/// </summary>
	public void OnFrame(long frameTicks, long presentTicks)
	{
		var present = Stopwatch.GetElapsedTime(0, presentTicks).TotalMilliseconds;
		var work = Stopwatch.GetElapsedTime(0, frameTicks).TotalMilliseconds - present;

		if (_count < _work.Length)
		{
			_work[_count] = work;
		}

		_count++;
		_presentTotal += present;

		var elapsed = Stopwatch.GetElapsedTime(_windowStart);
		if (elapsed >= ReportInterval)
		{
			Report(elapsed);
			Restart();
		}
	}

	private void Report(TimeSpan elapsed)
	{
		var samples = new Span<double>(_work, 0, Math.Min(_count, _work.Length));
		samples.Sort();

		double sum = 0;
		foreach (var value in samples)
		{
			sum += value;
		}

		// Process-wide, so it includes the UI thread's layout work as well as rendering.
		var cpu = (Process.GetCurrentProcess().TotalProcessorTime - _cpuAtWindowStart).TotalMilliseconds / elapsed.TotalMilliseconds * 100;

		Write(
			$"fps {_count / elapsed.TotalSeconds:0.0} | work ms avg {sum / samples.Length:0.00} p50 {Percentile(samples, 0.5):0.00} " +
			$"p95 {Percentile(samples, 0.95):0.00} max {samples[^1]:0.00} | present ms avg {_presentTotal / _count:0.00} | process cpu {cpu:0}%");
	}

	private static double Percentile(Span<double> sorted, double p) => sorted[Math.Min(sorted.Length - 1, (int)(p * sorted.Length))];

	private void Restart()
	{
		_count = 0;
		_presentTotal = 0;
		_windowStart = Stopwatch.GetTimestamp();
		_cpuAtWindowStart = Process.GetCurrentProcess().TotalProcessorTime;
	}
}
