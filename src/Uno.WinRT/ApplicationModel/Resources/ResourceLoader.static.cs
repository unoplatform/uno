#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using Uno;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.UI;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.Foundation.Metadata;
using Windows.Globalization;

namespace Windows.ApplicationModel.Resources;

partial class ResourceLoader
{
	#region public static string DefaultLanguage
	/// <summary>
	/// Provides the default culture if CurrentUICulture cannot provide it.
	/// </summary>
	public static string? DefaultLanguage
	{
		get => _defaultLanguage;
		set
		{
			_defaultLanguage = value;

#if __WASM__
			// In invariant globalization mode the runtime cannot create a named culture.
			if (!ApplicationLanguages.InvariantCulture &&
				CultureInfo.CurrentUICulture.IetfLanguageTag.Length == 0 &&  // is not invariant-culture
				!string.IsNullOrEmpty(value))
			{
				CultureInfo.CurrentCulture = new CultureInfo(value);
				CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture;
			}
#endif

			EnsureLoadersCultures();
		}
	}

	private static string? _defaultLanguage;
	#endregion

	private const string DefaultResourceLoaderName = "Resources";
	private static readonly Logger _log = typeof(ResourceLoader).Log();

	private static readonly List<Assembly> _lookupAssemblies = new();
	private static readonly HashSet<(Assembly Assembly, string ResourceName)> _parsedResources = new();
	private static readonly Dictionary<string, ResourceLoader> _loaders = new(StringComparer.OrdinalIgnoreCase); // _loaders[RES_PACK ?? "Resources"]._resources[CULTURE][RES_KEY]
	private static LoaderContext? _loaderContext;

	private static string[] EnsureLoadersCultures()
	{
		if (HasContextChangedSignificantly(out var context))
		{
			ReloadResources(context);
		}

		return context.LanguagePreferences;
	}

	public static void AddLookupAssembly(Assembly assembly)
	{
		_lookupAssemblies.Add(assembly);

		// Diagnostics only, never drives the rollback: the reload branch re-parses EVERY registered
		// assembly, so a failure there can come from a pre-existing registration's .upri.
		var reloadedEverything = false;

		try
		{
			if (HasContextChangedSignificantly(out var context))
			{
				// The context moved on since the cache was established: parse only this assembly for
				// the new preferences, the first later resolve reloads the rest.
				ProcessAssemblyTransactionally(assembly, context.LanguagePreferences);
			}
			else
			{
				// The cache matches the current context, so rebuilding it as a whole is what merges
				// the new assembly in.
				reloadedEverything = true;
				ReloadResources(context);
			}
		}
		catch (Exception error)
		{
			// A failed registration must not linger: the list is re-enumerated by every later
			// rebuild (culture change, ALC sweep), so a malformed assembly left registered would
			// re-hit the same parse failure forever. Both branches parse into temporaries and apply
			// only on success, so dropping the list entry is the whole rollback.
			var lastIndex = _lookupAssemblies.LastIndexOf(assembly);
			if (lastIndex >= 0)
			{
				_lookupAssemblies.RemoveAt(lastIndex);
			}

			if (_log.IsEnabled(LogLevel.Error))
			{
				_log.LogError($"AddLookupAssembly failed for '{assembly.FullName}' (whole cache reloaded: {reloadedEverything}); registration rolled back, live resources unchanged.", error);
			}

			throw;
		}
	}

	/// <summary>
	/// Parses <paramref name="assembly"/>'s .upri resources and merges them into the live loaders
	/// only once every file parsed successfully.
	/// </summary>
	private static void ProcessAssemblyTransactionally(Assembly assembly, string[] languagePreferences)
	{
		// Seeded with this assembly's already-parsed files so they are skipped exactly as a parse
		// against the live markers would skip them.
		var parse = new TransactionalParse(_parsedResources.Where(marker => marker.Assembly == assembly));

		parse.Parse(assembly, languagePreferences);
		parse.MergeIntoLiveLoaders();
	}

	private static void ProcessAssembly(
		Assembly assembly,
		string[] languagePreferences,
		Func<string, Dictionary<string, Dictionary<string, string>>> resolveLoaderResources,
		HashSet<(Assembly Assembly, string ResourceName)> parsedMarkers)
	{
		var resourceNames = assembly.GetManifestResourceNames();
		foreach (var name in resourceNames)
		{
			if (name.EndsWith(".upri", StringComparison.Ordinal))
			{
				// Surfaced as InvalidDataException so the rebuild guard skips the assembly instead of aborting.
				var resourceStream = assembly.GetManifestResourceStream(name);
				if (resourceStream is not UnmanagedMemoryStream stream)
				{
					resourceStream?.Dispose();
					throw new InvalidDataException($"The resource file {name} could not be read.");
				}

				ProcessResourceFile(
					assembly,
					name,
					stream,
					languagePreferences,
					resolveLoaderResources,
					parsedMarkers);
			}
		}
	}

