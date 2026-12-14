using Uno.Xaml;

namespace MonoTests.Uno.Xaml;

internal static class CoreLibrary
{
	// "mscorlib" on .NET Framework, "System.Private.CoreLib" on .NET
	public static readonly string Name = typeof(object).Assembly.GetName().Name;

	// The XML fixtures spell out "mscorlib", while an object reader reports the running runtime's assembly.
	public static string NameFor(XamlReader reader) => reader is XamlXmlReader ? "mscorlib" : Name;
}
