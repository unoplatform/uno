// TEMPORARY - never commit. Compares the cost of storyboards between two builds of Uno: uses only public API that both have.
#pragma warning disable
#if HAS_UNO
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Private.Infrastructure;

namespace Uno.UI.RuntimeTests.TempProbe;

[TestClass]
[RunsOnUIThread]
public class Temp_Perf
{
	// ---- counters -------------------------------------------------------------------------------------------------

	[DllImport("libSystem.dylib")] private static extern ulong clock_gettime_nsec_np(int clock);
	[DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
	[DllImport("kernel32.dll")] private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

	// CPU time of the UI thread, in ms. On Windows it moves in steps of about 16 ms.
	private static double UiCpu()
	{
		if (OperatingSystem.IsMacOS()) { return clock_gettime_nsec_np(16) / 1e6; }
		GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user);
		return (kernel + user) / 1e4;
	}

	private readonly record struct Counters(double Wall, double Ui, double Process, long Bytes, int Gen0)
	{
		public static Counters Now() => new(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency, UiCpu(), Environment.CpuUsage.TotalTime.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread(), GC.CollectionCount(0));
		public static Counters operator -(Counters a, Counters b) => new(a.Wall - b.Wall, a.Ui - b.Ui, a.Process - b.Process, a.Bytes - b.Bytes, a.Gen0 - b.Gen0);
	}

	private static StreamWriter _output;

