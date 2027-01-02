#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Foundation.Logging;
using Uno.UI.Composition.WebGpu;

namespace Uno.UI.Tests.CompositionTests;

// A buffer past a device limit is refused every frame it is asked for, so the pool logs each limit's first refusal
// only: the buffer limit and the storage binding limit each get their own warning.
[UITestClass]
public class Given_WebGpuBufferPool
{
	private const int PastBinding = 200 << 20;   // past the 128 MB binding limit, within the 256 MB buffer limit
	private const int PastBuffer = 300 << 20;

	[TestMethod]
	public void When_Each_Limit_Refuses_Then_Each_Logs_Its_First_Refusal_Once()
	{
		var warnings = LogRefusals(() =>
		{
			Assert.IsTrue(WebGpuBufferPool.TooLarge(PastBinding, WebGpuBufferPool.MaxStorageBindingBytes));
			Assert.IsTrue(WebGpuBufferPool.TooLarge(PastBuffer));
			Assert.IsTrue(WebGpuBufferPool.TooLarge(PastBinding, WebGpuBufferPool.MaxStorageBindingBytes));
			Assert.IsTrue(WebGpuBufferPool.TooLarge(PastBuffer));
		});

		Assert.AreEqual(2, warnings.Count, string.Join(Environment.NewLine, warnings));
		StringAssert.Contains(warnings[0], $"{WebGpuBufferPool.MaxStorageBindingBytes}-byte limit");
		StringAssert.Contains(warnings[1], $"{WebGpuBufferPool.MaxBufferBytes}-byte limit");
	}

	[TestMethod]
	public void When_The_Buffer_Limit_Refuses_First_Then_The_Binding_Limit_Still_Logs()
	{
		var warnings = LogRefusals(() =>
		{
			Assert.IsTrue(WebGpuBufferPool.TooLarge(PastBuffer));
			Assert.IsTrue(WebGpuBufferPool.TooLarge(PastBuffer, WebGpuBufferPool.MaxStorageBindingBytes));
		});

		Assert.AreEqual(2, warnings.Count, string.Join(Environment.NewLine, warnings));
		StringAssert.Contains(warnings[1], $"{WebGpuBufferPool.MaxStorageBindingBytes}-byte limit");
	}

	[TestMethod]
	public void When_Within_Both_Limits_Then_Nothing_Is_Refused_Or_Logged()
	{
		var warnings = LogRefusals(() =>
		{
			Assert.IsFalse(WebGpuBufferPool.TooLarge(PastBinding));
			Assert.IsFalse(WebGpuBufferPool.TooLarge(1 << 20, WebGpuBufferPool.MaxStorageBindingBytes));
		});

		Assert.AreEqual(0, warnings.Count, string.Join(Environment.NewLine, warnings));
	}

	// Runs the calls with both log flags cleared and the pool's logger swapped for one that collects the warnings.
	private static List<string> LogRefusals(Action calls)
	{
		Assert.IsNotNull(LoggerFactory.ExternalLoggerFactory, "No logger factory: every logger is the null one.");
		var flags = new[] { Flag("_bufferLimitLogged"), Flag("_bindingLimitLogged") };
		var saved = Array.ConvertAll(flags, f => (bool)f.GetValue(null)!);
		var loggers = (Dictionary<string, Logger>)typeof(LoggerFactory)
			.GetField("_loggers", BindingFlags.NonPublic | BindingFlags.Instance)!
			.GetValue(LogExtensionPoint.Factory)!;
		var gate = typeof(LoggerFactory).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
		var name = typeof(WebGpuBufferPool).FullName!;
		var collector = new Collector();
		Logger? previousLogger;
		lock (gate)
		{
			loggers.TryGetValue(name, out previousLogger);
			loggers[name] = new Logger(collector);
		}
		try
		{
			foreach (var f in flags) { f.SetValue(null, false); }
			calls();
			return collector.Warnings;
		}
		finally
		{
			for (var i = 0; i < flags.Length; i++) { flags[i].SetValue(null, saved[i]); }
			lock (gate)
			{
				if (previousLogger is not null) { loggers[name] = previousLogger; }
				else { loggers.Remove(name); }
			}
		}
	}

	private static FieldInfo Flag(string name)
		=> typeof(WebGpuBufferPool).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!;

	private sealed class Collector : IExternalLogger
	{
		public List<string> Warnings { get; } = new();

		public LogLevel LogLevel => LogLevel.Warning;

		public void Log(LogLevel logLevel, string? message, Exception? exception = null)
		{
			if (logLevel == LogLevel.Warning) { Warnings.Add(message ?? ""); }
		}
	}
}
