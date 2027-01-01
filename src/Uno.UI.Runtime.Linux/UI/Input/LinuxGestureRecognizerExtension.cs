using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Tmds.DBus.Protocol;
using Uno.Foundation.Logging;
using Uno.UI.Runtime.Linux.DBus;

namespace Uno.UI.Runtime.Linux;

// Reads the double-click time of the desktop environment via the freedesktop Settings portal.
internal sealed class LinuxGestureRecognizerExtension : IGestureRecognizerExtension
{
	private const string Service = "org.freedesktop.portal.Desktop";
	private const string ObjectPath = "/org/freedesktop/portal/desktop";

	// Both GNOME and KDE default to 400 ms.
	private const int DefaultDoubleClickMilliseconds = 400;

	// KDE goes first, because a KDE session can also expose the GNOME setting with its default value.
	private static readonly (string Namespace, string Key)[] _settingKeys =
	[
		("org.kde.kdeglobals.KDE", "DoubleClickInterval"),
		("org.gnome.desktop.peripherals.mouse", "double-click"),
	];

	// Kept for the lifetime of the app once the setting watch is established.
	private DBusConnection? _connection;
	private volatile int _doubleClickMilliseconds = DefaultDoubleClickMilliseconds;

	public static LinuxGestureRecognizerExtension Instance { get; } = new();

	private LinuxGestureRecognizerExtension()
	{
		_ = Initialize();
	}

	public ulong? MultiTapMaxDelayMicroseconds => (ulong)_doubleClickMilliseconds * 1000UL;

	private async Task Initialize()
	{
		DBusConnection? connection = null;
		try
		{
			if (DBusAddress.Session is not { } sessionBusAddress)
			{
				return;
			}

			connection = new DBusConnection(sessionBusAddress);
			await connection.ConnectAsync().ConfigureAwait(false);

			var settings = new DBusService(connection, Service).CreateSettings(ObjectPath);

			// ReadOne is a version 2 addition.
			if (await settings.GetVersionAsync().ConfigureAwait(false) < 2)
			{
				connection.Dispose();
				return;
			}

			// Watch before the initial read, so that a change racing the read isn't missed.
			await settings.WatchSettingChangedAsync((exception, change) =>
			{
				if (exception is null && Array.IndexOf(_settingKeys, (change.Namespace, change.Key)) >= 0)
				{
					_ = Update(settings);
				}
			}).ConfigureAwait(false);

			_connection = connection;

			await Update(settings).ConfigureAwait(false);
		}
		catch (Exception e)
		{
			if (_connection is null)
			{
				connection?.Dispose();
			}

			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn("Unable to read the double-click time from the desktop portal, the default will be used.", e);
			}
		}
	}

	private async Task Update(Settings settings)
	{
		foreach (var (@namespace, key) in _settingKeys)
		{
			try
			{
				var value = await settings.ReadOneAsync(@namespace, key).ConfigureAwait(false);
				if (ToMilliseconds(value) is { } milliseconds)
				{
					_doubleClickMilliseconds = milliseconds;
					return;
				}
			}
			catch (Exception e)
			{
				// Each desktop environment only provides its own setting.
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"Unable to read {@namespace} {key} from the desktop portal: {e.Message}");
				}
			}
		}

		_doubleClickMilliseconds = DefaultDoubleClickMilliseconds;
	}

	// GNOME stores an integer, while KDE returns the raw text of its configuration file.
	private static int? ToMilliseconds(VariantValue value)
	{
		var milliseconds = value.Type switch
		{
			VariantValueType.Int32 => value.GetInt32(),
			VariantValueType.String when int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
			_ => 0,
		};

		return milliseconds > 0 ? milliseconds : null;
	}
}