	private static void Emit(string scenario, string metric, double value)
	{
		_output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{scenario}\t{metric}\t{value:0.####}"));
		_output.Flush();
	}

	private static async Task Collect()
	{
		for (var i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(20); }
		GC.Collect();
	}

	private static async Task<double> Retained()
	{
		await Collect();
		return GC.GetTotalMemory(true);
	}

	private static double Median(IEnumerable<double> values)
	{
		var s = values.OrderBy(v => v).ToArray();
		return s.Length == 0 ? double.NaN : s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2;
	}

	private static Task Frame()
	{
		TaskCompletionSource done = new();
		void OnRendering(object s, object e) { CompositionTarget.Rendering -= OnRendering; done.TrySetResult(); }
		CompositionTarget.Rendering += OnRendering;
		return Task.WhenAny(done.Task, Task.Delay(1000));
	}

	// ---- scene ----------------------------------------------------------------------------------------------------

	// An element without a size never counts as loaded.
	private static Border Blank() => new() { Width = 10, Height = 10 };

	private static async Task Show(FrameworkElement content)
	{
		TestServices.WindowHelper.WindowContent = content;
		if (content is not null) { await TestServices.WindowHelper.WaitForLoaded(content); }
		await Frame(); await Frame();
	}

	private static async Task<(Canvas Host, List<Border> Items)> Scene(int count)
	{
		Canvas host = new() { Width = 800, Height = 600 };
		List<Border> items = new();
		for (var i = 0; i < count; i++)
		{
			Border item = new() { Width = 10, Height = 10, Background = new SolidColorBrush(Colors.SteelBlue), RenderTransform = new CompositeTransform() };
			Canvas.SetLeft(item, i % 64 * 11); Canvas.SetTop(item, i / 64 % 50 * 11);
			host.Children.Add(item); items.Add(item);
		}
		await Show(host);
		return (host, items);
	}

	private static T Target<T>(T timeline, DependencyObject target, string property) where T : Timeline
	{
		Storyboard.SetTarget(timeline, target);
		Storyboard.SetTargetProperty(timeline, property);
		return timeline;
	}

	private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

	private static DoubleAnimation Double(DependencyObject target, string property, double from, double to, double seconds = 1, bool forever = true, EasingFunctionBase easing = null)
	{
		DoubleAnimation a = new() { From = from, To = to, Duration = TimeSpan.FromSeconds(seconds), EnableDependentAnimation = true, EasingFunction = easing };
		if (forever) { a.RepeatBehavior = RepeatBehavior.Forever; }
		return Target(a, target, property);
	}

	private static Timeline KeyFrames(DependencyObject target, string property)
	{
		DoubleAnimationUsingKeyFrames a = new() { EnableDependentAnimation = true, RepeatBehavior = RepeatBehavior.Forever };
		a.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0 });
		a.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(0.3), Value = 40 });
		a.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(0.7), Value = 10, EasingFunction = new CubicEase() });
		a.KeyFrames.Add(new SplineDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(1), Value = 60, KeySpline = new KeySpline { ControlPoint1 = new(0.6, 0), ControlPoint2 = new(0.4, 1) } });
		return Target(a, target, property);
	}

	private static Timeline Color(DependencyObject target)
		=> Target(new ColorAnimation { From = Colors.SteelBlue, To = Colors.Orange, Duration = Second, EnableDependentAnimation = true, RepeatBehavior = RepeatBehavior.Forever }, target, "Color");

	// ---- running animations ---------------------------------------------------------------------------------------

	private const double MeasureMs = 1500;

	private static async Task Running(string name, int count, Func<Border, Timeline> create, Func<Border, (DependencyObject, DependencyProperty)> observe, bool single = false)
	{
		var (host, items) = await Scene(count);
		List<Storyboard> boards = new();
		if (single)
		{
			Storyboard all = new();
			foreach (var item in items) { all.Children.Add(create(item)); }
			boards.Add(all);
		}
		else
		{
			foreach (var item in items) { Storyboard s = new(); s.Children.Add(create(item)); boards.Add(s); }
		}

		// Counts the updates of one element without asking for frames.
		List<long> stamps = new(4096);
		foreach (var s in boards) { s.Begin(); }
		await Task.Delay(300);
		var (source, property) = observe(items[0]);
		var token = source.RegisterPropertyChangedCallback(property, (s, e) => stamps.Add(Stopwatch.GetTimestamp()));
		await Task.Delay(300);
		await Collect();
		await Task.Delay(200);
		stamps.Clear();
		var before = Counters.Now();
		await Task.Delay((int)MeasureMs);
		var used = Counters.Now() - before;
		var updates = stamps.Count;
		var gaps = stamps.Zip(stamps.Skip(1), (a, b) => (b - a) * 1000.0 / Stopwatch.Frequency).OrderBy(g => g).ToArray();

		foreach (var s in boards) { s.Stop(); }
		source.UnregisterPropertyChangedCallback(property, token);
		Emit(name, "updates/s", updates * 1000 / used.Wall);
		if (updates > 1)
		{
			Emit(name, "UI ms/update", used.Ui / updates);
			Emit(name, "process ms/update", used.Process / updates);
			Emit(name, "bytes/update", (double)used.Bytes / updates);
			Emit(name, "gap p50 ms", gaps[gaps.Length / 2]);
			Emit(name, "gap p95 ms", gaps[(int)(gaps.Length * 0.95)]);
			Emit(name, "gap max ms", gaps[^1]);
		}
		Emit(name, "gen0/s", used.Gen0 * 1000 / used.Wall);
	}

	private static CompositeTransform Tx(Border b) => (CompositeTransform)b.RenderTransform;
	private static (DependencyObject, DependencyProperty) OnTx(Border b) => (Tx(b), CompositeTransform.TranslateXProperty);

	// ---- waiting or idle ------------------------------------------------------------------------------------------

	private static async Task Quiet(string name, Func<Task> prepare, Action cleanup = null)
	{
		await prepare();
		await Task.Delay(700);
		await Collect();
		await Task.Delay(300);
		var before = Counters.Now();
		await Task.Delay(1500);
		var used = Counters.Now() - before;
		cleanup?.Invoke();
		Emit(name, "UI ms/s", used.Ui * 1000 / used.Wall);
		Emit(name, "process ms/s", used.Process * 1000 / used.Wall);
		Emit(name, "bytes/s", used.Bytes * 1000 / used.Wall);
	}

	// ---- one-off work ---------------------------------------------------------------------------------------------

	// Runs rounds of work and reports the median per operation. The first two rounds warm up.
	private static async Task Rounds(string name, int rounds, int operations, Func<Task> work, Func<Task> reset = null)
	{
		List<Counters> all = new();
		for (var r = 0; r < rounds + 2; r++)
		{
			if (r == 2) { await Collect(); }
			var before = Counters.Now();
			await work();
			var used = Counters.Now() - before;
			if (reset is not null) { await reset(); }
			if (r >= 2) { all.Add(used); }
		}
		Emit(name, "UI us/op", Median(all.Select(c => c.Ui)) * 1000 / operations);
		Emit(name, "bytes/op", Median(all.Select(c => (double)c.Bytes)) / operations);
	}

	private const string StatesXaml = """
		<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
			<VisualStateManager.VisualStateGroups>
				<VisualStateGroup x:Name="A"><VisualStateGroup.Transitions><VisualTransition GeneratedDuration="0:0:0.2" /></VisualStateGroup.Transitions>
					<VisualState x:Name="A1" />
					<VisualState x:Name="A2"><Storyboard><DoubleAnimation Storyboard.TargetName="T" Storyboard.TargetProperty="Opacity" To="0.5" Duration="0:0:0.2" /><ObjectAnimationUsingKeyFrames Storyboard.TargetName="T" Storyboard.TargetProperty="Visibility"><DiscreteObjectKeyFrame KeyTime="0" Value="Visible" /></ObjectAnimationUsingKeyFrames></Storyboard></VisualState>
					<VisualState x:Name="A3"><Storyboard><DoubleAnimation Storyboard.TargetName="T" Storyboard.TargetProperty="Height" To="30" Duration="0:0:0.2" EnableDependentAnimation="True" /></Storyboard></VisualState>
				</VisualStateGroup>
				<VisualStateGroup x:Name="C"><VisualState x:Name="C1" /><VisualState x:Name="C2"><VisualState.Setters><Setter Target="T.Width" Value="40" /></VisualState.Setters></VisualState></VisualStateGroup>
			</VisualStateManager.VisualStateGroups>
			<Border x:Name="T" Width="20" Height="20"><Border.Background><SolidColorBrush x:Name="B" Color="SteelBlue" /></Border.Background></Border>
		</Grid>
		""";

	private static async Task States<T>(string name, int count, string[] states, bool transitions, int settleMs) where T : Control, new()
	{
		WrapPanelLike host = new();
		List<T> controls = new();
		for (var i = 0; i < count; i++) { T c = new(); if (c is ContentControl cc) { cc.Content = "x"; } controls.Add(c); host.Children.Add(c); }
		await Show(host);
		await Task.Delay(300);
		await Rounds(name, 10, count * states.Length, async () =>
		{
			foreach (var state in states)
			{
				foreach (var c in controls) { VisualStateManager.GoToState(c, state, transitions); }
				await Frame(); await Frame();
				if (settleMs > 0) { await Task.Delay(settleMs); }
			}
		});
	}

	private sealed class WrapPanelLike : Panel
	{
		protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size available)
		{
			foreach (var c in Children) { c.Measure(new(200, 100)); }
			return new(800, 600);
		}
		protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size final)
		{
			var i = 0;
			foreach (var c in Children) { c.Arrange(new(i % 10 * 80, i / 10 % 15 * 40, 78, 38)); i++; }
			return final;
		}
	}

	private static Task Load(string name, int count, Func<UIElement> create, int rounds = 6)
	{
		return Rounds(name, rounds, count, async () =>
		{
			WrapPanelLike host = new();
			for (var i = 0; i < count; i++) { host.Children.Add(create()); }
			await Show(host);
		}, async () => { await Show(Blank()); });
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task<List<WeakReference>> LoadAndForget(int rounds)
	{
		List<WeakReference> references = new();
		for (var r = 0; r < rounds; r++)
		{
			var (host, items) = await Scene(50);
			foreach (var item in items) { Storyboard s = new(); s.Children.Add(Double(Tx(item), "TranslateX", 0, 60)); s.Begin(); }
			await Task.Delay(60);
			references.Add(new(host));
			references.Add(new(items[0]));
		}
		return references;
	}

	// ---- the list -------------------------------------------------------------------------------------------------

	[TestMethod]
	[Timeout(1_200_000)]
	public async Task Perf()
	{
		using var writer = _output = new StreamWriter(Environment.GetEnvironmentVariable("PERF_OUT") is { Length: > 0 } path ? path : Path.Combine(Path.GetTempPath(), "perf.tsv"));
		var only = Environment.GetEnvironmentVariable("PERF_ONLY");
		using (var self = Process.GetCurrentProcess())
		{
			Emit("App start until tests run", "ms", (DateTime.Now - self.StartTime).TotalMilliseconds);
			Emit("App start until tests run", "CPU ms", Environment.CpuUsage.TotalTime.TotalMilliseconds);
			Emit("App start until tests run", "MB allocated", GC.GetTotalAllocatedBytes(true) / 1e6);
			Emit("App start until tests run", "MB working set", self.WorkingSet64 / 1e6);
		}

		Dictionary<string, Func<Task>> all = new();
		void Add(string name, Func<string, Task> run) => all.Add(name, () => run(name));

		foreach (var n in new[] { 1, 10, 100, 1000, 3000 }) { Add($"Run: {n} x translate", s => Running(s, n, b => Double(Tx(b), "TranslateX", 0, 60), OnTx)); }
		Add("Run: 100 x translate, one storyboard", s => Running(s, 100, b => Double(Tx(b), "TranslateX", 0, 60), OnTx, single: true));
		Add("Run: 100 x opacity", s => Running(s, 100, b => Double(b, "Opacity", 0, 1), b => (b, UIElement.OpacityProperty)));
		Add("Run: 1000 x opacity", s => Running(s, 1000, b => Double(b, "Opacity", 0, 1), b => (b, UIElement.OpacityProperty)));
		Add("Run: 100 x width (layout)", s => Running(s, 100, b => Double(b, "Width", 4, 10), b => (b, FrameworkElement.WidthProperty)));
		Add("Run: 100 x brush color", s => Running(s, 100, b => Color(b.Background), b => (b.Background, SolidColorBrush.ColorProperty)));
		Add("Run: 100 x key frames", s => Running(s, 100, b => KeyFrames(Tx(b), "TranslateX"), OnTx));
		Add("Run: 100 x elastic easing", s => Running(s, 100, b => Double(Tx(b), "TranslateX", 0, 60, easing: new ElasticEase()), OnTx));
		Add("Run: 100 x property path", s => Running(s, 100, b => Double(b, "(UIElement.RenderTransform).(CompositeTransform.Rotation)", 0, 360), b => (Tx(b), CompositeTransform.RotationProperty)));

		List<Storyboard> held = new();
		async Task Boards(int count, Action<Storyboard, Border> setup)
		{
			var (_, items) = await Scene(count);
			held.Clear();
			foreach (var item in items) { Storyboard s = new(); setup(s, item); held.Add(s); s.Begin(); }
		}
		void StopAll() { foreach (var s in held) { s.Stop(); } held.Clear(); }

		Add("Idle: no storyboards (control)", s => Quiet(s, async () => await Scene(100)));
		Add("Idle: 100 finished, value held", s => Quiet(s, () => Boards(100, (b, i) => b.Children.Add(Double(Tx(i), "TranslateX", 0, 60, 0.2, false))), StopAll));
		Add("Idle: 100 waiting for BeginTime", s => Quiet(s, () => Boards(100, (b, i) => { var a = Double(Tx(i), "TranslateX", 0, 60, 1, false); a.BeginTime = TimeSpan.FromSeconds(60); b.Children.Add(a); }), StopAll));
		Add("Idle: 100 paused", s => Quiet(s, async () => { await Boards(100, (b, i) => b.Children.Add(Double(Tx(i), "TranslateX", 0, 60))); await Task.Delay(100); foreach (var b in held) { b.Pause(); } }, StopAll));
		Add("Idle: 100 endless, collapsed", s => Quiet(s, async () => { await Boards(100, (b, i) => b.Children.Add(Double(Tx(i), "TranslateX", 0, 60))); ((FrameworkElement)TestServices.WindowHelper.WindowContent).Visibility = Visibility.Collapsed; }, StopAll));
		Add("Idle: 100 endless, removed", s => Quiet(s, async () => { await Boards(100, (b, i) => b.Children.Add(Double(Tx(i), "TranslateX", 0, 60))); await Task.Delay(100); await Show(Blank()); }, StopAll));

		Add("Create storyboard + animation", async s => { TranslateTransform t = new(); await Rounds(s, 15, 5000, () => { for (var i = 0; i < 5000; i++) { Storyboard b = new(); b.Children.Add(Double(t, "X", 0, 60)); } return Task.CompletedTask; }); });
		Add("Begin and stop, no frame", async s =>
		{
			var (_, items) = await Scene(500);
			var boards = items.Select(i => { Storyboard b = new(); b.Children.Add(Double(Tx(i), "TranslateX", 0, 60)); return b; }).ToList();
			await Rounds(s, 15, 500, () => { foreach (var b in boards) { b.Begin(); } foreach (var b in boards) { b.Stop(); } return Task.CompletedTask; }, async () => { await Frame(); await Frame(); });
		});
		foreach (var ms in new[] { 0, 100 })
		{
			Add($"Begin to Completed, {ms} ms", async s =>
			{
				var (_, items) = await Scene(500);
				var left = 0; TaskCompletionSource done = null;
				var boards = items.Select(i => { Storyboard b = new(); b.Children.Add(Double(Tx(i), "TranslateX", 0, 60, ms / 1000.0, false)); b.Completed += (_, _) => { if (--left == 0) { done.TrySetResult(); } }; return b; }).ToList();
				await Rounds(s, 12, 500, async () => { left = boards.Count; done = new(); foreach (var b in boards) { b.Begin(); } await Task.WhenAny(done.Task, Task.Delay(5000)); if (left != 0) { Emit(s, "NOT COMPLETED", left); } }, async () => { foreach (var b in boards) { b.Stop(); } await Frame(); await Frame(); });
			});
		}

		Add("States: Button, no transitions", s => States<Button>(s, 100, new[] { "PointerOver", "Pressed", "Normal" }, false, 0));
		Add("States: Button, transitions", s => States<Button>(s, 100, new[] { "PointerOver", "Normal" }, true, 250));
		Add("States: ToggleSwitch, transitions", s => States<ToggleSwitch>(s, 50, new[] { "On", "Off" }, true, 500));
		Add("States: CheckBox, transitions", s => States<CheckBox>(s, 100, new[] { "CheckedNormal", "UncheckedNormal" }, true, 250));

		Add("Load: Button", s => Load(s, 100, () => new Button { Content = "x" }));
		Add("Load: ToggleSwitch", s => Load(s, 50, () => new ToggleSwitch()));
		Add("Load: CheckBox", s => Load(s, 100, () => new CheckBox { Content = "x" }));
		Add("Load: ListViewItem", s => Load(s, 100, () => new ListViewItem { Content = "x" }));
		Add("Load: CalendarView", s => Load(s, 1, () => new CalendarView(), 10));
		Add("Load: TextBlock (control)", s => Load(s, 100, () => new TextBlock { Text = "x" }));
		Add("XamlReader: visual states", s => Rounds(s, 10, 50, () => { for (var i = 0; i < 50; i++) { XamlReader.Load(StatesXaml); } return Task.CompletedTask; }));
		Add("XamlReader: plain (control)", s => Rounds(s, 10, 50, () => { for (var i = 0; i < 50; i++) { XamlReader.Load("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Border Width=\"20\" Height=\"20\"><TextBlock Text=\"x\" /></Border><StackPanel Spacing=\"4\"><Border /><Border /></StackPanel></Grid>"); } return Task.CompletedTask; }));
		Add("SetValue (control)", async s => { Border b = new(); await Rounds(s, 15, 200_000, () => { for (var i = 0; i < 200_000; i++) { b.Width = i & 1; } return Task.CompletedTask; }); });

		Add("Memory: storyboard, created", async s =>
		{
			TranslateTransform t = new(); var before = await Retained();
			var boards = new Storyboard[5000]; for (var i = 0; i < boards.Length; i++) { boards[i] = new(); boards[i].Children.Add(Double(t, "X", 0, 60)); }
			Emit(s, "bytes kept", (await Retained() - before) / boards.Length); GC.KeepAlive(boards);
		});
		Add("Memory: storyboard, running", async s =>
		{
			var (_, items) = await Scene(1000); var before = await Retained();
			var boards = items.Select(i => { Storyboard b = new(); b.Children.Add(Double(Tx(i), "TranslateX", 0, 60)); return b; }).ToArray();
			foreach (var b in boards) { b.Begin(); } await Task.Delay(200);
			Emit(s, "bytes kept", (await Retained() - before) / boards.Length);
			foreach (var b in boards) { b.Stop(); } await Task.Delay(100);
			boards = null; await Task.Delay(50);
			Emit(s, "bytes kept after stop", (await Retained() - before) / 1000);
		});
		Add("Memory: 200 loaded buttons", async s =>
		{
			await Show(Blank()); var before = await Retained();
			WrapPanelLike host = new(); for (var i = 0; i < 200; i++) { host.Children.Add(new Button { Content = "x" }); }
			await Show(host); await Task.Delay(200);
			Emit(s, "bytes kept", (await Retained() - before) / 200);
		});
		Add("Leak: endless storyboards, unloaded", async s =>
		{
			await LoadAndForget(2); await Show(Blank()); var before = await Retained();
			var references = await LoadAndForget(20); await Show(Blank()); await Task.Delay(300);
			var after = await Retained();
			Emit(s, "KB kept per round", (after - before) / 20 / 1024);
			Emit(s, "elements alive (of 40)", references.Count(r => r.IsAlive));
			await Task.Delay(300);
			var from = Counters.Now(); await Task.Delay(1500); var used = Counters.Now() - from;
			Emit(s, "UI ms/s afterwards", used.Ui * 1000 / used.Wall);
			Emit(s, "process ms/s afterwards", used.Process * 1000 / used.Wall);
			Emit(s, "bytes/s afterwards", used.Bytes * 1000 / used.Wall);
		});

		// Same order for both builds of a pair, another one for each pair.
		Random random = new(int.Parse(Environment.GetEnvironmentVariable("PERF_SEED") ?? "1"));
		foreach (var (name, run) in all.OrderBy(p => p.Key.StartsWith("Leak") ? 1 : 0).ThenBy(_ => random.Next()).ToList())
		{
			if (only is { Length: > 0 } && !only.Split('|').Any(o => name.Contains(o, StringComparison.OrdinalIgnoreCase))) { continue; }
			try { await run(); }
			catch (Exception e) { Emit(name, "FAILED " + e.GetType().Name + " " + e.Message.Replace('\n', ' ').Replace('\t', ' '), 1); }
			await Show(Blank());
			await Collect();
			if (!name.StartsWith("Leak"))
			{
				await Task.Delay(100);
				var from = Counters.Now(); await Task.Delay(150); var rest = Counters.Now() - from;
				if (rest.Bytes > 100_000) { Emit(name, "LEFT RUNNING bytes/s", rest.Bytes * 1000 / rest.Wall); }
			}
		}
		using (var self = Process.GetCurrentProcess()) { Emit("Whole run", "MB peak working set", self.PeakWorkingSet64 / 1e6); }
		TestServices.WindowHelper.WindowContent = null;
	}
}
#endif
