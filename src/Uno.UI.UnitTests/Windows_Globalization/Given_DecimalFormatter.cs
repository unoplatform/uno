#nullable enable

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Globalization.NumberFormatting;

namespace Uno.UI.Tests.Windows_Globalization
{
	[UITestClass]
	public class Given_DecimalFormatter
	{
		[TestMethod]
		[DataRow(double.PositiveInfinity, "∞")]
		[DataRow(double.NegativeInfinity, "-∞")]
		[DataRow(double.NaN, "NaN")]
		public void When_FormatSpecialDouble(double value, string expected)
		{
			var sut = MakeFormatter();
			var actual = sut.FormatDouble(value);

			Assert.AreEqual(expected, actual);
		}

		[TestMethod]
		[DataRow(1.5d, 1, 2, "1.50")]
		[DataRow(1.567d, 1, 2, "1.567")]
		[DataRow(1.5602d, 1, 2, "1.5602")]
		[DataRow(0d, 0, 0, "0")]
		[DataRow(-0d, 0, 0, "0")]
		[DataRow(0d, 0, 2, ".00")]
		[DataRow(-0d, 0, 2, ".00")]
		[DataRow(0d, 2, 0, "00")]
		[DataRow(-0d, 2, 0, "00")]
		[DataRow(0d, 3, 1, "000.0")]
		[DataRow(-0d, 3, 1, "000.0")]
		public void When_FormatDouble(double value, int integerDigits, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.IntegerDigits = integerDigits;
			sut.FractionDigits = fractionDigits;

			var formatted = sut.FormatDouble(value);
			Assert.AreEqual(expected, formatted);
		}

		[TestMethod]
		[DataRow(1234, 2, 0, "1,234")]
		[DataRow(1234, 6, 0, "001,234")]
		[DataRow(1234.56, 2, 2, "1,234.56")]
		[DataRow(1234.0, 6, 2, "001,234.00")]
		[DataRow(1234.0, 6, 0, "001,234")]
		public void When_FormatDoubleWithIsGroupSetTrue(double value, int integerDigits, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.IntegerDigits = integerDigits;
			sut.FractionDigits = fractionDigits;
			sut.IsGrouped = true;

			var formatted = sut.FormatDouble(value);
			Assert.AreEqual(expected, formatted);
		}

		[TestMethod]
		[DataRow(0, 0, "-0")]
		[DataRow(0, 2, "-.00")]
		[DataRow(2, 0, "-00")]
		[DataRow(3, 1, "-000.0")]
		public void When_FormatDoubleMinusZeroWithIsZeroSignedSetTrue(int integerDigits, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.IntegerDigits = integerDigits;
			sut.FractionDigits = fractionDigits;
			sut.IsZeroSigned = true;

			var formatted = sut.FormatDouble(-0d);
			Assert.AreEqual(expected, formatted);
		}

		[TestMethod]
		[DataRow(0, 0, "0")]
		[DataRow(0, 2, ".00")]
		[DataRow(2, 0, "00")]
		[DataRow(3, 1, "000.0")]
		public void When_FormatDoubleZeroWithIsZeroSignedSetTrue(int integerDigits, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.IntegerDigits = integerDigits;
			sut.FractionDigits = fractionDigits;
			sut.IsZeroSigned = true;

			var formatted = sut.FormatDouble(0d);
			Assert.AreEqual(expected, formatted);
		}

		[TestMethod]
		[DataRow(1d, "1.")]
		public void When_FormatDoubleWithIsDecimalPointerAlwaysDisplayedSetTrue(double value, string expected)
		{
			var sut = MakeFormatter();
			sut.IsDecimalPointAlwaysDisplayed = true;
			sut.FractionDigits = 0;
			sut.IntegerDigits = 0;

			var formatted = sut.FormatDouble(value);
			Assert.AreEqual(expected, formatted);
		}

