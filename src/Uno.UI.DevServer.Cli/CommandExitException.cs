namespace Uno.UI.DevServer.Cli;

/// <summary>
/// Ends the command with <see cref="ExitCode"/>, writing <see cref="Exception.Message"/> to standard error as is.
/// </summary>
internal sealed class CommandExitException(int exitCode, string message) : Exception(message)
{
	public int ExitCode { get; } = exitCode;
}
