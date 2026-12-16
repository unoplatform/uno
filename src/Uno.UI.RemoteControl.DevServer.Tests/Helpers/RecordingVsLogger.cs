using System.Collections.Concurrent;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

internal sealed class RecordingVsLogger : Uno.UI.RemoteControl.VS.Helpers.ILogger
{
	public ConcurrentQueue<string> Errors { get; } = new();

	public void Debug(string message) { }

	public void Error(string message) => Errors.Enqueue(message);

	public void Info(string message) { }

	public void Verbose(string message) { }

	public void Warn(string message) { }
}