		[TestMethod]
		[DataRow(123.4567d, 5, 1, 2, "123.4567")]
		[DataRow(123.4567d, 10, 1, 2, "123.4567000")]
		[DataRow(123.4567d, 2, 1, 2, "123.4567")]
		[DataRow(12.3d, 4, 1, 2, "12.30")]
		[DataRow(12.3d, 4, 1, 0, "12.30")]
		public void When_FormatDoubleWithSpecificSignificantDigits(double value, int significantDigits, int integerDigits, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.SignificantDigits = significantDigits;
			sut.IntegerDigits = integerDigits;
			sut.FractionDigits = fractionDigits;

			var formatted = sut.FormatDouble(value);
			Assert.AreEqual(expected, formatted);
		}

		[TestMethod]
		public void When_FormatDoubleUsingIncrementNumberRounder()
		{
			var sut = MakeFormatter();
			IncrementNumberRounder rounder = new IncrementNumberRounder();
			rounder.Increment = 0.5;
			sut.NumberRounder = rounder;
			var formatted = sut.FormatDouble(1.8);

			Assert.AreEqual("2.00", formatted);
		}

		[TestMethod]
		public void When_FormatDoubleUsingSignificantDigitsNumberRounder()
		{
			var sut = MakeFormatter();
			SignificantDigitsNumberRounder rounder = new SignificantDigitsNumberRounder();
			rounder.SignificantDigits = 1;
			sut.NumberRounder = rounder;
			var formatted = sut.FormatDouble(1.8);

			Assert.AreEqual("2.00", formatted);
		}

		[TestMethod]
		public void When_Initialize()
		{
			var sut = MakeFormatter();

			Assert.AreEqual(0, sut.SignificantDigits);
			Assert.AreEqual(1, sut.IntegerDigits);
			Assert.AreEqual(2, sut.FractionDigits);
			Assert.IsFalse(sut.IsGrouped);
			Assert.IsFalse(sut.IsZeroSigned);
			Assert.IsFalse(sut.IsDecimalPointAlwaysDisplayed);
			Assert.AreEqual("en-US", sut.ResolvedLanguage);
			Assert.IsNull(sut.NumberRounder);
			/*
				FractionDigits	2	int
				GeographicRegion	"US"	string
				IntegerDigits	1	int
				IsDecimalPointAlwaysDisplayed	false	bool
				IsGrouped	false	bool
				IsZeroSigned	false	bool
				NumberRounder	null	WindoGlobalization.NumberFormatting.INumberRounder
				NumeralSystem	"Latn"	string
				ResolvedGeographicRegion	"ZZ"	string
				ResolvedLanguage	"en-US"	string
				SignificantDigits	0	int

			 */
		}

		[TestMethod]
		[DataRow("1.2", 1.2)]
		[DataRow("1.2 ", null)]
		[DataRow(" 1.2", null)]
		[DataRow("1.20", 1.2)]
		[DataRow("12,34.2", null)]
		[DataRow("0", 0d)]
		public void When_ParseDouble(string value, double? expected)
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 2;

			var actual = sut.ParseDouble(value);
			Assert.AreEqual(expected, actual);
		}

		[TestMethod]
		[DataRow("1234.2", 1234.2)]
		[DataRow("1,234.2", 1234.2)]
		[DataRow("12,34.2", null)]
		public void When_ParseDoubleAndIsGroupSetTrue(string value, double? expected)
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 2;
			sut.IsGrouped = true;

