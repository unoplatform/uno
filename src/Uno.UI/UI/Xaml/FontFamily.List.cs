#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Uno.UI;

namespace Microsoft.UI.Xaml.Media;

public partial class FontFamily
{
	/// <summary>
	/// The families of a comma-separated list, in order, each one written as a single family would be; null when the
	/// source names one family.
	/// </summary>
	internal string[]? ListedFamilies { get; }

	// Used before font fallback existed, so that these icon fonts draw with the symbols font everywhere.
	private static bool IsSymbolsFontAlias(string familyName)
		=> familyName.Contains("Segoe Fluent Icons", StringComparison.InvariantCultureIgnoreCase)
			|| familyName.Contains("Segoe UI Symbol", StringComparison.InvariantCultureIgnoreCase)
			|| familyName.Contains("Segoe MDL2 Assets", StringComparison.InvariantCultureIgnoreCase)
			|| familyName.Equals("Symbols", StringComparison.InvariantCultureIgnoreCase);

	/// <summary>
	/// Splits a FontFamily value into its families as WinUI does (CCompositeFontFamily::CreateNew and ExtractSingleFamily,
	/// CompositeFontFamily.cpp): a single ',' ends a family and ",," is a literal comma; a family is "[font uri#]name",
	/// "%xx" in the name is a hex-encoded character, both parts are trimmed, and a family with no name is skipped.
	/// </summary>
	/// <returns>The families, or null when the value is a single family to use as written.</returns>
	internal static string[]? ParseFamilyList(string source)
	{
		if (source.AsSpan().IndexOfAny(',', '%') < 0
			&& (source.Length == 0 || (!char.IsWhiteSpace(source[0]) && !char.IsWhiteSpace(source[^1])))
			&& !NeedsHashParsing(source))
		{
			return null;
		}

		var families = new List<string>();
		var family = new StringBuilder();
		for (var i = 0; i <= source.Length; i++)
		{
			if (i == source.Length || (source[i] == ',' && (i + 1 == source.Length || source[i + 1] != ',')))
			{
				if (ParseFamily(family.ToString()) is { } parsed)
				{
					families.Add(parsed);
				}

				family.Clear();
			}
			else
			{
				family.Append(source[i]);
				if (source[i] == ',')
				{
					i++;
				}
			}
		}

		return families.ToArray();
	}

	// "#Name" (no font file) and spaces around the '#' are trimmed as WinUI does; a plain "uri#Name" is used as written.
	private static bool NeedsHashParsing(string source)
	{
		var hash = source.IndexOf('#');
		return hash == 0
			|| (hash > 0 && (char.IsWhiteSpace(source[hash - 1]) || (hash + 1 < source.Length && char.IsWhiteSpace(source[hash + 1]))));
	}

	private static string? ParseFamily(string family)
	{
		var hashIndex = family.IndexOf('#');
		var uri = hashIndex < 0 ? "" : family.Substring(0, hashIndex).Trim();
		var name = (hashIndex < 0 ? family : family.Substring(hashIndex + 1)).Trim();

		// A font file given without a family name keeps working as it does on its own; its uri is never decoded.
		if (hashIndex < 0 && Uri.TryCreate(name, UriKind.Absolute, out _))
		{
			return name;
		}

		name = DecodeHexEscapes(name).Trim();
		if (name.Length == 0)
		{
			return null;
		}

		var parsed = uri.Length > 0 ? uri + "#" + name : name;
		return IsSymbolsFontAlias(parsed) ? FeatureConfiguration.Font.SymbolsFont : parsed;
	}

	private static string DecodeHexEscapes(string name)
	{
		if (!name.Contains('%'))
		{
			return name;
		}

		var decoded = new StringBuilder(name.Length);
		for (var i = 0; i < name.Length; i++)
		{
			if (name[i] == '%'
				&& i + 2 < name.Length
				&& byte.TryParse(name.AsSpan(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
			{
				decoded.Append((char)value);
				i += 2;
			}
			else
			{
				decoded.Append(name[i]);
			}
		}

		return decoded.ToString();
	}
}
