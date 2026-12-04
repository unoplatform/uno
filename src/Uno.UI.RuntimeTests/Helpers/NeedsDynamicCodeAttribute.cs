using System;
using System.Runtime.CompilerServices;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Skips a test where the runtime can't generate or load code, i.e. under NativeAOT: loading assemblies into an
/// <see cref="System.Runtime.Loader.AssemblyLoadContext"/>, applying Hot Reload deltas, and the like.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class NeedsDynamicCodeAttribute : ConditionBaseAttribute
{
	public NeedsDynamicCodeAttribute()
		: base(ConditionMode.Include)
	{
		IgnoreMessage = "Test needs dynamic code, which NativeAOT doesn't support";
	}

	public override bool IsConditionMet => RuntimeFeature.IsDynamicCodeSupported;

	public override string GroupName => nameof(NeedsDynamicCodeAttribute);
}