	private static void ReloadResources(LoaderContext context)
	{
		var preserveParsedResources = WinRTFeatureConfiguration.ResourceLoader.PreserveParsedResources;

		// Preserving keeps what earlier language preferences already contributed, so the live markers
		// are carried over and the newly parsed values are merged on top rather than replacing them.
		var parse = preserveParsedResources ? new TransactionalParse(_parsedResources) : new TransactionalParse();
		foreach (var assembly in _lookupAssemblies)
		{
			parse.Parse(assembly, context.LanguagePreferences);
		}

		if (preserveParsedResources)
		{
			parse.MergeIntoLiveLoaders();
		}
		else
		{
			parse.ReplaceLiveLoaders();
		}

		_loaderContext = context;
	}

	/// <summary>
	/// Accumulates .upri parse results into TEMPORARY structures so the live loaders are mutated only
	/// once every file has parsed successfully. Every path that mutates the live state
	/// (<see cref="AddLookupAssembly"/>, <see cref="ReloadResources"/> — hence the culture-change
	/// path through <see cref="EnsureLoadersCultures"/> — and
	/// <see cref="RebuildLoaderResourcesFromSurvivors"/>) goes through this, so a malformed .upri
	/// (e.g. a stream truncated in the middle of a key/value pair) throws without leaving a partially
	/// parsed value or marker observable. A caller that must reject ONE contributor without rolling
	/// the others back (<see cref="RebuildLoaderResourcesFromSurvivors"/>) parses each contributor
	/// into its own <see cref="CreateScratch"/> and <see cref="AbsorbScratch"/>es only those that
	/// parsed completely.
	/// </summary>
	private sealed class TransactionalParse
	{
		private readonly Dictionary<string, Dictionary<string, Dictionary<string, string>>> _loaderResources = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<(Assembly Assembly, string ResourceName)> _markers;

		public TransactionalParse()
			: this(Array.Empty<(Assembly Assembly, string ResourceName)>())
		{
		}

		/// <param name="alreadyParsed">
		/// Files to seed the marker set with, so they are skipped exactly as a parse against the live
		/// <see cref="_parsedResources"/> would skip them.
		/// </param>
		public TransactionalParse(IEnumerable<(Assembly Assembly, string ResourceName)> alreadyParsed)
			=> _markers = new HashSet<(Assembly Assembly, string ResourceName)>(alreadyParsed);

		/// <summary>
		/// Parses <paramref name="assembly"/>'s .upri files into the temporaries; throws (leaving the
		/// live state untouched) when one of them is malformed.
		/// </summary>
		public void Parse(Assembly assembly, string[] languagePreferences)
			=> ProcessAssembly(assembly, languagePreferences, ResolveLoaderResources, _markers);

		/// <summary>
		/// Merges the parsed state into the live loaders with the same last-writer-wins semantics
		/// <see cref="ProcessResourceFile"/> uses when writing to them directly, and records the
		/// parsed markers.
		/// </summary>
		public void MergeIntoLiveLoaders()
		{
			MergeInto(GetOrCreateNamedLoaderResources);

			foreach (var marker in _markers)
			{
				_parsedResources.Add(marker);
			}
		}

		/// <summary>
		/// Creates an EMPTY parse seeded with the markers accumulated here so far, so a .upri an
		/// earlier contributor already parsed is skipped exactly as a parse sharing this instance
		/// would skip it. The result is independent: parsing into it and then DISCARDING it (rather
		/// than handing it to <see cref="AbsorbScratch"/>) leaves this instance — and therefore the
		/// live state — untouched, which is what lets one contributor be rejected without rolling
		/// the others back.
		/// </summary>
		public TransactionalParse CreateScratch() => new(_markers);

