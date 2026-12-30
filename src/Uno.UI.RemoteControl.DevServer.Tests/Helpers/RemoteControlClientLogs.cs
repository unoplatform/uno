using System.Collections.Concurrent;
using Uno.Foundation.Logging;
using UnoLogLevel = Uno.Foundation.Logging.LogLevel;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

/// <summary>
/// Captures what <see cref="RemoteControlClient"/> logs. Installed for the whole assembly because Uno caches the
/// logger of a type on first use: installing it from a test would come too late if another test ran first.
/// </summary>
[TestClass]
public static class RemoteControlClientLogs
{
	private static ConcurrentQueue<(UnoLogLevel Level, string Message)> _entries = new();

	[AssemblyInitialize]
	public static void Install(TestContext _)
		=> Uno.Foundation.Logging.LoggerFactory.ExternalLoggerFactory = new Factory();

	public static void Clear()
		=> _entries = new();

	internal static string[] At(UnoLogLevel level)
		=> [.. _entries.Where(entry => entry.Level == level).Select(entry => entry.Message)];

	private sealed class Factory : IExternalLoggerFactory
	{
		public IExternalLogger CreateLogger(string categoryName)
			=> new Logger(categoryName == typeof(RemoteControlClient).FullName ? UnoLogLevel.Debug : UnoLogLevel.None);
	}

	private sealed class Logger(UnoLogLevel level) : IExternalLogger
	{
		public UnoLogLevel LogLevel => level;

		public void Log(UnoLogLevel logLevel, string? message, Exception? exception = null)
			=> _entries.Enqueue((logLevel, message ?? ""));
	}
}
