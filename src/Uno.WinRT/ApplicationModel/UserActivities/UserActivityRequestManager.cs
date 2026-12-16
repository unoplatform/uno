#nullable enable

using Windows.Foundation;
using Windows.Foundation.Metadata;

namespace Windows.ApplicationModel.UserActivities;

/// <summary>
/// Handle external requests to create a UserActivity.
/// </summary>
public partial class UserActivityRequestManager
{
	// Stateless, and user activities are unsupported, so one shared instance serves every view.
	private static readonly UserActivityRequestManager _instance = new();

	internal UserActivityRequestManager()
	{
	}

	/// <summary>
	/// Gets the UserActivityRequestManager associated with the current view.
	/// </summary>
	/// <remarks>
	/// Uno approximation: one shared instance is returned for every view.
	/// </remarks>
	public static UserActivityRequestManager GetForCurrentView() => _instance;

	/// <summary>
	/// Raised when a request is made to the application to create an on-demand UserActivity object.
	/// </summary>
	/// <remarks>
	/// This event is raised on the thread associated with the view that creates the UserActivityRequestManager.
	/// <para>
	/// Not implemented on Uno: the event is never raised.
	/// </para>
	/// </remarks>
	[Uno.NotImplemented]
	public event TypedEventHandler<UserActivityRequestManager, UserActivityRequestedEventArgs> UserActivityRequested
	{
		add => ApiInformation.TryRaiseNotImplemented("Windows.ApplicationModel.UserActivities.UserActivityRequestManager", "event TypedEventHandler<UserActivityRequestManager, UserActivityRequestedEventArgs> UserActivityRequestManager.UserActivityRequested");
		remove => ApiInformation.TryRaiseNotImplemented("Windows.ApplicationModel.UserActivities.UserActivityRequestManager", "event TypedEventHandler<UserActivityRequestManager, UserActivityRequestedEventArgs> UserActivityRequestManager.UserActivityRequested");
	}
}