		/// <summary>
		/// Folds a scratch parse's values AND markers into this instance, with the same
		/// last-writer-wins-per-key semantics <see cref="MergeIntoLiveLoaders"/> uses, so
		/// contributor ordering behaves exactly as it does in a single shared parse.
		/// Temporary-to-temporary only: no live state is touched. Call it ONLY once
		/// <paramref name="scratch"/> has returned from <see cref="Parse"/> — a scratch that threw
		/// must be discarded whole, because a leaked marker is as wrong as a leaked value (it makes
		/// a later parse skip a file it should have read).
		/// </summary>
		public void AbsorbScratch(TransactionalParse scratch)
		{
			// The method group binds to THIS instance's temporaries, not to the scratch's.
			scratch.MergeInto(ResolveLoaderResources);

			foreach (var marker in scratch._markers)
			{
				_markers.Add(marker);
			}
		}

		/// <summary>
		/// Makes the parsed state the loaders' entire content and replaces the live markers with the
		/// parsed ones. Each live loader is cleared in place (instead of clearing
		/// <see cref="_loaders"/>) so already-captured <see cref="ResourceLoader"/> instances see the
		/// update; loader names with no live instance yet are materialized.
		/// </summary>
		public void ReplaceLiveLoaders()
		{
			foreach (var loader in _loaders.Values)
			{
				loader._resources.Clear();
				if (_loaderResources.TryGetValue(loader.LoaderName, out var cultures))
				{
					foreach (var culture in cultures)
					{
						loader._resources[culture.Key] = culture.Value;
					}
				}
			}

			foreach (var parsed in _loaderResources.Where(parsed => !_loaders.ContainsKey(parsed.Key)))
			{
				var liveResources = GetOrCreateNamedLoaderResources(parsed.Key);
				foreach (var culture in parsed.Value)
				{
					liveResources[culture.Key] = culture.Value;
				}
			}

			_parsedResources.Clear();
			foreach (var marker in _markers)
			{
				_parsedResources.Add(marker);
			}
		}

		/// <summary>
		/// Copies the parsed state into the dictionaries <paramref name="resolveTargetResources"/>
		/// hands out, overwriting per key (last writer wins) — the semantics
		/// <see cref="ProcessResourceFile"/> has when writing to a target directly. The target is
		/// either the live loaders (<see cref="MergeIntoLiveLoaders"/>) or another
		/// <see cref="TransactionalParse"/>'s temporaries (<see cref="AbsorbScratch"/>).
		/// </summary>
		private void MergeInto(Func<string, Dictionary<string, Dictionary<string, string>>> resolveTargetResources)
		{
			foreach (var parsed in _loaderResources)
			{
				var targetResources = resolveTargetResources(parsed.Key);
				foreach (var culture in parsed.Value)
				{
					if (targetResources.TryGetValue(culture.Key, out var resources))
					{
						foreach (var pair in culture.Value)
						{
							resources[pair.Key] = pair.Value;
						}
					}
					else
					{
						// Nothing in the target to merge with: hand the temporary over instead of
						// copying it.
						targetResources[culture.Key] = culture.Value;
					}
				}
			}
		}

		private Dictionary<string, Dictionary<string, string>> ResolveLoaderResources(string name)
		{
			if (!_loaderResources.TryGetValue(name, out var cultures))
			{
				_loaderResources[name] = cultures = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
			}

			return cultures;
		}
	}

	/// <summary>
	/// Removes every previewed-app assembly registered via <see cref="AddLookupAssembly"/> whose
	/// <see cref="System.Runtime.Loader.AssemblyLoadContext"/> is non-default (collectible),
	/// together with those assemblies' parsed-resource markers. A downstream host that loads
	/// previewed apps into their own collectible AssemblyLoadContexts calls each of those apps'
	/// <c>AddLookupAssembly</c>; the process-lifetime <see cref="_lookupAssemblies"/> list then
	/// holds a strong reference to every loaded app assembly for the process lifetime, pinning the
	/// context after unload. Used for global shutdown when no specific dying ALC is identifiable;
	/// when it is, prefer <see cref="ClearAlcAssemblies"/> so sibling secondary apps' registrations
	/// survive.
	/// </summary>
	internal static void ClearNonDefaultAlcAssemblies()
		=> ClearAlcAssembliesCore(IsFromNonDefaultAlc, rebuildFromSurvivors: false);

	/// <summary>
	/// Removes only the lookup assemblies loaded into the specified dying
	/// <see cref="System.Runtime.Loader.AssemblyLoadContext"/> (and their parsed-resource markers),
	/// then rebuilds every named loader's merged resource values from the SURVIVING lookup
	/// assemblies. Unlike <see cref="ClearNonDefaultAlcAssemblies"/> (the global-shutdown,
	/// all-non-default sweep), registrations from OTHER live secondary ALCs (sibling previewed apps)
	/// survive — removal is destructive (a dropped registration is never re-added), so a
	/// whole-process sweep would break a live sibling app's resource lookups when only one app is
	/// being torn down.
	/// </summary>
	internal static void ClearAlcAssemblies(global::System.Runtime.Loader.AssemblyLoadContext alc)
		=> ClearAlcAssembliesCore(assembly => global::System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(assembly) == alc, rebuildFromSurvivors: true);

