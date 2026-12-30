#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Uno.Foundation.Logging;
using Windows.ApplicationModel;
using Windows.Foundation;

namespace Windows.System;

/// <summary>
/// Represents a user.
/// </summary>
public partial class User
{
	private const string NonRoamableIdSalt = "Uno.Windows.System.User.NonRoamableId";

	// Uno has a single user: the one running the process.
	internal static User Current { get; } = new(ComputeNonRoamableId(), UserType.LocalUser, UserAuthenticationStatus.LocallyAuthenticated);

	/// <summary>
	/// Finds all users asynchronously.
	/// </summary>
	/// <remarks>
	/// This method returns users who are currently signed in to the same session as the calling application. It does not enumerate all accounts stored on the device.
	/// <para>
	/// Uno approximation: only the user running the process is returned.
	/// </para>
	/// </remarks>
	public static IAsyncOperation<IReadOnlyList<User>> FindAllAsync()
		=> Task.FromResult<IReadOnlyList<User>>(new[] { Current }).AsAsyncOperation();

	/// <summary>
	/// Finds all users of a given type asynchronously.
	/// </summary>
	/// <remarks>
	/// This method returns users who are currently signed in to the same session as the calling application. It does not enumerate all accounts stored on the device.
	/// <para>
	/// Uno approximation: only the running user exists, so the result is empty unless <paramref name="type"/> is <see cref="UserType.LocalUser"/>.
	/// </para>
	/// </remarks>
	public static IAsyncOperation<IReadOnlyList<User>> FindAllAsync(UserType type)
		=> FindAllAsync(type, UserAuthenticationStatus.LocallyAuthenticated);

	/// <summary>
	/// Finds all users of a given type and authentication status asynchronously.
	/// </summary>
	/// <remarks>
	/// This overload is deprecated. Use FindAllAsync or GetDefault instead.
	/// <para>
	/// Uno approximation: only the running user exists, so the result is empty unless <paramref name="type"/> is <see cref="UserType.LocalUser"/>
	/// and <paramref name="status"/> is <see cref="UserAuthenticationStatus.LocallyAuthenticated"/>.
	/// </para>
	/// </remarks>
	public static IAsyncOperation<IReadOnlyList<User>> FindAllAsync(UserType type, UserAuthenticationStatus status)
	{
		var matches = type == UserType.LocalUser && status == UserAuthenticationStatus.LocallyAuthenticated;
		return Task.FromResult<IReadOnlyList<User>>(matches ? new[] { Current } : Array.Empty<User>()).AsAsyncOperation();
	}

	/// <summary>
	/// Gets a user with a given Id.
	/// </summary>
	/// <remarks>
	/// If no user with the given nonRoamableId is found, this method returns null. Always check the return value before using it.
	/// <para>
	/// Uno approximation: returns <c>null</c> unless the identifier belongs to the running user.
	/// </para>
	/// </remarks>
	public static User? GetFromId(string nonRoamableId)
		=> nonRoamableId == Current.NonRoamableId ? Current : null;

	private static string ComputeNonRoamableId()
	{
		// This runs in a static initializer reached at launch: it must never throw.
		try
		{
			var userName = SafeGet("user name", () => Environment.UserName);

			// The entry assembly is known at any time and is not localized, unlike the package display name.
			var appName = SafeGet("entry assembly name", () => Assembly.GetEntryAssembly()?.GetName().Name);
			if (appName.Length == 0)
			{
				appName = SafeGet("package name", () => Package.Current.Id.Name);
			}

			var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{NonRoamableIdSalt}|{userName}|{appName}"));

			return BitConverter.ToUInt64(hash, 0).ToString(CultureInfo.InvariantCulture);
		}
		catch (Exception ex)
		{
			LogFailure(ex, "NonRoamableId");
			return "0";
		}

		// Each read can fail or be empty on sandboxed hosts.
		static string SafeGet(string what, Func<string?> getter)
		{
			try
			{
				return getter() ?? "";
			}
			catch (Exception ex)
			{
				LogFailure(ex, what);
				return "";
			}
		}

		// A failed read makes the id less unique: say so, with the exception type only (it could name the user).
		static void LogFailure(Exception ex, string what)
		{
			if (typeof(User).Log().IsEnabled(LogLevel.Debug))
			{
				typeof(User).Log().Debug($"Unable to compute {what} from the environment ({ex.GetType().Name}), falling back to a less specific value.");
			}
		}
	}
}

public partial class User
{
	internal User(string nonRoamableId, UserType type, UserAuthenticationStatus authenticationStatus)
	{
		NonRoamableId = nonRoamableId;
		Type = type;
		AuthenticationStatus = authenticationStatus;
	}

	/// <summary>
	/// Gets the user's non-roamable id.
	/// </summary>
	/// <remarks>
	/// The NonRoamableId for a user object is a string that is unique to the device, app, and user. It can't roam to other devices or other apps.
	/// <para>
	/// Uno approximation: a numeric, salted hash of the OS user name and the application name.
	/// It is a stable label for this app on this device, not a credential. It is only per-user where the OS reports a user name (not on Android and iOS).
	/// </para>
	/// </remarks>
	public string NonRoamableId { get; private init; }

	/// <summary>
	/// Gets the user type.
	/// </summary>
	/// <remarks>
	/// Uno approximation: always <see cref="UserType.LocalUser"/>.
	/// </remarks>
	public UserType Type { get; private init; }

	/// <summary>
	/// Gets the authentication status of the user.
	/// </summary>
	/// <remarks>
	/// Uno approximation: always <see cref="UserAuthenticationStatus.LocallyAuthenticated"/>.
	/// </remarks>
	public UserAuthenticationStatus AuthenticationStatus { get; private init; }
}
