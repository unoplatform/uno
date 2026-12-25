using System;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Uno.UI.RemoteControl.Host;

/// <summary>
/// The personal access token this process was started with, read once from <c>UNO_PLATFORM_TOKEN</c> and removed from
/// the process environment so the processes it starts don't inherit it. The operating system may still show the
/// original environment to the same user (on Linux, <c>/proc/&lt;pid&gt;/environ</c>). Compiled into both the host
/// and the CLI.
/// </summary>
/// <remarks>
/// The CLI detects a host that supports tokens by this type's full name in the host assembly: the name is the
/// capability contract, so don't rename or move it.
/// </remarks>
internal static class PlatformToken
{
	public const string VariableName = "UNO_PLATFORM_TOKEN";

	/// <summary>The AppContext slot the licensing add-in reads the token from.</summary>
	public const string AppContextSlotName = "Uno.Platform.Token";

	public const string Prefix = "uno_pat_";

	public const string NotATokenMessage = VariableName + " doesn't look like a personal access token.";

	/// <summary>Exit code of a start refused because a devserver for the solution runs with another sign-in.</summary>
	public const int SignInMismatchExitCode = 8;

	/// <summary>The captured token, or null when the process was started without one.</summary>
	public static string? Value { get; private set; }

	/// <summary>
	/// Identifies the token without revealing it: the first 16 bytes, in hex, of its SHA-256; null without a token.
	/// </summary>
	public static string? Fingerprint { get; private set; }

	/// <summary>
	/// Reads <see cref="VariableName"/> and removes it from the process environment. Call as the first statement of
	/// <c>Main</c>.
	/// </summary>
	/// <returns>False when the variable holds something that isn't a personal access token.</returns>
	public static bool TryCapture()
	{
		var value = Environment.GetEnvironmentVariable(VariableName)?.Trim();
		Environment.SetEnvironmentVariable(VariableName, null);
		if (string.IsNullOrEmpty(value))
		{
			return true;
		}

		if (!value.StartsWith(Prefix, StringComparison.Ordinal))
		{
			return false;
		}

		Set(value);
		return true;
	}

	/// <summary>
	/// Gives the token to a child that needs it: the devserver host, or the settings app running an account command.
	/// </summary>
	public static void HandOn(ProcessStartInfo startInfo)
	{
		if (Value is { } token)
		{
			startInfo.Environment[VariableName] = token;
		}
	}

	/// <summary>Whether a devserver registered with <paramref name="fingerprint"/> has this process's sign-in.</summary>
	public static bool IsSameSignIn(string? fingerprint)
		=> string.Equals(fingerprint, Fingerprint, StringComparison.Ordinal);

	public static string SignInMismatchMessage(int processId, int port)
		=> string.Format(
			CultureInfo.InvariantCulture,
			"A devserver (PID {0}, port {1}) is running with a different sign-in. Stop it with uno.devserver stop, or use the same {2}.",
			processId,
			port,
			VariableName);

	internal static string ComputeFingerprint(string token)
		=> Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)), 0, 16).ToLowerInvariant();

	internal static void SetForTests(string? token) => Set(token);

	private static void Set(string? token)
	{
		Value = token;
		Fingerprint = token is null ? null : ComputeFingerprint(token);
	}
}
