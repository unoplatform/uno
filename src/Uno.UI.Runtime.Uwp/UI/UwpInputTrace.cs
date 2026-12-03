#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace Uno.UI.Runtime.Uwp.UI;

/// <summary>
/// Opt-in key and focus trace for diagnosing gamepad navigation on a console, where no debugger is attached.
/// Enabled by a <c>LocalState\uno-trace-input</c> file or <c>UNO_TRACE_INPUT=1</c>; writes <c>LocalState\input-trace.log</c>.
/// </summary>
internal sealed class UwpInputTrace
{
	private const string FlagFileName = "uno-trace-input";
	private const string LogFileName = "input-trace.log";

	private readonly StreamWriter _writer;
	private readonly Stopwatch _clock = Stopwatch.StartNew();
	private readonly Func<XamlRoot?> _xamlRoot;
	private readonly object _gate = new();

	// Set by a key or focus change, so the next frame request and render are logged once each.
	private string? _armedBy;
	private double _armedAt;
	private bool _requestSeen;

	private UwpInputTrace(StreamWriter writer, Func<XamlRoot?> xamlRoot)
	{
		_writer = writer;
		_xamlRoot = xamlRoot;
		FocusManager.GotFocus += (_, e) =>
		{
			Write($"focus  -> {Describe(e.NewFocusedElement)}");
			Arm("focus");
		};
	}

	public static UwpInputTrace? TryCreate(string applicationDataRootPath, Func<XamlRoot?> xamlRoot)
	{
		try
		{
			var localState = Path.Combine(applicationDataRootPath, "LocalState");
			if (!File.Exists(Path.Combine(localState, FlagFileName)) && Environment.GetEnvironmentVariable("UNO_TRACE_INPUT") != "1")
			{
				return null;
			}

			Directory.CreateDirectory(localState);
			var stream = new FileStream(Path.Combine(localState, LogFileName), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
			var trace = new UwpInputTrace(new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true }, xamlRoot);
			trace.Write($"--- trace started {DateTimeOffset.Now:O}");
			return trace;
		}
		catch
		{
			return null;
		}
	}

	public void Write(string message)
	{
		lock (_gate)
		{
			try
			{
				_writer.WriteLine($"{_clock.Elapsed.TotalMilliseconds,9:F1} {message}");
			}
			catch
			{
			}
		}
	}

	public void Arm(string reason)
	{
		lock (_gate)
		{
			_armedBy = reason;
			_armedAt = _clock.Elapsed.TotalMilliseconds;
			_requestSeen = false;
		}
	}

	public void OnFrameRequested()
	{
		string? reason;
		double at;
		lock (_gate)
		{
			if (_armedBy is null || _requestSeen)
			{
				return;
			}

			_requestSeen = true;
			(reason, at) = (_armedBy, _armedAt);
		}

		Write($"         frame requested +{_clock.Elapsed.TotalMilliseconds - at:F0} ms after {reason}");
	}

	public void OnFrameRendered()
	{
		string? reason;
		double at;
		lock (_gate)
		{
			if (_armedBy is null)
			{
				return;
			}

			(reason, at) = (_armedBy, _armedAt);
			_armedBy = null;
		}

		Write($"         frame rendered  +{_clock.Elapsed.TotalMilliseconds - at:F0} ms after {reason}");
	}

	public void Key(string phase, UwpKeyEventArgs e, bool? handled = null)
		=> Write($"{phase,-6} {(VirtualKey)e.VirtualKey} rep={e.RepeatCount} was={(e.WasKeyDown ? 1 : 0)} rel={(e.IsKeyReleased ? 1 : 0)} mods={e.Modifiers} dev={ShortDevice(e.DeviceId)}"
			+ (handled is { } h ? $" handled={h}" : ""));

	public string FocusedElement()
		=> _xamlRoot() is { } root ? Describe(FocusManager.GetFocusedElement(root)) : "<no XamlRoot>";

	private static string Describe(object? element)
	{
		if (element is null)
		{
			return "<null>";
		}

		var text = new StringBuilder(element.GetType().Name);

		if (element is FrameworkElement fe)
		{
			if (!string.IsNullOrEmpty(fe.Name))
			{
				text.Append($" #{fe.Name}");
			}

			if (AutomationProperties.GetAutomationId(fe) is { Length: > 0 } automationId)
			{
				text.Append($" aid={automationId}");
			}

			if (fe is ContentControl { Content: { } content })
			{
				var label = content is string s ? s : content.GetType().Name;
				text.Append($" \"{(label.Length > 40 ? label[..40] : label)}\"");
			}

			if (fe is Control control)
			{
				text.Append($" {control.FocusState}");
			}

			try
			{
				var bounds = fe.TransformToVisual(null).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
				text.Append($" [{bounds.X:F0},{bounds.Y:F0} {bounds.Width:F0}x{bounds.Height:F0}]");
			}
			catch
			{
				text.Append(" [not in tree]");
			}
		}

		return text.ToString();
	}

	private static string ShortDevice(string? deviceId)
		=> deviceId is null ? "-" : deviceId.Length > 24 ? deviceId[^24..] : deviceId;
}