			var actual = sut.ParseDouble(value);
			Assert.AreEqual(expected, actual);
		}

		[TestMethod]
		[DataRow("1", 1d)]
		[DataRow("1.", 1d)]
		public void When_ParseDoubleAndIsDecimalPointAlwaysDisplayedSetTrue(string value, double? expected)
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 2;
			sut.IsDecimalPointAlwaysDisplayed = true;

			var actual = sut.ParseDouble(value);
			Assert.AreEqual(expected, actual);
		}

		[TestMethod]
		public void When_ParseDoubleMinusZero()
		{
			var sut = MakeFormatter();
			var actual = sut.ParseDouble("-0");
			bool isNegative = false;

			if (actual.HasValue)
			{
				isNegative = BitConverter.DoubleToInt64Bits(actual.Value) < 0;
			}

			Assert.IsTrue(isNegative);
		}

		[TestMethod]
		[DataRow("Arab")]
		[DataRow("ArabExt")]
		[DataRow("Bali")]
		[DataRow("Beng")]
		[DataRow("Cham")]
		[DataRow("Deva")]
		[DataRow("FullWide")]
		[DataRow("Gujr")]
		[DataRow("Guru")]
		[DataRow("Java")]
		[DataRow("Kali")]
		[DataRow("Khmr")]
		[DataRow("Knda")]
		[DataRow("Lana")]
		[DataRow("LanaTham")]
		[DataRow("Laoo")]
		[DataRow("Latn")]
		[DataRow("Lepc")]
		[DataRow("Limb")]
		[DataRow("Mlym")]
		[DataRow("Mong")]
		[DataRow("Mtei")]
		[DataRow("Mymr")]
		[DataRow("MymrShan")]
		[DataRow("Nkoo")]
		[DataRow("Olck")]
		[DataRow("Orya")]
		[DataRow("Saur")]
		[DataRow("Sund")]
		[DataRow("Talu")]
		[DataRow("TamlDec")]
		[DataRow("Telu")]
		[DataRow("Thai")]
		[DataRow("Tibt")]
		[DataRow("Vaii")]
		public void When_ParseDoubleUsingSpeceficNumeralSystem(string numeralSystem)
		{
			var sut = MakeFormatter();
			sut.NumeralSystem = numeralSystem;

			var translator = new NumeralSystemTranslator { NumeralSystem = numeralSystem };
			var translated = translator.TranslateNumerals("1234.56789");

			var actual = sut.ParseDouble(translated);
			Assert.AreEqual(1234.56789, actual);
		}

		[TestMethod]
		[DataRow(0L, "0.00")]
		[DataRow(5L, "5.00")]
		[DataRow(-5L, "-5.00")]
		[DataRow(1234L, "1234.00")]
		[DataRow(long.MaxValue, "9223372036854775807.00")]
		[DataRow(long.MinValue, "-9223372036854775808.00")]
		public void When_FormatInt(long value, string expected)
		{
			var sut = MakeFormatter();

			Assert.AreEqual(expected, sut.FormatInt(value));
			Assert.AreEqual(expected, sut.Format(value));
		}

		[TestMethod]
		[DataRow(0UL, "0.00")]
		[DataRow(5UL, "5.00")]
		[DataRow(ulong.MaxValue, "18446744073709551615.00")]
		public void When_FormatUInt(ulong value, string expected)
		{
			var sut = MakeFormatter();

			Assert.AreEqual(expected, sut.FormatUInt(value));
			Assert.AreEqual(expected, sut.Format(value));
		}

		[TestMethod]
		[DataRow(5L, 0, 0, "5")]
		[DataRow(5L, 3, 0, "005")]
		[DataRow(5L, 0, 2, "5.00")]
		[DataRow(0L, 0, 0, "0")]
		[DataRow(0L, 2, 0, "00")]
		[DataRow(0L, 0, 2, ".00")]
		[DataRow(-12L, 4, 1, "-0012.0")]
		[DataRow(long.MinValue, 0, 0, "-9223372036854775808")]
		public void When_FormatIntWithDigits(long value, int integerDigits, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.IntegerDigits = integerDigits;
			sut.FractionDigits = fractionDigits;

			Assert.AreEqual(expected, sut.FormatInt(value));
		}

		[TestMethod]
		[DataRow(999L, 1, 0, "999")]
		[DataRow(1000L, 1, 0, "1,000")]
		[DataRow(-1234567L, 1, 0, "-1,234,567")]
		[DataRow(1234L, 6, 2, "001,234.00")]
		[DataRow(5L, 0, 0, "5")]
		public void When_FormatIntWithIsGrouped(long value, int integerDigits, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.IntegerDigits = integerDigits;
			sut.FractionDigits = fractionDigits;
			sut.IsGrouped = true;

			Assert.AreEqual(expected, sut.FormatInt(value));
		}

		[TestMethod]
		public void When_FormatUIntMaxWithIsGrouped()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 0;
			sut.IsGrouped = true;

			Assert.AreEqual("18,446,744,073,709,551,615", sut.FormatUInt(ulong.MaxValue));
		}

		[TestMethod]
		public void When_FormatIntWithIsDecimalPointAlwaysDisplayed()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 0;
			sut.IsDecimalPointAlwaysDisplayed = true;

			Assert.AreEqual("5.", sut.FormatInt(5));
			Assert.AreEqual("0.", sut.FormatInt(0));
		}

		[TestMethod]
		public void When_FormatIntWithSignificantDigits()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 0;
			sut.SignificantDigits = 4;

			Assert.AreEqual("12.00", sut.FormatInt(12));
		}

		[TestMethod]
		public void When_FormatIntUsingNumeralSystem()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 0;
			sut.NumeralSystem = "Arab";

			Assert.AreEqual("١٢٣", sut.FormatInt(123));
		}

		[TestMethod]
		public void When_FormatIntUsingNumberRounder()
		{
			var sut = MakeFormatter();
			sut.NumberRounder = new IncrementNumberRounder { Increment = 5 };

			Assert.AreEqual("10.00", sut.FormatInt(8));
		}

		[TestMethod]
		[DataRow(3_000_000_000L, "3000000000.00")]
		[DataRow(-3_000_000_000L, "-3000000000.00")]
		public void When_FormatIntAboveInt32WithNumberRounder(long value, string expected)
		{
			var sut = MakeFormatter();
			sut.NumberRounder = new IncrementNumberRounder { Increment = 1 };

			Assert.AreEqual(expected, sut.FormatInt(value));
		}

		[TestMethod]
		public void When_FormatDoubleAboveInt32()
		{
			var sut = MakeFormatter();

			Assert.AreEqual("3000000000.00", sut.FormatDouble(3_000_000_000d));
		}

		[TestMethod]
		[DataRow(-0.5, 1, 2, "-0.50")]
		[DataRow(-0.25, 1, 2, "-0.25")]
		[DataRow(-0.5, 0, 1, "-.5")]
		public void When_FormatNegativeFractionBetweenMinusOneAndZero(double value, int integerDigits, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.IntegerDigits = integerDigits;
			sut.FractionDigits = fractionDigits;

			Assert.AreEqual(expected, sut.FormatDouble(value));
		}

		[TestMethod]
		[DataRow(1234d, 1, 0, "1,234")]
		[DataRow(1234d, 0, 0, "1,234")]
		[DataRow(1234.5d, 1, 1, "1,234.5")]
		[DataRow(-1234567d, 1, 0, "-1,234,567")]
		public void When_FormatDoubleWithIsGroupedAndFewIntegerDigits(double value, int integerDigits, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.IntegerDigits = integerDigits;
			sut.FractionDigits = fractionDigits;
			sut.IsGrouped = true;

			Assert.AreEqual(expected, sut.FormatDouble(value));
		}

		[TestMethod]
		public void When_FormatIntEqualsFormatDouble()
		{
			foreach (var value in new[] { 0L, 1L, 5L, 12L, 123L, 1234L, 1234567L, -7L, -1234L, -1234567L })
			{
				foreach (var integerDigits in new[] { 0, 1, 4 })
				{
					foreach (var fractionDigits in new[] { 0, 1, 3 })
					{
						foreach (var significantDigits in new[] { 0, 2, 6 })
						{
							foreach (var isGrouped in new[] { false, true })
							{
								foreach (var isDecimalPointAlwaysDisplayed in new[] { false, true })
								{
									var sut = MakeFormatter();
									sut.IntegerDigits = integerDigits;
									sut.FractionDigits = fractionDigits;
									sut.SignificantDigits = significantDigits;
									sut.IsGrouped = isGrouped;
									sut.IsDecimalPointAlwaysDisplayed = isDecimalPointAlwaysDisplayed;

									Assert.AreEqual(
										sut.FormatDouble(value),
										sut.FormatInt(value),
										$"value={value}, IntegerDigits={integerDigits}, FractionDigits={fractionDigits}, SignificantDigits={significantDigits}, IsGrouped={isGrouped}, IsDecimalPointAlwaysDisplayed={isDecimalPointAlwaysDisplayed}");
								}
							}
						}
					}
				}
			}
		}

		[TestMethod]
		public void When_FormatZeroIntAndDoubleWithIsZeroSigned()
		{
			var sut = MakeFormatter();
			sut.IsZeroSigned = true;

			Assert.AreEqual("0.00", sut.FormatInt(0));
			Assert.AreEqual(sut.FormatDouble(0d), sut.FormatInt(0));
		}

		[TestMethod]
		public void When_FormatIntWithSignificantDigitsAndIsGrouped()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 0;
			sut.SignificantDigits = 6;
			sut.IsGrouped = true;

			Assert.AreEqual("1,234.00", sut.FormatInt(1234));
		}

		[TestMethod]
		public void When_FormatIntWithLargeFractionDigits()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 16;

			Assert.AreEqual("5." + new string('0', 16), sut.FormatInt(5));
		}

		[TestMethod]
		public void When_FormatLargeIntWithNumberRounder()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 0;
			sut.NumberRounder = new IncrementNumberRounder { Increment = 1 };

			Assert.AreEqual("9223372036854775807", sut.FormatInt(long.MaxValue));
			Assert.AreEqual("18446744073709551615", sut.FormatUInt(ulong.MaxValue));
		}

		// Expected values captured from native WinUI.
		[TestMethod]
		[DataRow(1e15, 0, "1000000000000000")]
		[DataRow(1e19, 2, "10000000000000000000.00")]
		[DataRow(1.5e19, 0, "15000000000000000000")]
		[DataRow(1.5e20, 0, "150000000000000000000")]
		[DataRow(1.5e20, 2, "150000000000000000000.00")]
		[DataRow(1e-5, 2, "0.00001")]
		[DataRow(1.5e-5, 2, "0.000015")]
		[DataRow(1.23456e-7, 2, "0.000000123456")]
		[DataRow(1.23456e-7, 8, "0.000000123456")]
		[DataRow(1e-5, 8, "0.00001000")]
		[DataRow(5.1, 16, "5.1000000000000000")]
		[DataRow(-0.001, 2, "-0.001")]
		[DataRow(-0.0001, 2, "-0.0001")]
		[DataRow(0.9996, 2, "0.9996")]
		[DataRow(1.005, 2, "1.005")]
		public void When_FormatDoubleBeyondUsualRange(double value, int fractionDigits, string expected)
		{
			var sut = MakeFormatter();
			sut.FractionDigits = fractionDigits;

			Assert.AreEqual(expected, sut.FormatDouble(value));
		}

		[TestMethod]
		public void When_FormatDoubleOfDoubleMaxValue()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 0;

			var formatted = sut.FormatDouble(1e300);
			Assert.AreEqual(301, formatted.Length);
			Assert.AreEqual('1', formatted[0]);
			Assert.IsTrue(formatted.Substring(1).All(c => c == '0'));
		}

		[TestMethod]
		public void When_FormatDoubleAbove2Pow63WithSignificantDigitsNumberRounder()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 0;
			sut.NumberRounder = new SignificantDigitsNumberRounder { SignificantDigits = 3 };

			Assert.AreEqual("12300000000000000000", sut.FormatDouble(1.2345e19));
		}

		[TestMethod]
		public void When_FormatIntAboveInt32WithSignificantDigitsNumberRounder()
		{
			var sut = MakeFormatter();
			sut.FractionDigits = 0;
			sut.NumberRounder = new SignificantDigitsNumberRounder { SignificantDigits = 2 };

			Assert.AreEqual("3200000000", sut.FormatInt(3_150_000_000));
		}

		[TestMethod]
		public void When_ConstructedWithEmptyLanguages()
		{
			Assert.ThrowsExactly<ArgumentException>(() => new DecimalFormatter(Array.Empty<string>(), "US"));
		}

		[TestMethod]
		public void When_ConstructedWithNullLanguages()
		{
			// Native surfaces E_POINTER as a NullReferenceException too.
			Assert.ThrowsExactly<NullReferenceException>(() => new DecimalFormatter(null!, "US"));
		}

		[TestMethod]
		public void When_ConstructedWithGeographicRegion()
		{
			Assert.AreEqual("US", new DecimalFormatter(new[] { "en-US" }, "US").GeographicRegion);
			Assert.AreEqual("FR", new DecimalFormatter(new[] { "de-DE" }, "FR").GeographicRegion);
		}

		[TestMethod]
		public void When_NumeralSystemRoundTrip()
		{
			var sut = MakeFormatter();
			Assert.AreEqual("Latn", sut.NumeralSystem);

			sut.NumeralSystem = "arab";
			Assert.AreEqual("Arab", sut.NumeralSystem);
		}

