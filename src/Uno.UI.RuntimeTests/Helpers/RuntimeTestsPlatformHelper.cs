using System;
using Uno.UI.Helpers;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

internal static class RuntimeTestsPlatformHelper
{
	/// <summary>
	/// Returns the current runtime test platform.
	/// </summary>
	public static RuntimeTestPlatforms CurrentPlatform
		=> RuntimePlatformHelper.Current is not UnoRuntimePlatform.Unknown and var platform
			? (RuntimeTestPlatforms)platform
			: throw new InvalidOperationException("Unrecognized runtime platform.");
}