	private static void ClearAlcAssembliesCore(Predicate<Assembly> shouldRemove, bool rebuildFromSurvivors)
	{
		// Identify the dying assemblies first, then drop their list entries (the ALC pins) and their
		// (assembly, fileName) parsed markers, so a later AddLookupAssembly of the SAME logical app
		// (a fresh Assembly instance in a fresh ALC) re-parses its resources.
		HashSet<Assembly>? removed = null;
		foreach (var assembly in _lookupAssemblies.Where(assembly => shouldRemove(assembly)))
		{
			(removed ??= new HashSet<Assembly>()).Add(assembly);
		}

		if (removed is null)
		{
			return;
		}

		_lookupAssemblies.RemoveAll(removed.Contains);
		var removedMarkers = _parsedResources.RemoveWhere(marker => removed.Contains(marker.Assembly));

		if (_log.IsEnabled(LogLevel.Debug))
		{
			_log.LogDebug($"[ALC-CLEANUP] ResourceLoader: removed {removed.Count} lookup assemblie(s) and {removedMarkers} parsed-resource marker(s).");
		}

		if (rebuildFromSurvivors)
		{
			// ProcessResourceFile merges each .upri's entries as plain culture/key/value pairs with
			// no back-reference to the contributing assembly, and a later assembly overwrites any
			// earlier value for the same loader/culture/key (last writer wins). So a dying app that
			// overrode a host/sibling key leaves its value observable in loader._resources after its
			// list entry and markers are gone — a correctness bug and an override that outlives its
			// ALC. Because the merged value cannot be attributed back to one assembly (dropping "the
			// dying app's keys" would also drop a host value it had overridden), re-derive the merged
			// state from the survivors instead.
			RebuildLoaderResourcesFromSurvivors();
		}
	}

	/// <summary>
	/// Re-derives every named loader's merged culture/key/value entries from the surviving
	/// <see cref="_lookupAssemblies"/> (called after a dying ALC's assemblies have been removed),
	/// through the <see cref="TransactionalParse"/> temp-then-apply pattern, with each survivor
	/// parsing into its own scratch that is folded into the aggregate only after it parsed
	/// completely. A single malformed .upri is therefore logged and skipped — contributing nothing,
	/// not even a pair or marker read before the failure — instead of aborting the rebuild and
	/// leaving a live loader empty.
	/// </summary>
	/// <remarks>
	/// The re-derivation only covers the last established context's language preferences, so with
	/// <see cref="WinRTFeatureConfiguration.ResourceLoader.PreserveParsedResources"/> enabled, values
	/// preserved for OTHER cultures by earlier language changes are dropped here; they are re-parsed
	/// the next time those languages become active. Attributing a merged value back to a single
	/// assembly is impossible (see <see cref="ClearAlcAssembliesCore"/>), so re-deriving from the
	/// survivors is the only way to stop a dying ALC's override outliving it.
	/// </remarks>
	private static void RebuildLoaderResourcesFromSurvivors()
	{
		// The loaders were merged for the last established context's language preferences. Reuse
		// them so the rebuilt state matches what is currently observable; if no resolve has happened
		// yet (context not established), derive the current preferences without mutating state.
		var languagePreferences = _loaderContext?.LanguagePreferences;
		if (languagePreferences is null)
		{
			HasContextChangedSignificantly(out var context);
			languagePreferences = context.LanguagePreferences;
		}

		// Started from an empty marker set: the rebuilt state replaces the live one wholesale.
		var aggregate = new TransactionalParse();
		foreach (var assembly in _lookupAssemblies)
		{
			// Each survivor parses into its OWN scratch, seeded with the markers the aggregate has
			// accumulated so far so a .upri an earlier survivor already parsed is still skipped.
			// Only a scratch whose Parse RETURNED is folded in, so a survivor that throws part-way
			// through — after a marker and some pairs already landed in its scratch, and possibly
			// after earlier .upri files of the SAME assembly parsed fine — contributes neither
			// values nor markers.
			var scratch = aggregate.CreateScratch();
			try
			{
				scratch.Parse(assembly, languagePreferences);
			}
			catch (Exception error) when (error is global::System.IO.InvalidDataException or global::System.IO.IOException or NotSupportedException or BadImageFormatException or global::System.IO.FileLoadException or ArgumentException or FormatException)
			{
				// Recoverable per-assembly parse/reflection failure: discard this survivor's scratch
				// whole and keep rebuilding. ProcessResourceFile surfaces malformed .upri content
				// (bad magic, unsupported version, truncated/unreadable stream) as
				// InvalidDataException, so every parser failure is covered here. Fatal exceptions are
				// intentionally not caught: the live loaders are untouched until the apply phase, so
				// an escaping exception here cannot leave a loader empty.
				if (_log.IsEnabled(LogLevel.Error))
				{
					_log.LogError($"[ALC-CLEANUP] ResourceLoader: skipping lookup assembly '{assembly.FullName}' while rebuilding merged resources after ALC unload.", error);
				}

				continue;
			}

			aggregate.AbsorbScratch(scratch);
		}

		aggregate.ReplaceLiveLoaders();
	}

