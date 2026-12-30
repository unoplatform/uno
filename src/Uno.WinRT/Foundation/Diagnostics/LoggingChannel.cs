#nullable enable

namespace Windows.Foundation.Diagnostics;

public partial class LoggingChannel
{
	/// <summary>
	/// Gets a value that indicates whether at least one session is logging events from this channel.
	/// </summary>
	/// <remarks>
	/// Uno approximation: always <c>false</c>, as no ETW listener can be attached on Uno targets.
	/// Callers that guard on it skip logging on purpose.
	/// </remarks>
	public bool Enabled => false;

	/// <summary>
	/// Indicates whether at least one session is listening for events from the channel.
	/// </summary>
	/// <remarks>
	/// This property is functionally equivalent to Enabled
	/// <para>
	/// Uno approximation: always <c>false</c>, see <see cref="Enabled"/>.
	/// </para>
	/// </remarks>
	public bool IsEnabled() => false;

	/// <summary>
	/// Indicates whether at least one session is listening for events with the specified event severity level from the channel.
	/// </summary>
	/// <remarks>
	/// This property is equivalent to channel.Enabled &amp;&amp; channel.Level &lt;= level.
	/// <para>
	/// Uno approximation: always <c>false</c>, see <see cref="Enabled"/>.
	/// </para>
	/// </remarks>
	public bool IsEnabled(LoggingLevel level) => false;

	/// <summary>
	/// Indicates whether at least one session is listening for events with the specified level and keywords from this channel.
	/// </summary>
	/// <remarks>
	/// Uno approximation: always <c>false</c>, see <see cref="Enabled"/>.
	/// </remarks>
	public bool IsEnabled(LoggingLevel level, long keywords) => false;
}
