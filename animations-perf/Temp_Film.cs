// TEMPORARY - never commit. Records sections of the storyboard showcase while they play, from inside the app.
#pragma warning disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Private.Infrastructure;

namespace Uno.UI.RuntimeTests.TempProbe;

[TestClass]
[RunsOnUIThread]
public class Temp_Film
{
	private static string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;

	private static void Click(FrameworkElement page, string handler)
		=> page.GetType().GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(page, new object[] { null, null });

	// FILM_DIR: output folder. FILM_SECTIONS: section names separated by |. FILM_SCALE: pixels per DIP of the video.
	[TestMethod]
	[Timeout(900_000)]
	public async Task Film()
	{
		var dir = Env("FILM_DIR", Path.Combine(Path.GetTempPath(), "film"));
		Directory.CreateDirectory(dir);
		var wanted = Env("FILM_SECTIONS", "Timing").Split('|');
		var scale = double.Parse(Env("FILM_SCALE", "1"), System.Globalization.CultureInfo.InvariantCulture);
		var page = (FrameworkElement)Activator.CreateInstance(AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("UITests.Windows_UI_Xaml_Media_Animation.Storyboard_Showcase")).First(t => t is not null));
		page.Width = 940; page.Height = 760; page.RequestedTheme = ElementTheme.Light;
		TestServices.WindowHelper.WindowContent = page;
		await TestServices.WindowHelper.WaitForLoaded(page);
		var list = (ListView)page.FindName("SectionList");
		var sections = ((Panel)page.FindName("Sections")).Children.OfType<Panel>().ToList();
		var density = page.XamlRoot.RasterizationScale;

		foreach (var entry in wanted)
		{
			// "Name@seek" drags the slider instead of playing.
			var seek = entry.EndsWith("@seek");
			var name = seek ? entry[..^5] : entry;
			var index = sections.FindIndex(s => (string)s.Tag == name);
			if (index < 0) { File.AppendAllText(Path.Combine(dir, "log.txt"), $"{name}: not in this build\n"); continue; }
			list.SelectedIndex = index;
			await Task.Delay(1200);
			Click(page, "OnStopAll");
			await Task.Delay(400);
			FrameworkElement area = sections[index];
			// WinUI multiplies the size by the display scale, Uno doesn't.
#if HAS_UNO
			density = 1;
#endif
			int width = (int)(area.ActualWidth * scale / density), height = (int)(area.ActualHeight * scale / density);
			RenderTargetBitmap bitmap = new();
			await bitmap.RenderAsync(area, width, height);
			var slider = (Slider)page.FindName("SeekSlider");

			List<(double Time, int Width, int Height, byte[] Pixels)> frames = new();
			var length = seek ? 6.0 : double.Parse(Env("FILM_SECONDS", "6"), System.Globalization.CultureInfo.InvariantCulture);
			var again = !seek && name is "Visual states" or "Storyboards";
			var clock = Stopwatch.StartNew();
			if (!seek) { Click(page, "OnPlayAll"); }
			while (clock.Elapsed.TotalSeconds < length)
			{
				var start = clock.Elapsed.TotalMilliseconds;
				if (seek)
				{
					// Forward for 2.5 s, back for 2.5 s, then forward again.
					var t = start / 2500; var phase = t % 2;
					slider.Value = Math.Max(1, 2000 * (phase <= 1 ? phase : 2 - phase));
				}
				else if (again && start > length * 500)
				{
					again = false;
					Click(page, "OnPlayAll");
				}
				await bitmap.RenderAsync(area, width, height);
				var pixels = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(await bitmap.GetPixelsAsync());
				frames.Add(((start + clock.Elapsed.TotalMilliseconds) / 2, bitmap.PixelWidth, bitmap.PixelHeight, pixels));
				await Task.Delay(1);
			}
			Click(page, "OnStopAll");

			var file = Path.Combine(dir, entry.Replace(", ", "-").Replace(' ', '-').Replace('@', '-').ToLowerInvariant());
			await Task.Run(() => Encode(file, frames));
			var gaps = frames.Zip(frames.Skip(1), (a, b) => b.Time - a.Time).ToList();
			File.AppendAllText(Path.Combine(dir, "log.txt"), FormattableString.Invariant($"{entry}: {frames.Count} frames {frames[0].Width}x{frames[0].Height}, mean gap {gaps.Average():0.0} ms, longest {gaps.Max():0} ms\n"));
			frames.Clear();
			GC.Collect();
		}
		TestServices.WindowHelper.WindowContent = null;
	}

	// 60 fps, each video frame shows the last frame captured before its time.
	private static void Encode(string file, List<(double Time, int Width, int Height, byte[] Pixels)> frames)
	{
		int w = frames[0].Width, h = frames[0].Height;
		ProcessStartInfo info = new(Env("FFMPEG", "ffmpeg")) { RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
		foreach (var a in $"-y -loglevel error -f rawvideo -pix_fmt bgra -s {w}x{h} -r 60 -i - -an -c:v libx264 -preset veryfast -crf 12 -pix_fmt yuv444p -map_metadata -1".Split(' ')) { info.ArgumentList.Add(a); }
		info.ArgumentList.Add(file + ".mp4");
		using var process = Process.Start(info);
		var row = new byte[w * h * 4];
		var next = 0;
		for (var k = 0; k * 1000 / 60.0 < frames[^1].Time; k++)
		{
			while (next + 1 < frames.Count && frames[next + 1].Time <= k * 1000 / 60.0) { next++; }
			// Transparent pixels on white.
			var source = frames[next].Pixels;
			for (var i = 0; i < row.Length; i += 4)
			{
				var rest = 255 - source[i + 3];
				row[i] = (byte)Math.Min(255, source[i] + rest); row[i + 1] = (byte)Math.Min(255, source[i + 1] + rest); row[i + 2] = (byte)Math.Min(255, source[i + 2] + rest); row[i + 3] = 255;
			}
			process.StandardInput.BaseStream.Write(row);
		}
		process.StandardInput.Close();
		process.WaitForExit();
	}
}
