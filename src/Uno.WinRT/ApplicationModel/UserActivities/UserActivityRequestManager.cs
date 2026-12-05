using Windows.Foundation;
using Windows.Foundation.Metadata;

namespace Windows.ApplicationModel.UserActivities;

public partial class UserActivityRequestManager
{
	private static readonly UserActivityRequestManager _instance = new();

	internal UserActivityRequestManager()
	{
	}

	public static UserActivityRequestManager GetForCurrentView() => _instance;

	// User activities are not supported: subscribing is allowed, but the event is never raised.
	[Uno.NotImplemented]
	public event TypedEventHandler<UserActivityRequestManager, UserActivityRequestedEventArgs> UserActivityRequested
	{
		add => ApiInformation.TryRaiseNotImplemented("Windows.ApplicationModel.UserActivities.UserActivityRequestManager", "event TypedEventHandler<UserActivityRequestManager, UserActivityRequestedEventArgs> UserActivityRequestManager.UserActivityRequested");
		remove => ApiInformation.TryRaiseNotImplemented("Windows.ApplicationModel.UserActivities.UserActivityRequestManager", "event TypedEventHandler<UserActivityRequestManager, UserActivityRequestedEventArgs> UserActivityRequestManager.UserActivityRequested");
	}
}
