#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Android.Content;
using Uno.Foundation.Logging;
using Windows.Storage;

namespace Uno.Storage.Internal;

partial class SettingsStoreProvider
{
	// A single set of stores backs every locality, as the default preferences always did.
	internal static partial ApplicationDataLocality GetBackingLocality(ApplicationDataLocality locality) => ApplicationDataLocality.Local;

	internal static partial SettingsStoreProvider Create(ApplicationDataLocality locality) => new SharedPreferencesStoreProvider();
}

/// <summary>
/// Keeps every container in a preferences file of its own, which Android loads when it is first opened.
/// </summary>
/// <remarks>
/// The root container is the "UnoApplicationData" file. Up to Uno Platform 7.1 it was the default preferences
/// file, which the AndroidX preference screens and other libraries write to as well.
/// </remarks>
internal sealed class SharedPreferencesStoreProvider : SettingsStoreProvider
{
	private const string RootName = "UnoApplicationData";
	private const string MigratedKey = "LegacySettingsMigrated";

	private readonly object _migrationGate = new();

	private ISettingsStore? _index;

	internal override ISettingsStore OpenRoot()
	{
		var context = ApplicationData.GetAndroidAppContext();
		var preferences = Open(context, RootName);

		// Under a lock, so that a concurrent caller waits rather than reading a store that is half moved.
		lock (_migrationGate)
		{
			MigrateLegacySettings(context, preferences);
		}

		return new SharedPreferencesStore(preferences);
	}

	internal override ISettingsStore OpenIndex() => _index ??= OpenContainer("Index");

	internal override ISettingsStore OpenContainer(string id)
		=> new SharedPreferencesStore(Open(ApplicationData.GetAndroidAppContext(), GetName(id)));

	internal override void DeleteContainer(string id)
	{
		var context = ApplicationData.GetAndroidAppContext();
		var name = GetName(id);

		if (OperatingSystem.IsAndroidVersionAtLeast(24))
		{
			context.DeleteSharedPreferences(name);
		}
		else
		{
			new SharedPreferencesStore(Open(context, name)).Clear();
		}
	}

	private static string GetName(string id) => RootName + "." + id;

	// The values of ISharedPreferences.All are marshaled by their Java type.
	private static string? AsString(object? value) => value switch
	{
		string text => text,
		Java.Lang.String text => text.ToString(),
		_ => null,
	};

	private static ISharedPreferences Open(Context context, string name)
		=> context.GetSharedPreferences(name, FileCreationMode.Private)
			?? throw new InvalidOperationException($"The shared preferences '{name}' could not be opened.");

	/// <summary>
	/// Moves the settings written by Uno Platform 7.1 and earlier out of the default preferences file.
	/// </summary>
	private void MigrateLegacySettings(Context context, ISharedPreferences preferences)
	{
		var index = OpenIndex();

		if (index.ContainsKey(MigratedKey))
		{
			return;
		}

		try
		{
			var legacyPreferences = Open(context, context.PackageName + "_preferences");

			LegacySettingsMigration.Migrate(
				new SharedPreferencesMigrationStore(legacyPreferences),
				new SharedPreferencesMigrationStore(preferences));

			// Set even when removing the moved values from the default preferences could not be saved: moving
			// them again later would bring back a setting the application has removed since.
			index.Set(MigratedKey, "1");
		}
		catch (Exception e) when (e is IOException or Java.Lang.Exception)
		{
			// Nothing was removed from the default preferences, and the next launch tries again.
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error("The application settings stored by a previous version of Uno Platform could not be migrated.", e);
			}
		}
	}

	private sealed class SharedPreferencesStore : ISettingsStore
	{
		private readonly ISharedPreferences _preferences;

		internal SharedPreferencesStore(ISharedPreferences preferences)
		{
			_preferences = preferences;
		}

		public int Count => _preferences.All?.Count ?? 0;

		public bool ContainsKey(string key) => _preferences.Contains(key);

		public bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
		{
			try
			{
				value = _preferences.GetString(key, null);
			}
			catch (Java.Lang.ClassCastException)
			{
				// Written by native code as something else than a string, so not one of our values.
				value = null;
			}

			return value is not null;
		}

		public IReadOnlyCollection<string> GetKeys()
			=> _preferences.All is { } all ? new List<string>(all.Keys) : [];

		public IReadOnlyCollection<KeyValuePair<string, string>> GetEntries()
		{
			List<KeyValuePair<string, string>> entries = new();

			if (_preferences.All is { } all)
			{
				foreach (var pair in all)
				{
					if (AsString(pair.Value) is { } value)
					{
						entries.Add(new(pair.Key, value));
					}
				}
			}

			return entries;
		}

		public void Set(string key, string value)
			=> Commit(Edit().PutString(key, value));

		public string GetOrAdd(string key, string value)
		{
			// Only this process writes to the preferences.
			lock (_preferences)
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
			if (!_preferences.Contains(key))
			{
				return false;
			}

			Commit(Edit().Remove(key));
			return true;
		}

		public void Remove(IReadOnlyCollection<string> keys)
		{
			if (keys.Count == 0)
			{
				return;
			}

			var editor = Edit();

			foreach (var key in keys)
			{
				editor.Remove(key);
			}

			Commit(editor);
		}

		public void Clear() => Commit(Edit().Clear());

		private ISharedPreferencesEditor Edit()
			=> _preferences.Edit() ?? throw new InvalidOperationException("The shared preferences could not be edited.");

		// Commit rather than Apply: the change is on disk when the call returns, so it survives the process
		// being killed right after. A failed write leaves the change in memory only, until the next one succeeds.
		private void Commit(ISharedPreferencesEditor? editor)
		{
			if (editor?.Commit() != true && this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error("The application settings could not be saved. The change is lost if the application stops before a later change is saved.");
			}
		}
	}

	private sealed class SharedPreferencesMigrationStore : ISettingsMigrationStore
	{
		private readonly ISharedPreferences _preferences;

		private ISharedPreferencesEditor? _editor;

		internal SharedPreferencesMigrationStore(ISharedPreferences preferences)
		{
			_preferences = preferences;
		}

		public IEnumerable<KeyValuePair<string, object>> Entries
		{
			get
			{
				if (_preferences.All is { } all)
				{
					foreach (var pair in all)
					{
						// Uno Platform only ever wrote strings. Anything else belongs to native code.
						if (AsString(pair.Value) is { } value)
						{
							yield return new(pair.Key, value);
						}
					}
				}
			}
		}

		private ISharedPreferencesEditor Editor
			=> _editor ??= _preferences.Edit() ?? throw new InvalidOperationException("The shared preferences could not be edited.");

		public bool ContainsKey(string key) => _preferences.Contains(key);

		public void SetValue(string key, object value) => Editor.PutString(key, (string)value);

		public void Remove(string key) => Editor.Remove(key);

		public bool Synchronize()
		{
			var saved = _editor?.Commit() ?? true;
			_editor = null;
			return saved;
		}
	}
}
