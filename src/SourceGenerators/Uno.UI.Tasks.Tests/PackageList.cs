namespace Uno.UI.Tasks.Tests;

internal static class PackageList
{
	private static readonly char[] _separators = [',', '\r', '\n'];

	/// <summary>
	/// Parses <c>Package.Id@Version</c> entries separated by commas and/or line breaks,
	/// e.g. <c>"Uno.WinUI@6.0.0, Newtonsoft.Json@13.0.3"</c>.
	/// </summary>
	public static (string Id, string Version)[] Parse(string list)
		=> [.. list.Split(_separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(entry =>
			entry.Split('@', StringSplitOptions.TrimEntries) is [{ Length: > 0 } id, { Length: > 0 } version]
				? (id, version)
				: throw new ArgumentException($"'{entry}' is not in the Package.Id@Version form.", nameof(list)))];
}
