#nullable enable

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Uno.Foundation.Logging;

namespace Windows.Foundation.Metadata;

/// <summary>
/// Enables you to detect whether a specified member, type, or API contract is present
/// so that you can safely make API calls across a variety of devices.
/// </summary>
public static partial class ApiInformation
{
	const DynamicallyAccessedMemberTypes PublicMembers = DynamicallyAccessedMemberTypes.PublicEvents |
		DynamicallyAccessedMemberTypes.PublicFields |
		DynamicallyAccessedMemberTypes.PublicMethods |
		DynamicallyAccessedMemberTypes.PublicProperties;

	private static HashSet<string> _notImplementedOnce = new HashSet<string>();
	private static readonly object _gate = new object();
	private static Dictionary<string, bool> _isTypePresent = new Dictionary<string, bool>();

	private readonly static Dictionary<string, Type> _typeCache = new Dictionary<string, Type>();
	private readonly static List<Assembly> _assemblies = new List<Assembly>(3 /* All three uno assemblies */) {
		typeof(ApiInformation).Assembly
	};

	/// <summary>
	/// Registers an assembly as part of the Is*Present methods
	/// </summary>
	/// <param name="assembly"></param>
	internal static void RegisterAssembly(Assembly assembly)
	{
		lock (_assemblies)
		{
			if (!_assemblies.Contains(assembly))
			{
				_assemblies.Add(assembly);
			}
		}
	}

	/// <summary>
	/// Removes assemblies and cached types from non-default ALCs.
	/// Called during ALC teardown.
	/// </summary>
	internal static void ClearCachesForNonDefaultAlc()
	{
		lock (_assemblies)
		{
			_assemblies.RemoveAll(a =>
			{
				var alc = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(a);
				return alc is not null && alc != System.Runtime.Loader.AssemblyLoadContext.Default;
			});
		}

		// Clear type caches that may reference ALC types.
		lock (_gate)
		{
			var keysToRemove = new List<string>();
			foreach (var kvp in _typeCache)
			{
				var alc = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(kvp.Value.Assembly);
				if (alc is not null && alc != System.Runtime.Loader.AssemblyLoadContext.Default)
				{
					keysToRemove.Add(kvp.Key);
				}
			}

			foreach (var key in keysToRemove)
			{
				_typeCache.Remove(key);
				_isTypePresent.Remove(key);
			}
		}
	}

	private static bool HasNotImplementedAttribute(MemberInfo? member)
		=> (member?.GetCustomAttributes(typeof(Uno.NotImplementedAttribute), false)?.Length ?? 0) > 0;

	// A member of a type marked [NotImplemented] is not present either, even when
	// the member itself carries no mark.
	private static bool IsImplementedByUno(MemberInfo? member)
		=> member is not null
			&& !HasNotImplementedAttribute(member)
			&& !HasNotImplementedAttribute(member.DeclaringType);

	private static bool IsImplementedByUno(Type? type, MemberInfo? member)
		=> IsImplementedByUno(type) && IsImplementedByUno(member);

	public static bool IsTypePresent(
		[DynamicallyAccessedMembers(PublicMembers)]
		string typeName)
	{
		lock (_gate)
		{
			if (!_isTypePresent.TryGetValue(typeName, out var result))
			{
				_isTypePresent[typeName] = result = IsImplementedByUno(GetValidType(typeName));
			}

			return result;
		}
	}

