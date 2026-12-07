#nullable enable

using System;
#if __IOS__
using Foundation;
using Uno.Disposables;
using Windows.Storage.Internal;
#endif

namespace Windows.Storage
{
	// For the runtime tests of the security scopes of iOS picker items. The simulator starts a scope only outside the app's container,
	// so the tests stand in for starting and stopping one.
	partial class StorageFile
	{
#if __IOS__
		internal static IDisposable SimulateSecurityScopesForTests(Action<string> onStarted, Action<string> onStopped)
		{
			SecurityScopeManager.StartForTests = url =>
			{
				onStarted(url.Path!);
				return true;
			};
			SecurityScopeManager.StopForTests = url => onStopped(url.Path!);

			return Disposable.Create(() =>
			{
				SecurityScopeManager.StartForTests = null;
				SecurityScopeManager.StopForTests = null;
			});
		}

		internal static int GetSecurityScopeReferencesForTests(string path) => SecurityScopeManager.GetReferencesForTests(NSUrl.FromFilename(path));
#else
		internal static IDisposable SimulateSecurityScopesForTests(Action<string> onStarted, Action<string> onStopped) => throw new PlatformNotSupportedException();

		internal static int GetSecurityScopeReferencesForTests(string path) => throw new PlatformNotSupportedException();
#endif
	}
}
