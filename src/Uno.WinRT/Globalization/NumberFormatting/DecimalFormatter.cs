#nullable enable

using System.Collections.Generic;
using System.Globalization;
using Uno;
using Uno.Globalization.NumberFormatting;

namespace Windows.Globalization.NumberFormatting
{
	public partial class DecimalFormatter : INumberFormatterOptions, INumberFormatter, INumberFormatter2, INumberParser, ISignificantDigitsOption, INumberRounderOption, ISignedZeroOption
	{
		private readonly FormatterHelper _formatterHelper;
		private readonly NumeralSystemTranslator _translator;
		private string? _geographicRegion;

		public DecimalFormatter() : this(new NumeralSystemTranslator(), null)
		{
		}

		// TODO Uno: geographicRegion is only echoed by GeographicRegion; it does not affect the output, and ResolvedGeographicRegion is not implemented.
		public DecimalFormatter(IEnumerable<string> languages, string geographicRegion) : this(new NumeralSystemTranslator(languages), geographicRegion)
		{
		}

		private DecimalFormatter(NumeralSystemTranslator translator, string? geographicRegion)
		{
			_formatterHelper = new FormatterHelper();
			_translator = translator;
			_geographicRegion = geographicRegion;
		}

		// The default region is resolved on first access: RegionInfo.CurrentRegion is not free and is only needed by this getter.
		public string GeographicRegion => _geographicRegion ??= RegionInfo.CurrentRegion.TwoLetterISORegionName;

		public bool IsDecimalPointAlwaysDisplayed { get => _formatterHelper.IsDecimalPointAlwaysDisplayed; set => _formatterHelper.IsDecimalPointAlwaysDisplayed = value; }

		public int IntegerDigits { get => _formatterHelper.IntegerDigits; set => _formatterHelper.IntegerDigits = value; }

		public bool IsGrouped { get => _formatterHelper.IsGrouped; set => _formatterHelper.IsGrouped = value; }

		public string NumeralSystem
		{
			get => _translator.NumeralSystem;
			set => _translator.NumeralSystem = value;
		}

		public IReadOnlyList<string> Languages => _translator.Languages;

		public string ResolvedLanguage => _translator.ResolvedLanguage;

		public int FractionDigits { get => _formatterHelper.FractionDigits; set => _formatterHelper.FractionDigits = value; }

		public INumberRounder? NumberRounder { get; set; }

		public bool IsZeroSigned { get => _formatterHelper.IsZeroSigned; set => _formatterHelper.IsZeroSigned = value; }

		public int SignificantDigits { get => _formatterHelper.SignificantDigits; set => _formatterHelper.SignificantDigits = value; }

		public string Format(double value) => FormatDouble(value);

		public string FormatDouble(double value)
		{
			if (!_formatterHelper.TryValidate(value, out string text))
			{
				return text;
			}

			if (NumberRounder != null)
			{
				value = NumberRounder.RoundDouble(value);
			}

			return FormatRoundedDouble(value);
		}

		private string FormatRoundedDouble(double value)
		{
			var stringBuilder = StringBuilderCache.Acquire();

			if (value == 0d)
			{
				_formatterHelper.AppendFormatZero(value, stringBuilder);
			}
			else
			{
				_formatterHelper.AppendFormatDouble(value, stringBuilder);
			}

			_translator.TranslateNumerals(stringBuilder);
			var formatted = StringBuilderCache.GetStringAndRelease(stringBuilder);
			return formatted;
		}

		public string Format(long value) => FormatInt(value);

		public string Format(ulong value) => FormatUInt(value);

		public string FormatInt(long value)
			=> FormatInteger(value < 0, GetMagnitude(value));

		public string FormatUInt(ulong value) => FormatInteger(false, value);

		// Negating long.MinValue overflows, so negate (value + 1) and add the 1 back as an unsigned value.
		private static ulong GetMagnitude(long value)
			=> value < 0 ? (ulong)(-(value + 1)) + 1UL : (ulong)value;

		private string FormatInteger(bool isNegative, ulong magnitude)
		{
			if (NumberRounder != null)
			{
				// TODO Uno: WinUI calls RoundInt64/RoundUInt64; Uno's rounders don't implement them, so round as a double.
				// A rounder that leaves the value unchanged keeps the exact integer digits; otherwise the rounded double is formatted.
				var asDouble = isNegative ? -(double)magnitude : magnitude;
				var rounded = NumberRounder.RoundDouble(asDouble);

				if (rounded != asDouble)
				{
					return _formatterHelper.TryValidate(rounded, out var text) ? FormatRoundedDouble(rounded) : text;
				}
			}

			var stringBuilder = StringBuilderCache.Acquire();
			_formatterHelper.AppendFormatInteger(isNegative, magnitude, stringBuilder);
			_translator.TranslateNumerals(stringBuilder);
			return StringBuilderCache.GetStringAndRelease(stringBuilder);
		}

		public double? ParseDouble(string text)
		{
			text = _translator.TranslateBackNumerals(text);
			return _formatterHelper.ParseDouble(text);
		}
	}
}
