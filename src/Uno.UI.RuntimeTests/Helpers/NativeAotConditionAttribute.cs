using System;
using System.Runtime.CompilerServices;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Skips a test on the given platforms when the app runs on NativeAOT, for a known NativeAOT gap there.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class NativeAotConditionAttribute : ConditionBaseAttribute
{
	public NativeAotConditionAttribute(RuntimeTestPlatforms excludedPlatforms, string reason)
		: base(ConditionMode.Exclude)
	{
		Platforms = excludedPlatforms;
		IgnoreMessage = $"Test is skipped under NativeAOT on {excludedPlatforms}: {reason}";
	}

	public RuntimeTestPlatforms Platforms { get; }

	public override bool IsConditionMet
		=> !RuntimeFeature.IsDynamicCodeSupported && Platforms.HasFlag(RuntimeTestsPlatformHelper.CurrentPlatform);

	public override string GroupName => nameof(NativeAotConditionAttribute);
}
