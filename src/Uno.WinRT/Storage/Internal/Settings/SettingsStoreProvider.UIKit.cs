#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;
using Windows.Storage;

namespace Uno.Storage.Internal;

partial class SettingsStoreProvider
{
	// A single set of stores backs every locality, as the UnoApplicationData suite always did.
	internal static partial ApplicationDataLocality GetBackingLocality(ApplicationDataLocality locality) => ApplicationDataLocality.Local;

	internal static partial SettingsStoreProvider Create(ApplicationDataLocality locality) => new UserDefaultsStoreProvider();
}

/// <summary>
/// Keeps every container in an <see cref="NSUserDefaults"/> suite of its own.
/// </summary>
internal sealed partial class UserDefaultsStoreProvider : SettingsStoreProvider
{
	internal override ISettingsStore OpenRoot() => new UserDefaultsStore(UnoUserDefaults.Instance, UnoUserDefaults.SuiteName);

	internal override ISettingsStore OpenIndex() => OpenContainer("Index");

	internal override ISettingsStore OpenContainer(string id)
	{
		var suiteName = GetSuiteName(id);

		return new UserDefaultsStore(new NSUserDefaults(suiteName, NSUserDefaultsType.SuiteName), suiteName);
	}

	internal override void DeleteContainer(string id)
	{
		var suiteName = GetSuiteName(id);
		using NSUserDefaults defaults = new(suiteName, NSUserDefaultsType.SuiteName);

		defaults.RemovePersistentDomain(suiteName);
		defaults.Synchronize();
	}

	private static string GetSuiteName(string id) => UnoUserDefaults.SuiteName + "." + id;

	private sealed partial class UserDefaultsStore : ISettingsStore
	{
		// The domain a suite's values are written to: the suite, for the current user, on any host.
		private static readonly IntPtr _currentUser = GetCoreFoundationConstant("kCFPreferencesCurrentUser");
		private static readonly IntPtr _anyHost = GetCoreFoundationConstant("kCFPreferencesAnyHost");

		private readonly NSUserDefaults _defaults;
		private readonly string _suiteName;
		private readonly NSString _nativeSuiteName;

		internal UserDefaultsStore(NSUserDefaults defaults, string suiteName)
		{
			_defaults = defaults;
			_suiteName = suiteName;
			_nativeSuiteName = new NSString(suiteName);
		}

		// The keys the suite itself owns. The defaults object would also answer for the application and
		// global domains, which are part of its search list.
		private NSDictionary? Domain => _defaults.PersistentDomainForName(_suiteName);

		public int Count => (int)(Domain?.Count ?? 0);

		public bool ContainsKey(string key)
		{
			if (!CanReadSingleValue)
			{
				return Domain?.ContainsKey((NSString)key) ?? false;
			}

			var handle = CopyValue(key);

			if (handle == IntPtr.Zero)
			{
				return false;
			}

			CFRelease(handle);
			return true;
		}

		public bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
		{
			if (!CanReadSingleValue)
			{
				value = Domain is { } domain && domain.TryGetValue((NSString)key, out var domainValue)
					? domainValue?.ToString()
					: null;

				return value is not null;
			}

			var handle = CopyValue(key);

			if (handle == IntPtr.Zero)
			{
				value = null;
				return false;
			}

			using var nativeValue = Runtime.GetNSObject<NSObject>(handle, owns: true);
			value = nativeValue?.ToString();

			return value is not null;
		}

		private static bool CanReadSingleValue => _currentUser != IntPtr.Zero && _anyHost != IntPtr.Zero;

		/// <summary>
		/// Reads one key of the suite's own domain, without building a dictionary of the whole domain.
		/// </summary>
		/// <returns>A reference the caller owns, or zero when the suite does not have the key.</returns>
		private IntPtr CopyValue(string key)
		{
			using NSString nativeKey = new(key);

			var handle = CFPreferencesCopyValue(nativeKey.Handle, _nativeSuiteName.Handle, _currentUser, _anyHost);

			GC.KeepAlive(_nativeSuiteName);
			return handle;
		}

		private static IntPtr GetCoreFoundationConstant(string name)
		{
			var library = Dlfcn.dlopen(Constants.CoreFoundationLibrary, 0);

			return library == IntPtr.Zero ? IntPtr.Zero : Dlfcn.GetIntPtr(library, name);
		}

		[LibraryImport(Constants.CoreFoundationLibrary)]
		private static partial IntPtr CFPreferencesCopyValue(IntPtr key, IntPtr applicationId, IntPtr userName, IntPtr hostName);

		[LibraryImport(Constants.CoreFoundationLibrary)]
		private static partial void CFRelease(IntPtr handle);

		public IReadOnlyCollection<string> GetKeys()
		{
			List<string> keys = new();

			if (Domain is { } domain)
			{
				foreach (var nativeKey in domain.Keys)
				{
					if (nativeKey?.ToString() is { } key)
					{
						keys.Add(key);
					}
				}
			}

			return keys;
		}

		public IReadOnlyCollection<KeyValuePair<string, string>> GetEntries()
		{
			List<KeyValuePair<string, string>> entries = new();

			if (Domain is { } domain)
			{
				foreach (var pair in domain)
				{
					if (pair.Key?.ToString() is { } key && pair.Value?.ToString() is { } value)
					{
						entries.Add(new(key, value));
					}
				}
			}

			return entries;
		}

		public void Set(string key, string value)
			=> _defaults.SetValueForKey((NSString)value, (NSString)key);

		public string GetOrAdd(string key, string value)
		{
			lock (_defaults)
			{
				if (TryGetValue(key, out var current))
				{
					return current;
				}

				Set(key, value);
				return value;
			}
		}

		public bool Remove(string key)
		{
			if (!ContainsKey(key))
			{
				return false;
			}

			_defaults.RemoveObject(key);
			_defaults.Synchronize();

			return true;
		}

		public void Remove(IReadOnlyCollection<string> keys)
		{
			foreach (var key in keys)
			{
				_defaults.RemoveObject(key);
			}

			_defaults.Synchronize();
		}

		// Drops the whole suite in one native call instead of marshaling a removal per key.
		public void Clear()
		{
			_defaults.RemovePersistentDomain(_suiteName);
			_defaults.Synchronize();
		}
	}
}
