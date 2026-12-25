namespace Uno.UI.DevServer.Cli.Helpers;

/// <summary>
/// The account commands (<c>login</c>, <c>logout</c>, <c>status</c>, <c>token</c>) the CLI hands to the settings app.
/// </summary>
internal static class SettingsCommand
{
	public const int TooOldExitCode = 7;

	public const string TooOldMessage = "This Uno.Settings doesn't support tokens. Update Uno.Sdk.";

	private const string LoginVerb = "login";
	private const string TokenVerb = "token";
	private const string HeadlessSwitch = "--headless";
	private const string WithTokenSwitch = "--with-token";

	// A settings app that can create and save tokens ships this type; older ones would open their window instead.
	internal const string TokenCommandsNamespace = "Uno.Settings.Cli";
	internal const string TokenCommandsType = "TokenCommands";

	private static readonly HashSet<string> Verbs = new(StringComparer.OrdinalIgnoreCase) { LoginVerb, "logout", "status", TokenVerb };

	public static bool IsSettingsVerb(string verb) => Verbs.Contains(verb);

	/// <summary>Everything but a bare <c>login</c> runs as a console process.</summary>
	public static bool RunsHeadless(IReadOnlyList<string> args)
		=> !args[0].Equals(LoginVerb, StringComparison.OrdinalIgnoreCase) || HasSwitch(args, HeadlessSwitch) || HasSwitch(args, WithTokenSwitch);

	public static bool NeedsTokenSupport(IReadOnlyList<string> args)
		=> args[0].Equals(TokenVerb, StringComparison.OrdinalIgnoreCase) || HasSwitch(args, WithTokenSwitch);

	public static IReadOnlyList<string> WithHeadless(IReadOnlyList<string> args)
		=> HasSwitch(args, HeadlessSwitch) ? args : [.. args, HeadlessSwitch];

	/// <summary>Whether the settings app at <paramref name="settingsPath"/> knows the token commands.</summary>
	public static bool SupportsTokens(string settingsPath)
		=> AssemblyMetadata.DefinesType(Path.ChangeExtension(settingsPath, ".dll"), TokenCommandsNamespace, TokenCommandsType);

	private static bool HasSwitch(IReadOnlyList<string> args, string name)
		=> args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
}