	[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "GetMethod may return null, normal flow of operation")]
	internal static bool IsMethodPresent(Type type, string methodName)
		=> IsImplementedByUno(type, type?.GetMethod(methodName));

	[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "GetField may return null, normal flow of operation")]
	public static bool IsMethodPresent(
			[DynamicallyAccessedMembers(PublicMembers)]
			string typeName,
			string methodName)
	{
		var type = GetValidType(typeName);
		return IsImplementedByUno(type, type?.GetMethod(methodName));
	}

	public static bool IsMethodPresent(
			[DynamicallyAccessedMembers(PublicMembers)]
			string typeName,
			string methodName,
			uint inputParameterCount)
	{
		var type = GetValidType(typeName);
		return IsImplementedByUno(
			type,
			type?.GetMethods()
				?.FirstOrDefault(m => m.Name == methodName && m.GetParameters().Length == inputParameterCount));
	}

	internal static bool IsEventPresent(
			[DynamicallyAccessedMembers(PublicMembers)]
			Type type,
			string methodName)
		=> IsImplementedByUno(type, type?.GetEvent(methodName));

	public static bool IsEventPresent(
			[DynamicallyAccessedMembers(PublicMembers)]
			string typeName,
			string eventName)
	{
		var type = GetValidType(typeName);
		return IsImplementedByUno(type, type?.GetEvent(eventName));
	}

	[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "GetField may return null, normal flow of operation")]
	internal static bool IsPropertyPresent(Type type, string methodName)
		=> IsImplementedByUno(type, type?.GetProperty(methodName));

	[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "GetProperty may return null, normal flow of operation")]
	public static bool IsPropertyPresent(
			[DynamicallyAccessedMembers(PublicMembers)]
			string typeName,
			string propertyName)
	{
		var type = GetValidType(typeName);
		return IsImplementedByUno(type, type?.GetProperty(propertyName));
	}

	public static bool IsReadOnlyPropertyPresent(
			[DynamicallyAccessedMembers(PublicMembers)]
			string typeName,
			string propertyName)
	{
		var type = GetValidType(typeName);
		var property = type?.GetProperty(propertyName);

		if (IsImplementedByUno(type, property))
		{
			return property?.GetMethod != null && property.SetMethod == null;
		}

		return false;
	}

	public static bool IsWriteablePropertyPresent(
			[DynamicallyAccessedMembers(PublicMembers)]
			string typeName,
			string propertyName)
	{
		var type = GetValidType(typeName);
		var property = type?.GetProperty(propertyName);

		if (IsImplementedByUno(type, property))
		{
			return property?.GetMethod != null && property.SetMethod != null;
		}

		return false;
	}

	[UnconditionalSuppressMessage("Trimming", "IL2057", Justification = "GetField may return null, normal flow of operation")]
	[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "GetField may return null, normal flow of operation")]
	public static bool IsEnumNamedValuePresent(
		[DynamicallyAccessedMembers(PublicMembers)] string enumTypeName,
		string valueName)
	{
		var type = GetValidType(enumTypeName);
		return IsImplementedByUno(type, type?.GetField(valueName));
	}

	/// <summary>
	/// Determines if runtime use of not implemented members raises an exception, or logs an error message.
	/// </summary>
	public static bool IsFailWhenNotImplemented { get; set; }

	/// <summary>
	/// Determines if runtime use of not implemented members is logged only once, or at each use.
	/// </summary>
	public static bool AlwaysLogNotImplementedMessages { get; set; }

	/// <summary>
	/// The message log level used when a not implemented member is used at runtime, if <see cref="IsFailWhenNotImplemented"/> is false.
	/// </summary>
	public static LogLevel NotImplementedLogLevel { get; set; } = LogLevel.Debug;

	[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Types may be removed or not present as part of the normal operations of that method")]
	[return: DynamicallyAccessedMembers(PublicMembers)]
	private static Type? GetValidType(
		[DynamicallyAccessedMembers(PublicMembers)]
		string typeName)
	{
		lock (_assemblies)
		{
			var type = CacheGetType(typeName);
			if (type != null)
			{
				return type;
			}

			type = TypeGetType(typeName);
			if (type != null)
			{
				_typeCache[typeName] = type;
				return type;
			}

			var parts = typeName.Split(',');
			if (parts.Length == 2)
			{
				var fullyQualifierName = parts[0].Trim();
				var assemblyName = parts[1].Trim();
				var assembly = _assemblies.FirstOrDefault(a => a.FullName?.Split(',')[0] == assemblyName);

				type = AssemblyGetType(assembly, fullyQualifierName);

				if (type != null)
				{
					_typeCache[typeName] = type;

					return type;
				}
			}
			else
			{
				foreach (var assembly in _assemblies)
				{
					type = AssemblyGetType(assembly, typeName);

					if (type != null)
					{
						_typeCache[typeName] = type;

						return type;
					}
				}
			}

			return null;

			[UnconditionalSuppressMessage("Trimming", "IL2068", Justification = "`Uno.UI.SourceGenerators/BindableTypeProviders` et al should ensure required members are preserved.")]
			[return: DynamicallyAccessedMembers(PublicMembers)]
			static Type? CacheGetType(
				[DynamicallyAccessedMembers(PublicMembers)]
				string typeName)
			{
				if (_typeCache.TryGetValue(typeName, out var type))
				{
					return type;
				}
				return null;
			}

			[return: DynamicallyAccessedMembers(PublicMembers)]
			static Type? TypeGetType(
				[DynamicallyAccessedMembers(PublicMembers)]
				string typeName)
			{
				return Type.GetType(typeName, throwOnError: false);
			}

			[UnconditionalSuppressMessage("Trimming", "IL2073", Justification = "`Uno.UI.SourceGenerators/BindableTypeProviders` et al should ensure required members are preserved.")]
			[return: DynamicallyAccessedMembers(PublicMembers)]
			static Type? AssemblyGetType(Assembly? assembly, string type)
			{
				return assembly?.GetType(type);
			}
		}
	}

	private static string BuildNotImplementedMessage(string type, string memberName)
		=> $"The member {memberName} is not implemented. For more information, visit https://aka.platform.uno/notimplemented#m={Uri.EscapeDataString(type + "." + memberName)}";

	internal static NotImplementedException CreateNotImplementedException(string type, string memberName)
		=> new NotImplementedException(BuildNotImplementedMessage(type, memberName));

	internal static void TryRaiseNotImplemented(string type, string memberName, LogLevel errorLogLevelOverride = LogLevel.Error)
	{
		var message = BuildNotImplementedMessage(type, memberName);

		if (IsFailWhenNotImplemented)
		{
			throw new NotImplementedException(message);
		}
		else
		{
			lock (_notImplementedOnce)
			{
				// Keyed by type + member since generated stubs pass member names without a containing-type prefix,
				// which would otherwise collapse same-named members of different types into a single log entry.
				var key = type + "." + memberName;
				if (!_notImplementedOnce.Contains(key) || AlwaysLogNotImplementedMessages)
				{
					_notImplementedOnce.Add(key);

					var logLevel = NotImplementedLogLevel == LogLevel.Error ? errorLogLevelOverride : NotImplementedLogLevel;

					LogExtensionPoint.Factory.CreateLogger(type).Log(logLevel, message);
				}
			}
		}
	}
}
