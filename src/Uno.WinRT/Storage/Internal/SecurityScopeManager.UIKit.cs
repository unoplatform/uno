#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Foundation;
using Uno.Disposables;

namespace Windows.Storage.Internal
{
	public static class SecurityScopeManager
	{
		private static readonly object _syncLock = new object();
		private static readonly Dictionary<string, Scope> _activeScopes = new Dictionary<string, Scope>();

		// For the runtime tests: stand-ins for starting and stopping a scope, which the simulator only does outside the app's container.
		internal static Func<NSUrl, bool>? StartForTests;
		internal static Action<NSUrl>? StopForTests;

		public static IDisposable BeginScope(NSUrl url)
		{
			lock (_syncLock)
			{
				var absoluteString = url.AbsoluteString ?? throw new ArgumentException("The URL has no absolute string.", nameof(url));
				if (!_activeScopes.TryGetValue(absoluteString, out var scope))
				{
					bool scopeStarted;
					try
					{
						scopeStarted = StartForTests?.Invoke(url) ?? url.StartAccessingSecurityScopedResource();
					}
					catch (Exception ex)
					{
						throw new UnauthorizedAccessException("Could not access file system item. " + ex);
					}

					if (!scopeStarted)
					{
						return Disposable.Empty;
					}

					scope = new Scope(url, absoluteString);
					_activeScopes[absoluteString] = scope;
				}

				scope.References++;
				return new Reference(scope);
			}
		}

		internal static int GetReferencesForTests(NSUrl url)
		{
			lock (_syncLock)
			{
				return _activeScopes.TryGetValue(url.AbsoluteString ?? string.Empty, out var scope) ? scope.References : 0;
			}
		}

		private static void Release(Scope scope)
		{
			lock (_syncLock)
			{
				if (--scope.References > 0)
				{
					return;
				}

				_activeScopes.Remove(scope.Key);

				// Stopped on the URL object that started it.
				if (StopForTests is { } stop)
				{
					stop(scope.Url);
				}
				else
				{
					scope.Url.StopAccessingSecurityScopedResource();
				}
			}
		}

		private sealed class Scope(NSUrl url, string key)
		{
			public NSUrl Url { get; } = url;

			public string Key { get; } = key;

			public int References { get; set; }
		}

		private sealed class Reference(Scope scope) : IDisposable
		{
			private Scope? _scope = scope;

			public void Dispose()
			{
				if (Interlocked.Exchange(ref _scope, null) is { } scope)
				{
					Release(scope);
				}
			}
		}
	}
}
