#nullable enable

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Runtime;
using Windows.ApplicationModel.Background;

namespace Uno.UI.Tests.Windows_ApplicationModel.Background;

[UITestClass]
public class Given_LinuxBackgroundTaskSchedulerExtension
{
	[TestMethod]
	public void When_ServiceIsBuilt_Then_WorkingDirectoryIsNotQuoted()
	{
		var service = LinuxBackgroundTaskSchedulerExtension.BuildService(
			CreateRecord("/opt/my app/App", [], "/opt/my app/50%/"));

		// systemd rejects a quoted WorkingDirectory= as not absolute and refuses to load the unit.
		Assert.AreEqual(
			"WorkingDirectory=/opt/my app/50%%/",
			GetSetting(service, "WorkingDirectory="));
	}

	[TestMethod]
	public void When_ServiceIsBuilt_Then_ExecStartArgumentsAreQuotedAndEscaped()
	{
		var service = LinuxBackgroundTaskSchedulerExtension.BuildService(
			CreateRecord("/opt/my app/App", ["--task", "50%", "$HOME", "a\"b"], "/opt/my app/"));

		Assert.AreEqual(
			"ExecStart=\"/opt/my app/App\" \"--task\" \"50%%\" \"$$HOME\" \"a\\\"b\"",
			GetSetting(service, "ExecStart="));
	}

	private static string GetSetting(string unit, string prefix)
		=> unit
			.ReplaceLineEndings("\n")
			.Split('\n')
			.Single(line => line.StartsWith(prefix, StringComparison.Ordinal));

	private static BackgroundTaskRegistrationRecord CreateRecord(
		string executablePath,
		string[] arguments,
		string workingDirectory)
		=> new()
		{
			TaskId = Guid.NewGuid(),
			Name = "Unit file",
			TaskEntryPoint = "App.Task",
			Trigger = new TimeTrigger(15, oneShot: false),
			ExecutablePath = executablePath,
			ExecutableArguments = arguments,
			WorkingDirectory = workingDirectory
		};
}
