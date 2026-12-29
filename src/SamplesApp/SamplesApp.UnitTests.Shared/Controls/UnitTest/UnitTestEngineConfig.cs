namespace Uno.UI.Samples.Tests;

public class UnitTestEngineConfig
{
	public const int DefaultRepeatCount = 3;

	public static UnitTestEngineConfig Default { get; } = new UnitTestEngineConfig();

	public string[] Filters { get; set; }

	public int Attempts { get; set; } = DefaultRepeatCount;

	public bool IsConsoleOutputEnabled { get; set; }

	public bool IsRunningIgnored { get; set; }

	/// <summary>
	/// Runs only the tests that <see cref="Uno.UI.RuntimeTests.PlatformTestScope"/> keeps for targets other than Win32.
	/// </summary>
	public bool IsPlatformScope { get; set; }

	public bool IsUnloadingTestContent { get; set; }

	public int Iterations { get; set; } = 1;
}
