#nullable enable

using System;
using System.IO;
using System.Reflection;
using Uno.UI.Runtime.Uwp;

namespace SamplesApp.Uwp;

/// <summary>
/// Takes the launch arguments from a file when the activation has none: Device Portal can't pass arguments to
/// a console app, so deploy-xbox.ps1 -LaunchArgs uploads them to LocalState instead (e.g. "sample=Buttons/Button_Events").
/// </summary>
public class LaunchArgumentsOverride : DispatchProxy
{
	private IUwpCoreWindowAdapter _inner = null!;
	private string _arguments = "";

	public static IUwpCoreWindowAdapter Apply(IUwpCoreWindowAdapter adapter, string path)
	{
		if (adapter.LaunchArguments.Length > 0 || !File.Exists(path))
		{
			return adapter;
		}

		var proxy = Create<IUwpCoreWindowAdapter, LaunchArgumentsOverride>();
		var self = (LaunchArgumentsOverride)(object)proxy;
		self._inner = adapter;
		self._arguments = File.ReadAllText(path).Trim();
		return proxy;
	}

	protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
	{
		if (targetMethod!.Name == "get_" + nameof(IUwpCoreWindowAdapter.LaunchArguments))
		{
			return _arguments;
		}

		try
		{
			return targetMethod.Invoke(_inner, args);
		}
		catch (TargetInvocationException e) when (e.InnerException is not null)
		{
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerException);
			throw;
		}
	}
}
