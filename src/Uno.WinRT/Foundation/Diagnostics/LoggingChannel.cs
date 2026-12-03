namespace Windows.Foundation.Diagnostics;

public partial class LoggingChannel
{
	// No ETW listener can be attached on Uno targets.
	public bool Enabled => false;
}
