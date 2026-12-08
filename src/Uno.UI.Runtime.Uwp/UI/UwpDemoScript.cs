#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Uno.Foundation.Logging;
using Uno.UI.Runtime.Uwp.Rendering;
using Windows.System;

namespace Uno.UI.Runtime.Uwp.UI;

/// <summary>
/// Replays timed input from a <c>LocalState\uno-demo-script.txt</c> file, so an app can be driven on a console
/// without a controller (e.g. for recording). Keys go through the same path as <c>CoreWindow</c> keys, so focus
/// moves and focus visuals behave as with a real gamepad. One command per line, <c>#</c> starts a comment:
/// <code>
/// wait 2000                    # milliseconds
/// key GamepadDPadDown 3 400    # VirtualKey name, optional count and gap (ms)
/// type 12+7=                   # characters, each as its key plus the character
/// mark intro                   # labels the recording timeline
/// record start                 # with "manual" in uno-record; also "record stop"
/// exit                         # ends the app
/// </code>
/// Steps are logged to <c>LocalState\demo-script.log</c>.
/// </summary>
internal sealed class UwpDemoScript
{
	private const string FileName = "uno-demo-script.txt";
	private const string LogFileName = "demo-script.log";
	private static readonly TimeSpan KeyHoldTime = TimeSpan.FromMilliseconds(60);

	private readonly string[] _lines;
	private readonly UwpWindowWrapper _window;
	private readonly IUwpCoreWindowAdapter _adapter;
	private readonly StreamWriter _log;
	private readonly Stopwatch _clock = Stopwatch.StartNew();

	private UwpDemoScript(string[] lines, UwpWindowWrapper window, IUwpCoreWindowAdapter adapter, StreamWriter log)
	{
		_lines = lines;
		_window = window;
		_adapter = adapter;
		_log = log;
	}

	public static void TryStart(UwpWindowWrapper window, IUwpCoreWindowAdapter adapter)
	{
		try
		{
			var localState = Path.Combine(adapter.ApplicationDataRootPath, "LocalState");
			var path = Path.Combine(localState, FileName);
			if (!File.Exists(path))
			{
				return;
			}

			var log = new StreamWriter(new FileStream(Path.Combine(localState, LogFileName), FileMode.Create, FileAccess.Write, FileShare.Read), Encoding.UTF8) { AutoFlush = true };
			var script = new UwpDemoScript(File.ReadAllLines(path), window, adapter, log);
			_ = Task.Run(script.RunAsync);
		}
		catch (Exception e)
		{
			typeof(UwpDemoScript).LogWarn()?.Warn($"The demo script could not start: {e.Message}");
		}
	}

	private async Task RunAsync()
	{
		Log($"--- {DateTimeOffset.Now:O}, {_lines.Length} lines");
		for (var i = 0; i < _lines.Length; i++)
		{
			var line = _lines[i];
			var hash = line.IndexOf('#');
			var command = (hash >= 0 ? line[..hash] : line).Trim();
			if (command.Length == 0)
			{
				continue;
			}

			try
			{
				await RunCommandAsync(command);
			}
			catch (Exception e)
			{
				Log($"line {i + 1} failed: {command}: {e.Message}");
			}
		}

		Log("--- done");
	}

	private async Task RunCommandAsync(string command)
	{
		var parts = command.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
		var verb = parts[0].ToLowerInvariant();
		var rest = parts.Length > 1 ? parts[1] : "";

		switch (verb)
		{
			case "wait":
				await Task.Delay(int.Parse(rest, CultureInfo.InvariantCulture));
				break;

			case "key":
				var args = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
				if (!Enum.TryParse<VirtualKey>(args[0], ignoreCase: true, out var key))
				{
					throw new FormatException($"unknown key '{args[0]}'");
				}

				var count = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 1;
				var gap = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 250;
				for (var i = 0; i < count; i++)
				{
					if (i > 0)
					{
						await Task.Delay(gap);
					}

					Log($"key {key}");
					await PressAsync(key, null);
				}

				break;

			case "type":
				foreach (var c in rest)
				{
					Log($"type '{c}'");
					await PressAsync(ToVirtualKey(c), c);
					await Task.Delay(180);
				}

				break;

			case "mark":
				Log($"mark {rest}");
				UwpFrameRecorder.Current?.Mark(rest);
				break;

			case "record":
				Log($"record {rest}");
				if (rest.Equals("stop", StringComparison.OrdinalIgnoreCase))
				{
					UwpFrameRecorder.Current?.Stop();
				}
				else
				{
					UwpFrameRecorder.Current?.Start();
				}

				break;

			case "exit":
				Log("exit");
				_adapter.Post(_adapter.Exit);
				break;

			default:
				throw new FormatException($"unknown command '{verb}'");
		}
	}

	private async Task PressAsync(VirtualKey key, char? character)
	{
		await OnViewThreadAsync(() => _window.InjectKeyDown(key, character));
		await Task.Delay(KeyHoldTime);
		await OnViewThreadAsync(() => _window.InjectKeyUp(key));
	}

	private Task OnViewThreadAsync(Action action)
	{
		TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
		_adapter.Post(() =>
		{
			try
			{
				action();
				tcs.SetResult();
			}
			catch (Exception e)
			{
				tcs.SetException(e);
			}
		});
		return tcs.Task;
	}

	private static VirtualKey ToVirtualKey(char c) => c switch
	{
		>= '0' and <= '9' => (VirtualKey)c,
		>= 'a' and <= 'z' => (VirtualKey)char.ToUpperInvariant(c),
		>= 'A' and <= 'Z' => (VirtualKey)c,
		'+' => VirtualKey.Add,
		'-' => VirtualKey.Subtract,
		'*' => VirtualKey.Multiply,
		'/' => VirtualKey.Divide,
		'.' => VirtualKey.Decimal,
		'=' => (VirtualKey)0xBB,
		' ' => VirtualKey.Space,
		'\n' => VirtualKey.Enter,
		_ => VirtualKey.None,
	};

	private void Log(string line)
	{
		lock (_log)
		{
			_log.WriteLine($"{_clock.Elapsed.TotalSeconds,8:0.000} {line}");
		}
	}
}
