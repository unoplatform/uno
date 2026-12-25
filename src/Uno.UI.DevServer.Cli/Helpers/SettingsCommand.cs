using Microsoft.Extensions.Logging;

namespace Uno.UI.DevServer.Cli.Helpers;

/// <summary>
/// The account commands (<c>login</c>, <c>logout</c>, <c>status</c>, <c>token</c>) the CLI hands to the settings app.
/// </summary>
internal static class SettingsCommand
{
	public const string TooOldMessage = "This Uno.Settings doesn't support tokens. Update Uno.Sdk.";

	private const string LoginVerb = "login";
	private const string TokenVerb = "token";
	private const string HeadlessSwitch = "--headless";
	private const string WithTokenSwitch = "--with-token";

	// A settings app that runs every account command headless ships this type; older ones may open their window instead.
	// The type's full name is the capability contract with uno.licensing.
	internal const string TokenCommandsNamespace = "Uno.Settings.Cli";
	internal const string TokenCommandsType = "TokenCommands";

	private static readonly HashSet<string> Verbs = new(StringComparer.OrdinalIgnoreCase) { LoginVerb, "logout", "status", TokenVerb };

	public static bool IsSettingsVerb(string verb) => Verbs.Contains(verb);

	/// <summary>
	/// Whether the command runs as a console process. With a settings app that knows tokens, everything but a bare
	/// <c>login</c> does; with an older one, only what asks for <c>--headless</c> itself.
	/// </summary>
	public static bool RunsHeadless(IReadOnlyList<string> args, bool supportsTokens)
		=> supportsTokens
			? !args[0].Equals(LoginVerb, StringComparison.OrdinalIgnoreCase) || HasSwitch(args, HeadlessSwitch) || HasSwitch(args, WithTokenSwitch)
			: HasSwitch(args, HeadlessSwitch);

	public static bool NeedsTokenSupport(IReadOnlyList<string> args)
		=> args[0].Equals(TokenVerb, StringComparison.OrdinalIgnoreCase) || HasSwitch(args, WithTokenSwitch);

	public static IReadOnlyList<string> WithHeadless(IReadOnlyList<string> args)
		=> HasSwitch(args, HeadlessSwitch) ? args : [.. args, HeadlessSwitch];

	/// <summary>Whether the settings app at <paramref name="settingsPath"/> knows the token commands.</summary>
	public static bool SupportsTokens(string settingsPath, ILogger? logger = null)
		=> AssemblyMetadata.DefinesType(Path.ChangeExtension(settingsPath, ".dll"), TokenCommandsNamespace, TokenCommandsType, logger);

	private static bool HasSwitch(IReadOnlyList<string> args, string name)
		=> args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
}
