#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using Uno.Foundation.Logging;
using Windows.Foundation.Collections;
using Windows.Globalization;

namespace Microsoft.Windows.ApplicationModel.Resources;

/// <summary>
/// Encapsulates all of the factors that might affect resource selection.
/// </summary>
public partial class ResourceContext : IResourceContext
{
	private const string LanguageQualifier = "Language";
	private const string LayoutDirectionQualifier = "LayoutDirection";
	private const char LanguageSeparator = ';';

	// Used when the culture can't be resolved (invariant globalization, no ICU data).
	private static readonly HashSet<string> _rightToLeftSubtags = new(StringComparer.OrdinalIgnoreCase)
	{
		"ar", "dv", "fa", "he", "ks", "ps", "sd", "syr", "ug", "ur", "yi",
	};

	// Caches the direction per language tag: resolving a culture is costly and an unknown tag throws, so each tag is resolved only once.
	private static readonly ConcurrentDictionary<string, bool> _isRightToLeft = new();

	private readonly StringMap _qualifierValues = new();

	internal ResourceContext()
	{
		SetLanguages(ApplicationLanguages.Languages);
	}

	/// <summary>
	/// Gets a map of all supported qualifiers, indexed by name.
	/// </summary>
	public IDictionary<string, string> QualifierValues => (IDictionary<string, string>)_qualifierValues!;

	internal IObservableMap<string, string> ObservableQualifierValues => (IObservableMap<string, string>)_qualifierValues!;

	internal IReadOnlyList<string> GetLanguages()
		=> _qualifierValues.TryGetValue(LanguageQualifier, out var value) && !string.IsNullOrEmpty(value)
			? value.Split(LanguageSeparator, StringSplitOptions.RemoveEmptyEntries)
			: [];

	internal void SetLanguages(IReadOnlyList<string> languages)
	{
		var language = languages.Count > 0 ? string.Join(LanguageSeparator, languages) : CultureInfo.CurrentUICulture.Name;
		var primary = languages.Count > 0 ? languages[0] : language;

		_qualifierValues[LanguageQualifier] = language;
		_qualifierValues[LayoutDirectionQualifier] = IsRightToLeft(primary) ? "RTL" : "LTR";
	}

	internal static bool IsRightToLeftSubtag(string tag)
		=> _rightToLeftSubtags.Contains(tag.Split('-')[0]);

	private static bool IsRightToLeft(string? language)
		=> !string.IsNullOrEmpty(language) && _isRightToLeft.GetOrAdd(language, static tag =>
		{
			try
			{
				return CultureInfo.GetCultureInfo(tag).TextInfo.IsRightToLeft;
			}
			catch (ArgumentException)
			{
				typeof(ResourceContext).LogDebug()?.Debug($"Unknown language tag '{tag}', deriving the layout direction from its primary subtag.");
				return IsRightToLeftSubtag(tag);
			}
		});
}
