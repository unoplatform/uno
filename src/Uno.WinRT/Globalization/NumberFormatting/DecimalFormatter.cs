#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using Uno;
using Uno.Globalization.NumberFormatting;

namespace Windows.Globalization.NumberFormatting
{
	public partial class DecimalFormatter : INumberFormatterOptions, INumberFormatter, INumberFormatter2, INumberParser, ISignificantDigitsOption, INumberRounderOption, ISignedZeroOption
	{
		// Region of the parameterless constructor's number format; matches NumeralSystemTranslator's own default
		// language (en-US) so default-constructed formatting output is unchanged by locale awareness.
		private const string DefaultNumberFormatRegion = "US";

		// WinRT DecimalFormatter reports "ZZ" even with an explicit region and after formatting/parsing.
		// The public resolved-region contract is distinct from our internal culture lookup.
		private const string UnresolvedGeographicRegion = "ZZ";

		private readonly FormatterHelper _formatterHelper;
		private readonly NumeralSystemTranslator _translator;
		private readonly string _numberFormatGeographicRegion;
		private string? _geographicRegion;

		public DecimalFormatter()
		{
			_translator = new NumeralSystemTranslator();
			_formatterHelper = new FormatterHelper();
			ResolvedGeographicRegion = UnresolvedGeographicRegion;
			_numberFormatGeographicRegion = DefaultNumberFormatRegion;
		}

		/// <summary>
		/// Creates a DecimalFormatter for a given list of languages and a geographic region.
		/// </summary>
		/// <param name="languages">
		/// The list of BCP-47 language tags, in priority order, that represent the language preferences of the user.
		/// </param>
		/// <param name="geographicRegion">
		/// The ISO 3166-1 alpha-2 or alpha-3 region code, or UN M49 numeric region code, that represents
		/// the user's home geographic region.
		/// </param>
		public DecimalFormatter(IEnumerable<string> languages, string geographicRegion)
		{
			// NumeralSystemTranslator validates languages is non-null, non-empty and that every
			// language tag maps to a known numeral system; it also resolves ResolvedLanguage/NumeralSystem.
			_translator = new NumeralSystemTranslator(languages);

			GeographicRegionHelper.ValidateGeographicRegion(geographicRegion);

			_geographicRegion = geographicRegion;
			ResolvedGeographicRegion = UnresolvedGeographicRegion;
			_numberFormatGeographicRegion = GeographicRegionHelper.ResolveGeographicRegion(geographicRegion);

			_formatterHelper = new FormatterHelper
			{
				NumberFormat = GeographicRegionHelper.ResolveNumberFormat(_translator.ResolvedLanguage, _numberFormatGeographicRegion, _translator.NumeralSystem),
				NaNSymbol = GeographicRegionHelper.ResolveNaNSymbol(_translator.ResolvedLanguage, _numberFormatGeographicRegion),
			};
		}

		public bool IsDecimalPointAlwaysDisplayed { get => _formatterHelper.IsDecimalPointAlwaysDisplayed; set => _formatterHelper.IsDecimalPointAlwaysDisplayed = value; }

		public int FractionDigits { get => _formatterHelper.FractionDigits; set => _formatterHelper.FractionDigits = value; }

		/// <summary>
		/// Gets the region given to the constructor, or the current region for the parameterless constructor.
		/// </summary>
		// The default region is resolved on first access: RegionInfo.CurrentRegion is not free and is only needed by this getter.
		public string GeographicRegion => _geographicRegion ??= RegionInfo.CurrentRegion.TwoLetterISORegionName;

		public int IntegerDigits { get => _formatterHelper.IntegerDigits; set => _formatterHelper.IntegerDigits = value; }

		public bool IsGrouped { get => _formatterHelper.IsGrouped; set => _formatterHelper.IsGrouped = value; }

		public bool IsZeroSigned { get => _formatterHelper.IsZeroSigned; set => _formatterHelper.IsZeroSigned = value; }

		public IReadOnlyList<string> Languages => _translator.Languages;

		public INumberRounder? NumberRounder { get; set; }

