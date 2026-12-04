#nullable enable

using System;

namespace Uno.UI.Runtime;

internal static class LinuxBackgroundTaskExtensions
{
	internal static void Register()
	{
		if (OperatingSystem.IsLinux())
		{
			LinuxBackgroundTaskSchedulerExtension.RegisterExtension();
		}
	}
}
