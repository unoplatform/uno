#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Uno.WinAppSDKSyncGenerator
{
	/// <summary>
	/// The targets an app built with Uno Platform can ship to.
	/// </summary>
	[Flags]
	public enum UnoTargets
	{
		None = 0,
		Android = 1,
		iOS = 2,
		tvOS = 4,
		WebAssembly = 8,
		Desktop = 16,
		All = Android | iOS | tvOS | WebAssembly | Desktop,
	}

	/// <summary>
	/// Maps the compilations the generator loads to the targets they stand for. The UI layer (Uno.UI and the
	/// libraries built on it) has a single Skia build that every target runs; the WinRT layer (Uno.WinRT,
	/// Uno.Foundation, Uno.UI.Dispatching) has one build per flavor. The <c>[NotImplemented]</c> tokens follow
	/// <c>UnoNotImplementedAnalyzer</c>.
	/// </summary>
	public static class UnoTargetsMapping
	{
		/// <summary>
		/// The targets on which a symbol is implemented.
		/// </summary>
		/// <param name="definitions">
		/// Each build flavor whose compilation defines the symbol in hand-written code, with the arguments of the
		/// symbol's <c>[NotImplemented]</c> attribute there: <c>null</c> without the attribute, empty when it has no
		/// arguments (not implemented anywhere).
		/// </param>
		/// <param name="isPerFlavorLibrary">Whether the symbol lives in a library built once per flavor (the WinRT layer).</param>
		public static UnoTargets GetImplementedTargets(IEnumerable<(ImplementedFor flavor, string[]? notImplementedTokens)> definitions, bool isPerFlavorLibrary)
		{
			var targets = UnoTargets.None;
			foreach (var (flavor, tokens) in definitions)
			{
				if (isPerFlavorLibrary)
				{
					if (FlavorTargets.FirstOrDefault(ft => ft.flavor == flavor) is { target: not UnoTargets.None } match
						&& !IsNotImplementedInFlavor(flavor, tokens))
					{
						targets |= match.target;
					}
				}
				else if (flavor == ImplementedFor.Skia)
				{
					// The single Skia build is the UI layer on every target; the per-flavor compilations don't contain it.
					targets |= UnoTargets.All & ~GetNotImplementedTargetsInSingleBuild(tokens);
				}
			}

			return targets;
		}

		/// <summary>
		/// The build flavors that stand for a target, with the target they stand for. The Reference flavor is the
		/// compile-time surface of platform-less libraries, which never runs, so it stands for none.
		/// </summary>
		private static readonly (ImplementedFor flavor, UnoTargets target)[] FlavorTargets =
		{
			(ImplementedFor.Android, UnoTargets.Android),
			(ImplementedFor.iOS, UnoTargets.iOS),
			(ImplementedFor.tvOS, UnoTargets.tvOS),
			(ImplementedFor.WASM, UnoTargets.WebAssembly),
			(ImplementedFor.Skia, UnoTargets.Desktop),
		};

		private static bool IsNotImplementedInFlavor(ImplementedFor flavor, string[]? tokens)
		{
			if (tokens is null)
			{
				return false;
			}

			if (tokens.Length == 0)
			{
				return true;
			}

			return flavor switch
			{
				ImplementedFor.Android => tokens.Contains("__ANDROID__"),
				ImplementedFor.iOS => tokens.Contains("__IOS__") || tokens.Contains("__APPLE_UIKIT__"),
				ImplementedFor.tvOS => tokens.Contains("__TVOS__") || tokens.Contains("__APPLE_UIKIT__"),
				ImplementedFor.WASM => tokens.Contains("__WASM__"),
				ImplementedFor.Skia => tokens.Contains("__SKIA__"),
				_ => false,
			};
		}

		/// <summary>
		/// In the single Skia build, <c>__SKIA__</c> means every target. Other tokens are the consuming app's own
		/// conditional compilation symbols; tokens no app target defines (<c>IS_UNIT_TESTS</c>,
		/// <c>__NETSTD_REFERENCE__</c>) exclude nothing.
		/// </summary>
		private static UnoTargets GetNotImplementedTargetsInSingleBuild(string[]? tokens)
		{
			if (tokens is null)
			{
				return UnoTargets.None;
			}

			if (tokens.Length == 0)
			{
				return UnoTargets.All;
			}

			var targets = UnoTargets.None;
			foreach (var token in tokens)
			{
				targets |= token switch
				{
					"__SKIA__" => UnoTargets.All,
					"__ANDROID__" => UnoTargets.Android,
					"__IOS__" => UnoTargets.iOS,
					"__TVOS__" => UnoTargets.tvOS,
					"__APPLE_UIKIT__" => UnoTargets.iOS | UnoTargets.tvOS,
					"__WASM__" => UnoTargets.WebAssembly,
					"__DESKTOP__" => UnoTargets.Desktop,
					_ => UnoTargets.None,
				};
			}

			return targets;
		}

		/// <summary>
		/// The targets, named as the documentation names them.
		/// </summary>
		public static string ToDisplayString(UnoTargets targets)
		{
			if (targets == UnoTargets.All)
			{
				return "all targets";
			}

			if (targets == UnoTargets.None)
			{
				return "no target";
			}

			var names = new List<string>();
			if (targets.HasFlag(UnoTargets.Android))
			{
				names.Add("Android");
			}
			if (targets.HasFlag(UnoTargets.iOS))
			{
				names.Add("iOS");
			}
			if (targets.HasFlag(UnoTargets.tvOS))
			{
				names.Add("tvOS");
			}
			if (targets.HasFlag(UnoTargets.WebAssembly))
			{
				names.Add("WebAssembly");
			}
			if (targets.HasFlag(UnoTargets.Desktop))
			{
				names.Add("Desktop");
			}

			return string.Join(", ", names);
		}
	}
}
