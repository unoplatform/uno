using System;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Uno.UI.RemoteControl.Host;

/// <summary>
/// The personal access token this process was started with, read once from <c>UNO_PLATFORM_TOKEN</c> and removed from
/// the environment so the processes it starts don't inherit it. Compiled into both the host and the CLI.
/// </summary>
internal static class PlatformToken
{
	public const string VariableName = "UNO_PLATFORM_TOKEN";

	/// <summary>The AppContext slot the licensing add-in reads the token from.</summary>
	public const string AppContextSlotName = "Uno.Platform.Token";

	public const string Prefix = "uno_pat_";

	public const string NotATokenMessage = VariableName + " doesn't look like a personal access token.";

	/// <summary>The captured token, or null when the process was started without one.</summary>
	public static string? Value { get; private set; }

	/// <summary>
	/// Identifies the token without revealing it: the first 16 bytes, in hex, of its SHA-256; null without a token.
	/// </summary>
	public static string? Fingerprint => Value is { } token ? ComputeFingerprint(token) : null;

	/// <summary>
	/// Reads and clears <see cref="VariableName"/>. Call as the first statement of <c>Main</c>.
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

		Value = value;
		return true;
	}

	/// <summary>Gives the token to the devserver host process about to be started, the only child that gets it.</summary>
	public static void HandOn(ProcessStartInfo startInfo)
	{
		if (Value is { } token)
		{
			startInfo.Environment[VariableName] = token;
		}
	}

	internal static string ComputeFingerprint(string token)
		=> Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)), 0, 16).ToLowerInvariant();

	internal static void SetForTests(string? token) => Value = token;
}
