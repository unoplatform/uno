using System.Reflection;
using System.Runtime.Versioning;
using Uno.Sdk.Tasks;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// The Uno.Sdk task assembly built from this repository, laid out in the test output the way the packed SDK lays it out
/// (see <c>_WriteUnoSdkPackageManifest</c> in the test project).
/// </summary>
internal static class BuiltUnoSdk
{
	private static readonly Assembly _tasks = typeof(ImplicitPackagesResolver_v0).Assembly;

	/// <summary>The Uno version stamped into the test copy of packages.json.</summary>
	public static string UnoVersion { get; } = typeof(BuiltUnoSdk).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
		.Single(attribute => attribute.Key == "UnoSdkTestUnoVersion").Value!;

	public static string TaskAssembly => _tasks.Location;

	/// <summary>Fails fast, with the fix, when packages.json isn't next to <see cref="TaskAssembly"/> for the tasks to read.</summary>
	public static void EnsurePackageManifest()
	{
		var manifest = Path.Join(Path.GetDirectoryName(TaskAssembly), "packages.json");
		if (!File.Exists(manifest))
		{
			throw new InvalidOperationException($"'{manifest}' is missing: the test project's _WriteUnoSdkPackageManifest target lays it out next to the task assembly.");
		}
	}

	/// <summary>
	/// Replaces <c>netX</c> in <paramref name="targetFramework"/> (e.g. <c>netX-desktop</c>) with the test host's .NET
	/// version, so restore needs no other targeting pack.
	/// </summary>
	public static string TargetFramework(string targetFramework)
	{
		var version = new FrameworkName(AppContext.TargetFrameworkName!).Version;
		return targetFramework.Replace("netX", $"net{version.Major}.{version.Minor}", StringComparison.Ordinal);
	}
}
