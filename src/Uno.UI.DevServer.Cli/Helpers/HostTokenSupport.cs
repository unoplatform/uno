using Microsoft.Extensions.Logging;
using Uno.UI.DevServer.Cli.Mcp;
using Uno.UI.RemoteControl.Host;

namespace Uno.UI.DevServer.Cli.Helpers;

/// <summary>
/// A host or licensing add-in from before personal access tokens would keep the token in its environment, record no
/// fingerprint, or sign in with whatever the machine has saved, so a CLI holding a token only starts a host and
/// licensing add-in that know tokens.
/// </summary>
internal static class HostTokenSupport
{
	/// <summary>Exit code of a command refused because the devserver host, its licensing add-in or Uno.Settings is too old for tokens.</summary>
	public const int TooOldExitCode = 7;

	public const string TooOldMessage = "This Uno.Sdk's devserver doesn't support personal access tokens. Update Uno.Sdk.";

	public const string AddInsUnknownMessage =
		"The devserver's add-ins couldn't be resolved, so the licensing add-in couldn't be checked for personal access token support. "
		+ "Restore the solution, or start without " + PlatformToken.VariableName + ".";

	internal const string LicensingAddInFileName = "Uno.Settings.DevServer.dll";
	internal const string LicensingSdkFileName = "Uno.Licensing.Sdk.dll";

	// The licensing add-in ships the licensing SDK beside it, and an SDK that reads the token defines this type.
	// The type's full name is the capability contract with uno.licensing, as PlatformToken's is with the host.
	internal const string LicensingSdkTokenNamespace = "Uno.Licensing.Sdk";
	internal const string LicensingSdkTokenType = "PlatformToken";

	/// <summary>
	/// Why this process may not start the host at <paramref name="hostPath"/> with <paramref name="addIns"/> (null when
	/// they couldn't be resolved); null when it may.
	/// </summary>
	public static string? Refusal(string hostPath, IEnumerable<string>? addIns, ILogger? logger = null)
	{
		if (PlatformToken.Value is null)
		{
			return null;
		}

		if (!HostSupportsTokens(hostPath, logger))
		{
			return TooOldMessage;
		}

		if (addIns is null)
		{
			return AddInsUnknownMessage;
		}

		foreach (var addIn in addIns)
		{
			if (LicensingAddInRefusal(addIn, logger) is { } refusal)
			{
				return refusal;
			}
		}

		return null;
	}

	public static bool Allows(string hostPath, IEnumerable<string>? addIns, ILogger? logger = null)
		=> Refusal(hostPath, addIns, logger) is null;

	/// <exception cref="CommandExitException">The host or the licensing add-in is too old for tokens, or couldn't be checked.</exception>
	public static void EnsureAllows(string hostPath, IEnumerable<string>? addIns, ILogger? logger = null)
	{
		if (Refusal(hostPath, addIns, logger) is { } refusal)
		{
			throw new CommandExitException(TooOldExitCode, refusal);
		}
	}

	/// <summary>Splits the semicolon-separated add-in list the CLI passes to the host; null stays null (not resolved).</summary>
	public static IEnumerable<string>? SplitAddIns(string? addIns)
		=> addIns?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

	/// <summary>
	/// The add-in list a host started with <paramref name="resolved"/> and then <paramref name="passthrough"/> loads: the
	/// last <c>--addins</c> wins, as the host's configuration reads it.
	/// </summary>
	public static string? EffectiveAddIns(string? resolved, IReadOnlyList<string> passthrough)
	{
		var effective = resolved;
		for (var i = 0; i < passthrough.Count; i++)
		{
			// The prefixes the command-line configuration provider strips: "--", "/", or none for key=value.
			var argument = passthrough[i];
			var name = argument.StartsWith("--", StringComparison.Ordinal) ? argument[2..] : argument.StartsWith('/') ? argument[1..] : argument;
			var separator = name.IndexOf('=');
			var key = separator < 0 ? name : name[..separator];
			if (!key.Equals("addins", StringComparison.OrdinalIgnoreCase) || (separator < 0 && name.Length == argument.Length))
			{
				continue;
			}

			if (separator >= 0)
			{
				effective = name[(separator + 1)..];
			}
			else if (i + 1 < passthrough.Count)
			{
				effective = passthrough[++i];
			}
		}

		return effective;
	}

	/// <summary>
	/// Why <c>start</c> in this process would refuse: a workspace devserver under another sign-in
	/// (<see cref="PlatformToken.SignInMismatchExitCode"/>), or, with none running or one start replaces, a host or licensing add-in too old for the
	/// token (<see cref="TooOldExitCode"/>).
	/// </summary>
	public static ValidationIssue? StartIssue(ActiveServerInfo? workspaceServer, string? hostPath, IEnumerable<string>? addIns, ILogger? logger = null)
	{
		if (workspaceServer is not null)
		{
			var replaced = DevServerProcessHelper.IsOrphanedServer(workspaceServer.ParentProcessId);
			var unparented = workspaceServer.ParentProcessId <= 0;
			if (!PlatformToken.IsSameSignIn(workspaceServer.CredentialFingerprint) && (!replaced || unparented))
			{
				return SignInMismatchIssue(PlatformToken.SignInMismatchMessage(workspaceServer.ProcessId, workspaceServer.Port));
			}

			if (!replaced)
			{
				return null;
			}
		}

		return hostPath is not null && Refusal(hostPath, addIns, logger) is { } refusal ? TooOldIssue(refusal) : null;
	}

	public static ValidationIssue TooOldIssue(string message) => new()
	{
		Code = IssueCode.HostTooOldForTokens,
		Severity = ValidationSeverity.Fatal,
		Message = message,
		Remediation = "Update the Uno.Sdk version in global.json and restore, or start without UNO_PLATFORM_TOKEN.",
	};

	public static ValidationIssue SignInMismatchIssue(string message) => new()
	{
		Code = IssueCode.HostSignInMismatch,
		Severity = ValidationSeverity.Fatal,
		Message = message,
		Remediation = "Stop the running devserver (uno.devserver stop) or use the same UNO_PLATFORM_TOKEN, then restart the MCP client.",
	};

	private static bool HostSupportsTokens(string hostPath, ILogger? logger)
		=> AssemblyMetadata.DefinesType(Path.ChangeExtension(hostPath, ".dll"), typeof(PlatformToken).Namespace!, nameof(PlatformToken), logger);

	private static string? LicensingAddInRefusal(string addIn, ILogger? logger)
	{
		if (!string.Equals(Path.GetFileName(addIn), LicensingAddInFileName, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}

		var sdk = Path.Combine(Path.GetDirectoryName(addIn) ?? string.Empty, LicensingSdkFileName);
		if (!File.Exists(sdk))
		{
			return $"The licensing add-in at {addIn} has no {LicensingSdkFileName} beside it, so its personal access token support couldn't be checked. Restore the solution, or start without {PlatformToken.VariableName}.";
		}

		return AssemblyMetadata.DefinesType(sdk, LicensingSdkTokenNamespace, LicensingSdkTokenType, logger) ? null : TooOldMessage;
	}
}