	private static bool IsFromNonDefaultAlc(Assembly assembly)
	{
		var alc = global::System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(assembly);
		return alc is not null && alc != global::System.Runtime.Loader.AssemblyLoadContext.Default;
	}

	/// <summary>
	/// Test seam: whether <paramref name="assembly"/> is currently registered as a lookup assembly.
	/// Lets the ALC sweep be verified without reflecting over the private
	/// <see cref="_lookupAssemblies"/> field.
	/// </summary>
	internal static bool ContainsLookupAssembly(Assembly assembly) => _lookupAssemblies.Contains(assembly);

	/// <summary>
	/// Test seam: whether a loader instance exists for <paramref name="loaderName"/>, so a test can
	/// tell "no loader was ever created" from "a loader exists but holds no value" — the difference
	/// between a parse that never touched the live state and one that did and was cleaned up after.
	/// </summary>
	internal static bool ContainsNamedLoader(string loaderName) => _loaders.ContainsKey(loaderName);

	/// <summary>
	/// Test seam: reads a merged value straight from the per-loader dictionaries, without going
	/// through <c>GetString</c> — which re-establishes the loader context and therefore reloads (and
	/// wipes) the loaders when the culture changed, masking a value leaked by a failed parse.
	/// </summary>
	internal static bool TryGetMergedResourceForTests(string loaderName, string culture, string key, out string? value)
	{
		value = null;

		return _loaders.TryGetValue(loaderName, out var loader)
			&& loader._resources.TryGetValue(culture, out var resources)
			&& resources.TryGetValue(key, out value);
	}

	private static bool HasContextChangedSignificantly(out LoaderContext context)
	{
		var capture = new LoaderContext(
			WinRTFeatureConfiguration.ResourceLoader.UsePrimaryLanguageOverride,
			ApplicationLanguages.PrimaryLanguageOverride,
			CultureInfo.CurrentUICulture,
			DefaultLanguage,
			default!);
		if (_loaderContext is null ||
			capture != _loaderContext with { LanguagePreferences = default! })
		{
			var preferences = GetLanguagePreferences(capture);
			if (_loaderContext is null ||
				!_loaderContext.LanguagePreferences.SequenceEqual(preferences))
			{
				_log.Trace($"HasContextChangedSignificantly: true");
				context = capture with { LanguagePreferences = preferences };
				return true;
			}
		}

		context = _loaderContext;
		return false;
	}

	private static string[] GetLanguagePreferences(LoaderContext context)
	{
		var plo = WinRTFeatureConfiguration.ResourceLoader.UsePrimaryLanguageOverride
				? context.PLO
				// invariant culture doesn't have an IetfLanguageTag, and will be discarded below
				: context.UICulture?.IetfLanguageTag;
		return (ApplicationLanguages.Languages ?? Array.Empty<string>())
			.Prepend(plo)
			.Append(context.DefaultLanguage)
			.Distinct()
			.OrderBy(x => string.IsNullOrEmpty(plo) ? false : !FastBaseCultureComparer.Instance.Equals(x, plo))
			.Where(x => !string.IsNullOrEmpty(x))
			.OfType<string>()
			.ToArray();
	}

