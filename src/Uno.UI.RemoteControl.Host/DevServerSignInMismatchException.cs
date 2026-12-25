using System;

namespace Uno.UI.RemoteControl.Host;

/// <summary>
/// A devserver for the solution is running with a different personal access token, or with one where this process
/// has none (or the reverse), so it can't be reused.
/// </summary>
internal sealed class DevServerSignInMismatchException : Exception
{
	public const string DefaultMessage =
		"A devserver for this solution is running with a different sign-in. Stop it with uno.devserver stop, or use the same "
		+ PlatformToken.VariableName + ".";

	public DevServerSignInMismatchException(AmbientRegistry.DevServerRegistration registration)
		: base(DefaultMessage)
	{
		Registration = registration;
	}

	/// <summary>The running devserver that was refused.</summary>
	public AmbientRegistry.DevServerRegistration Registration { get; }
}
