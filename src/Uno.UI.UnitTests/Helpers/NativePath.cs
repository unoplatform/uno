#nullable enable

using System.IO;

namespace Uno.UI.Tests.Helpers;

internal static class NativePath
{
	// Test data is written with Windows separators, while the code under test uses the running OS's.
	public static string? From(string? path) => path?.Replace('\\', Path.DirectorySeparatorChar);
}