#if HAS_UNO || IS_UNIT_TESTS
		// Uno-only: native WinUI resolves the language through the OS and may return a different ResolvedLanguage.
		// Regression: the (languages, geographicRegion) constructor left the formatter uninitialized,
		// so NumeralSystem (and every other member) threw NullReferenceException.
		[TestMethod]
		[DataRow("en-US", "US", "Latn", "5.00")]
		[DataRow("ar-SA", "SA", "Arab", "٥٫٠٠")]
		public void When_ConstructedWithLanguages(string language, string region, string expectedNumeralSystem, string expectedFormatted)
		{
			var sut = new DecimalFormatter(new[] { language }, region);

			Assert.AreEqual(expectedNumeralSystem, sut.NumeralSystem);
			Assert.AreEqual(language, sut.ResolvedLanguage);
			Assert.AreEqual(1, sut.Languages.Count);
			Assert.AreEqual(0, sut.SignificantDigits);
			Assert.AreEqual(expectedFormatted, sut.FormatInt(5));
		}
#endif

		// In UWP DecimalFormatter() ignore PrimaryLanguageOverride
		// and use the localization settings of the OS;
		// to avoid this you need to use the constructor
		// public DecimalFormatter([In] IEnumerable<string> languages, [In] string geographicRegion).
		private static DecimalFormatter MakeFormatter() =>
