#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Foundation;

namespace Windows.System;

public partial class User
{
	private const string NonRoamableIdSalt = "Uno.Windows.System.User.NonRoamableId";

	// Uno has a single user: the one running the process.
	internal static User Current { get; } = new(ComputeNonRoamableId(), UserType.LocalUser, UserAuthenticationStatus.LocallyAuthenticated);

	public static IAsyncOperation<IReadOnlyList<User>> FindAllAsync()
		=> Task.FromResult<IReadOnlyList<User>>(new[] { Current }).AsAsyncOperation();

	public static IAsyncOperation<IReadOnlyList<User>> FindAllAsync(UserType type)
		=> FindAllAsync(type, UserAuthenticationStatus.LocallyAuthenticated);

	public static IAsyncOperation<IReadOnlyList<User>> FindAllAsync(UserType type, UserAuthenticationStatus status)
	{
		var matches = type == UserType.LocalUser && status == UserAuthenticationStatus.LocallyAuthenticated;
		return Task.FromResult<IReadOnlyList<User>>(matches ? new[] { Current } : Array.Empty<User>()).AsAsyncOperation();
	}

	public static User? GetFromId(string nonRoamableId)
		=> nonRoamableId == Current.NonRoamableId ? Current : null;

	private static string ComputeNonRoamableId()
	{
		var userName = SafeGet(() => Environment.UserName);
		var displayName = SafeGet(() => Package.Current.DisplayName);

		var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{NonRoamableIdSalt}|{userName}|{displayName}"));

		return BitConverter.ToUInt64(hash, 0).ToString(CultureInfo.InvariantCulture);

		// Both reads can fail or be empty on sandboxed hosts; the id must never throw at startup.
		static string SafeGet(Func<string?> getter)
		{
			try
			{
				return getter() ?? "";
			}
			catch (Exception)
			{
				return "";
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
	/// Gets an opaque, numeric, device-local identifier for the current user.
	/// </summary>
	/// <remarks>
	/// Uno approximation: a salted hash of the OS user name and the package display name.
	/// It is a stable per-user label for this app on this device, not a credential.
	/// </remarks>
	public string NonRoamableId { get; private init; }

	public UserType Type { get; private init; }

	public UserAuthenticationStatus AuthenticationStatus { get; private init; }
}