	private static unsafe void ProcessResourceFile(
		Assembly assembly,
		string filename,
		UnmanagedMemoryStream stream,
		string[] languagePreferences,
		Func<string, Dictionary<string, Dictionary<string, string>>> resolveLoaderResources,
		HashSet<(Assembly Assembly, string ResourceName)> parsedMarkers)
	{
		using (var reader = new BinaryReader(stream))
		{
			var upriHeader = "uno\x03\x00\x00\x00"u8;

			Span<byte> header = stackalloc byte[7];

			if (reader.Read(header) != 7 || !header.SequenceEqual(upriHeader))
			{
				ThrowInvalidDataException(filename);
			}

			// The UPRI V3 file format puts the name before the culture.
			// If the culture doesn't match, we end up allocating name strings needlessly.
			// So we defer allocating the strings up until we actually need them.
			var nameLength = reader.Read7BitEncodedInt();

			if (nameLength < 0 || nameLength > stream.Length - stream.Position)
			{
				ThrowInvalidDataException(filename);
			}

			var nameBytes = new Span<byte>(stream.PositionPointer, nameLength);

			stream.Position += nameLength;

			var culture = reader.ReadString();

			if (languagePreferences.Contains(culture, FastBaseCultureComparer.Instance) &&
				parsedMarkers.Add((assembly, filename)))
			{
				var name = Encoding.UTF8.GetString(nameBytes);

				var loaderResources = resolveLoaderResources(name);

				ref var resources = ref CollectionsMarshal.GetValueRefOrAddDefault(loaderResources, culture, out var exists);

				if (!exists)
				{
					resources = [];
				}

				int? declaredCount = null;
				try
				{
					var resourceCount = reader.ReadInt32();
					declaredCount = resourceCount;

					for (var x = 0; x < resourceCount; x++)
					{
						var key = reader.ReadString();
						var value = reader.ReadString();

						resources![key] = value;
					}
				}
				catch (EndOfStreamException error)
				{
					// A stream that ends anywhere in the entry list — mid pair, or inside the declared
					// count itself — surfaces as BinaryReader's context-free EndOfStreamException;
					// restate it as the documented InvalidDataException naming the file, like every
					// other malformed-.upri case.
					ThrowTruncatedResourceFile(filename, declaredCount, error);
				}
			}
			else
			{
				if (_log.IsEnabled(LogLevel.Debug))
				{
					LogSkipResource(filename, culture);
				}
			}
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		static void LogSkipResource(string filename, string culture)
			=> _log.LogDebug($"Skipping resource file {filename} for {culture} (not a preferred culture or already parsed).");

		[DoesNotReturn]
		[MethodImpl(MethodImplOptions.NoInlining)]
		static void ThrowInvalidDataException(string filename) => throw new InvalidDataException($"The resource file {filename} is invalid.");

		[DoesNotReturn]
		[MethodImpl(MethodImplOptions.NoInlining)]
		static void ThrowTruncatedResourceFile(string filename, int? declaredCount, EndOfStreamException error)
			=> throw new InvalidDataException(
				declaredCount is { } count
					? $"Truncated resource file {filename}: it declares {count} resource(s) but the stream ended early."
					: $"Truncated resource file {filename}: the stream ended before its resource count could be read.",
				error);
	}

	private static ResourceLoader GetOrCreateNamedResourceLoader(string name) =>
		_loaders.FindOrCreate(name, () => new ResourceLoader(name, addLoader: false));

	private static Dictionary<string, Dictionary<string, string>> GetOrCreateNamedLoaderResources(string name) =>
		GetOrCreateNamedResourceLoader(name)._resources;

	private record class LoaderContext(bool UsePrimaryLanguageOverride, string? PLO, CultureInfo? UICulture, string? DefaultLanguage, string[] LanguagePreferences);

	/// <summary>
	/// Allows for case-insensitive culture comparison using base culture: FR == fr-CA
	/// </summary>
	private class FastBaseCultureComparer : EqualityComparer<string>
	{
		public static FastBaseCultureComparer Instance { get; } = new();

		private static ReadOnlySpan<char> GetBaseCulture(ReadOnlySpan<char> span)
		{
			var dashIndex = span.IndexOf('-');
			if (dashIndex != -1)
			{
				span = span.Slice(0, dashIndex);
			}

			return span;
		}

		public override int GetHashCode([DisallowNull] string x)
		{
			return string.GetHashCode(GetBaseCulture(x), StringComparison.OrdinalIgnoreCase);
		}

		public override bool Equals(string? c1, string? c2)
		{
			if (c1 is not null && c2 is not null)
			{
				var span1 = GetBaseCulture(c1);
				var span2 = GetBaseCulture(c2);
				return span1.Equals(span2, StringComparison.OrdinalIgnoreCase);
			}

			return c1 is null && c2 is null;
		}
	}
}
