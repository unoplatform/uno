using Uno.UI.DevServer.Cli.Mcp;
using Uno.UI.RemoteControl.Host;

namespace Uno.UI.DevServer.Cli.Helpers;

/// <summary>
/// A host from before personal access tokens would keep the token in its environment and record no fingerprint,
/// so a CLI holding a token only starts hosts that know <see cref="PlatformToken"/>.
/// </summary>
internal static class HostTokenSupport
{
	public const int TooOldExitCode = 7;

	public const string TooOldMessage = "This Uno.Sdk's devserver doesn't support personal access tokens. Update Uno.Sdk.";

	/// <summary>Whether this process may start the host at <paramref name="hostPath"/>.</summary>
	public static bool Allows(string hostPath)
		=> PlatformToken.Value is null
			|| AssemblyMetadata.DefinesType(Path.ChangeExtension(hostPath, ".dll"), typeof(PlatformToken).Namespace!, nameof(PlatformToken));

	public static ValidationIssue Issue => new()
	{
		Code = IssueCode.HostTooOldForTokens,
		Severity = ValidationSeverity.Fatal,
		Message = TooOldMessage,
		Remediation = "Update the Uno.Sdk version in global.json, or start without UNO_PLATFORM_TOKEN.",
	};
}
