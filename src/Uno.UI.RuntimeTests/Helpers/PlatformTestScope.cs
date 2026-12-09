#nullable enable

using System;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.RuntimeTests;

/// <summary>
/// Picks the runtime tests a pull request runs on targets other than Win32.
/// </summary>
/// <remarks>
/// The UI layer is one managed build shared by every Uno target, and pull requests run every test on Win32, so
/// a shared-layer test passing there covers the other targets. Those still run the tests that reach platform
/// code: tests outside the shared areas, tests Win32 never runs, and tests marked <see cref="PlatformSensitiveAttribute"/>.
/// CI builds of master run everything everywhere.
/// </remarks>
public static partial class PlatformTestScope
{
	/// <summary>
	/// The runtime-test filter entry that turns the scope on, set by the CI scripts on pull requests.
	/// </summary>
	public const string FilterToken = "scope:platform";

	// Namespaces testing the shared UI layer. Rendering (Composition, Media, Shapes) stays out: each host has its
	// own graphics backend.
	[GeneratedRegex(
		@"^(Uno\.UI\.RuntimeTests\.(Tests\.)?(Windows_UI_Xaml(?!_Media|_Shapes)\w*|Microsoft_UI_Xaml\w*|Uno_UI_Xaml\w*|MUX|TemplatedParent|DirectUI|IntegrationTests)"
		+ @"|Microsoft\.UI\.Xaml\.Tests|Microsoft\.UI\.Tests\.Controls|Windows\.UI\.Tests\.Enterprise|Windows\.UI\.Xaml\.Tests|Uno\.UI\.Tests\.(Windows_UI_(Xaml|XAML)\w*|GridTests|BorderTests|ItemsControlTests)|MUXControlsTestApp)(\.|$)",
		RegexOptions.CultureInvariant)]
	private static partial Regex SharedNamespaces();

	public static bool IsSharedNamespace(string? @namespace)
		=> @namespace is not null && SharedNamespaces().IsMatch(@namespace);

	/// <summary>
	/// Whether a pull request runs <paramref name="method"/> of <paramref name="testClass"/> on a target other than Win32.
	/// </summary>
	public static bool RunsOnPlatformTargets(Type testClass, MethodInfo method)
		=> !IsSharedNamespace(testClass.Namespace)
			|| method.IsDefined(typeof(PlatformSensitiveAttribute), inherit: true)
			|| testClass.IsDefined(typeof(PlatformSensitiveAttribute), inherit: true)
			|| !RunsOnWin32(method)
			|| !RunsOnWin32(testClass);

	private static bool RunsOnWin32(MemberInfo member)
		=> member.GetCustomAttribute<PlatformConditionAttribute>(inherit: true) is not { } condition
			|| (condition.Mode == ConditionMode.Include) == condition.Platforms.HasFlag(RuntimeTestPlatforms.SkiaWin32);
}