		public string NumeralSystem
		{
			get => _translator.NumeralSystem;
			set
			{
				_translator.NumeralSystem = value;

				// Re-resolve the punctuation source: switching to/from an Arabic-Indic numeral system
				// changes whether NumeralSystemTranslator localizes the decimal/group separators itself
				// (see GeographicRegionHelper.ResolveNumberFormat), so the previously-resolved
				// NumberFormatInfo may no longer be the correct one to avoid double localization.
				_formatterHelper.NumberFormat = GeographicRegionHelper.ResolveNumberFormat(_translator.ResolvedLanguage, _numberFormatGeographicRegion, _translator.NumeralSystem);
			}
		}

		/// <summary>
		/// Gets the geographic region that was most recently used to format or parse decimal values.
		/// </summary>
		/// <remarks>
		/// DecimalFormatter reports "ZZ" (unknown territory), including when an explicit geographic region
		/// was supplied. Formatting and parsing do not change this value.
		/// </remarks>
		public string ResolvedGeographicRegion { get; }

		public string ResolvedLanguage => _translator.ResolvedLanguage;

		public int SignificantDigits { get => _formatterHelper.SignificantDigits; set => _formatterHelper.SignificantDigits = value; }

		public string Format(double value) => FormatDouble(value);

		public string Format(long value) => FormatInt(value);

		public string Format(ulong value) => FormatUInt(value);

		public string FormatInt(long value)
		{
			if (NumberRounder is not null)
			{
				// WinRT rounds through the integral members, keeping every digit past 2^53, and reports a
				// rounder that leaves the integral range as an infinity rather than propagating the throw.
				try
				{
					value = NumberRounder.RoundInt64(value);
				}
				catch (ArithmeticException)
				{
					return FormatOverflow(value < 0);
				}
			}

			var magnitude = IntegralRounding.GetMagnitude(value, out var isNegative);

			return FormatIntegral(isNegative, magnitude);
		}

		public string FormatUInt(ulong value)
		{
			if (NumberRounder is not null)
			{
				try
				{
					value = NumberRounder.RoundUInt64(value);
				}
				catch (ArithmeticException)
				{
					return FormatOverflow(false);
				}
			}

			return FormatIntegral(false, value);
		}

		private string FormatOverflow(bool isNegative)
		{
			_formatterHelper.TryValidate(isNegative ? double.NegativeInfinity : double.PositiveInfinity, out var text);

			return text;
		}

		private string FormatIntegral(bool isNegative, ulong magnitude)
		{
			var stringBuilder = StringBuilderCache.Acquire();

			_formatterHelper.AppendFormatIntegral(isNegative, magnitude.ToString(CultureInfo.InvariantCulture), stringBuilder);
			_translator.TranslateNumerals(stringBuilder, translateTrailingDecimalSeparator: true);

			return StringBuilderCache.GetStringAndRelease(stringBuilder);
		}

		public string FormatDouble(double value)
		{
			if (!_formatterHelper.TryValidate(value, out string text))
			{
				return text;
			}

			if (NumberRounder != null)
			{
				value = NumberRounder.RoundDouble(value);

				if (!_formatterHelper.TryValidate(value, out text))
				{
					return text;
				}
			}


			var stringBuilder = StringBuilderCache.Acquire();

			if (value == 0d)
			{
				_formatterHelper.AppendFormatZero(value, stringBuilder);
			}
			else
			{
				_formatterHelper.AppendFormatDouble(value, stringBuilder);
			}

			_translator.TranslateNumerals(stringBuilder, translateTrailingDecimalSeparator: true);
			var formatted = StringBuilderCache.GetStringAndRelease(stringBuilder);
			return formatted;
		}

		public double? ParseDouble(string text)
		{
			if (_formatterHelper.TryParseSpecialValue(text, out var specialValue))
			{
				return specialValue;
			}

			text = _translator.TranslateBackNumerals(text);
			return _formatterHelper.ParseDouble(text);
		}

		public long? ParseInt(string text) => _formatterHelper.ParseInt(_translator.TranslateBackNumerals(text));

		public ulong? ParseUInt(string text) => _formatterHelper.ParseUInt(_translator.TranslateBackNumerals(text));
	}
}
