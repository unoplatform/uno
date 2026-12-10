using System.Diagnostics;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// Runs <c>dotnet msbuild</c> out of process, so the targets under test are evaluated as an SDK user would see them.
/// </summary>
internal static class DotnetMSBuild
{
	private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

	/// <param name="environment">Variables to set for msbuild, on top of the test host's.</param>
	public static Result Run(string workingDirectory, IEnumerable<string> arguments, IReadOnlyDictionary<string, string>? environment = null)
	{
		var startInfo = new ProcessStartInfo("dotnet")
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			WorkingDirectory = workingDirectory,
		};
		foreach (var argument in (string[])["msbuild", "-nologo", "-nodeReuse:false", .. arguments])
		{
			startInfo.ArgumentList.Add(argument);
		}
		startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
		// Keeps the first-run banner of a fresh SDK out of stdout, which -getProperty/-getItem callers parse as JSON.
		startInfo.Environment["DOTNET_NOLOGO"] = "1";
		foreach (var (name, value) in environment ?? new Dictionary<string, string>())
		{
			startInfo.Environment[name] = value;
		}

		using var process = Process.Start(startInfo)!;
		var stdout = process.StandardOutput.ReadToEndAsync();
		var stderr = process.StandardError.ReadToEndAsync();
		if (!process.WaitForExit(Timeout))
		{
			process.Kill(entireProcessTree: true);
			process.WaitForExit();
			throw new TimeoutException($"dotnet msbuild did not exit within {Timeout}.{Environment.NewLine}{stdout.Result}{stderr.Result}");
		}
		process.WaitForExit();

		return new Result(process.ExitCode, stdout.Result, stderr.Result);
	}

	/// <summary>
	/// Runs <paramref name="test"/> in a new temp directory, with empty <c>Directory.*</c> files so msbuild imports none
	/// from above it. A failing test keeps the directory, and prints where, to rerun msbuild on its inputs.
	/// </summary>
	public static void WithTempDirectory(string prefix, Action<string> test)
	{
		var directory = Directory.CreateTempSubdirectory(prefix).FullName;
		foreach (var name in (string[])["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"])
		{
			File.WriteAllText(Path.Join(directory, name), "<Project />");
		}

		try
		{
			test(directory);
		}
		catch
		{
			Console.WriteLine($"Test inputs kept in '{directory}'.");
			throw;
		}
		TryDeleteDirectory(directory);
	}

	/// <summary>Deletes a test's scratch directory without letting a locked file hide the test's own failure.</summary>
	public static void TryDeleteDirectory(string directory)
	{
		try
		{
			Directory.Delete(directory, recursive: true);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// Leaving a temp folder behind must never fail a test run.
		}
	}

	public record Result(int ExitCode, string StandardOutput, string StandardError)
	{
		public string Output => StandardOutput + StandardError;
	}
}