#if HAS_UNO || IS_UNIT_TESTS
			new DecimalFormatter();
#else
			new DecimalFormatter(new[] { "en-us" }, "US");
#endif

		[TestMethod]
		public void When_DigitCountIsNegative()
		{
			var formatter = new DecimalFormatter();

			Assert.ThrowsExactly<ArgumentException>(() => formatter.IntegerDigits = -1);
			Assert.ThrowsExactly<ArgumentException>(() => formatter.FractionDigits = -1);
			Assert.ThrowsExactly<ArgumentException>(() => formatter.SignificantDigits = -1);

			Assert.AreEqual(1, formatter.IntegerDigits);
			Assert.AreEqual(2, formatter.FractionDigits);
			Assert.AreEqual(0, formatter.SignificantDigits);
		}

		[TestMethod]
		public void When_DigitCountIsZeroOrLarge()
		{
			var formatter = new DecimalFormatter { IntegerDigits = 0, FractionDigits = 0, SignificantDigits = 0 };
			Assert.AreEqual(0, formatter.IntegerDigits);

			formatter.IntegerDigits = 1000;
			formatter.FractionDigits = 1000;
			Assert.AreEqual(1000, formatter.IntegerDigits);
			Assert.AreEqual(1000, formatter.FractionDigits);
		}

		[TestMethod]
		[DataRow(1u, 0.00123, "0.001")]
		[DataRow(1u, 0.0456, "0.05")]
		[DataRow(1u, 0.5, "0.5")]
		[DataRow(3u, 0.00123, "0.00123")]
		[DataRow(3u, 0.0456, "0.0456")]
		[DataRow(3u, 0.5, "0.5")]
		[DataRow(3u, 123.456, "123")]
		[DataRow(3u, 1234567.0, "1230000")]
		[DataRow(16u, 0.00123, "0.00123")]
		[DataRow(20u, 0.00123, "0.00123")]
		[DataRow(20u, 123.456, "123.456")]
		public void When_SignificantDigitsNumberRounderRoundsDouble(uint significantDigits, double value, string expected)
		{
			var sut = new SignificantDigitsNumberRounder { SignificantDigits = significantDigits };
			var formatter = new DecimalFormatter { NumberRounder = sut, FractionDigits = 0 };

			Assert.AreEqual(expected, sut.RoundDouble(value).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
			Assert.AreEqual(expected, formatter.Format(value));
		}

		[TestMethod]
		[DataRow(3u, 9007199254740993L, "9010000000000000")]
		[DataRow(16u, 9007199254740993L, "9007199254740993")]
		[DataRow(3u, 123456L, "123000")]
		public void When_FormatIntAbove2Pow53WithSignificantDigitsNumberRounder(uint significantDigits, long value, string expected)
		{
			var sut = new DecimalFormatter
			{
				NumberRounder = new SignificantDigitsNumberRounder { SignificantDigits = significantDigits },
				FractionDigits = 0,
			};

			Assert.AreEqual(expected, sut.FormatInt(value));
		}

		[TestMethod]
		[DataRow(3u, "18400000000000000000")]
		[DataRow(16u, "18446744073709550000")]
		public void When_FormatUIntMaxWithSignificantDigitsNumberRounder(uint significantDigits, string expected)
		{
			var sut = new DecimalFormatter
			{
				NumberRounder = new SignificantDigitsNumberRounder { SignificantDigits = significantDigits },
				FractionDigits = 0,
			};

			Assert.AreEqual(expected, sut.FormatUInt(ulong.MaxValue));
		}

		[TestMethod]
		public void When_FormatIntWithCustomNumberRounder()
		{
			var rounder = new AddOneRounder();
			var sut = new DecimalFormatter { NumberRounder = rounder };

			Assert.AreEqual("6.00", sut.FormatInt(5));
			Assert.AreEqual(1, rounder.CallCount, "The rounder must be applied exactly once.");
		}

		[TestMethod]
		public void When_FormatDoubleWithCustomNumberRounder()
		{
			var rounder = new AddOneRounder();
			var sut = new DecimalFormatter { NumberRounder = rounder };

			Assert.AreEqual("6.50", sut.Format(5.5));
			Assert.AreEqual(1, rounder.CallCount);
		}

		[TestMethod]
		[DataRow(0.0, 0, 0, true, "0.")]
		[DataRow(0.0, 0, 0, false, "0")]
		[DataRow(0.0, 0, 2, true, ".00")]
		[DataRow(5.0, 0, 0, true, "5.")]
		public void When_FormatWithZeroDigitsAndDecimalPointAlwaysDisplayed(double value, int integerDigits, int fractionDigits, bool isDecimalPointAlwaysDisplayed, string expected)
		{
			var sut = new DecimalFormatter
			{
				IntegerDigits = integerDigits,
				FractionDigits = fractionDigits,
				IsDecimalPointAlwaysDisplayed = isDecimalPointAlwaysDisplayed,
			};

			Assert.AreEqual(expected, sut.Format(value));
		}

		private sealed class AddOneRounder : INumberRounder
		{
			public int CallCount { get; private set; }

			public int RoundInt32(int value) { CallCount++; return value + 1; }
			public uint RoundUInt32(uint value) { CallCount++; return value + 1; }
			public long RoundInt64(long value) { CallCount++; return value + 1; }
			public ulong RoundUInt64(ulong value) { CallCount++; return value + 1; }
			public float RoundSingle(float value) { CallCount++; return value + 1; }
			public double RoundDouble(double value) { CallCount++; return value + 1; }
		}

#if HAS_UNO || IS_UNIT_TESTS
		[TestMethod]
		public void When_ConstructedWithGermanLanguage()
		{
			// Documents Uno's current output; the separators come from the invariant culture, not the language.
			var sut = new DecimalFormatter(new[] { "de-DE" }, "DE");

			Assert.AreEqual("1234.50", sut.Format(1234.5));
		}
#endif
	}
}
