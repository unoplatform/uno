#nullable enable

using System;
using System.Globalization;
using System.Text;
using Windows.Globalization.NumberFormatting;

namespace Uno.Globalization.NumberFormatting
{
	internal partial class FormatterHelper : ISignificantDigitsOption, ISignedZeroOption
	{
		private int _integerDigits = 1;
		private int _fractionDigits = 2;
		private int _significantDigits;

		public FormatterHelper()
		{
		}

		public bool IsDecimalPointAlwaysDisplayed { get; set; }

		public int IntegerDigits
		{
			get => _integerDigits;
			set => _integerDigits = ValidateDigits(value, nameof(IntegerDigits));
		}

		public bool IsGrouped { get; set; }

		public int FractionDigits
		{
			get => _fractionDigits;
			set => _fractionDigits = ValidateDigits(value, nameof(FractionDigits));
		}

		public bool IsZeroSigned { get; set; }

		public int SignificantDigits
		{
			get => _significantDigits;
			set => _significantDigits = ValidateDigits(value, nameof(SignificantDigits));
		}

		private static int ValidateDigits(int value, string paramName)
			=> value >= 0 ? value : throw new ArgumentException("The digit count cannot be negative.", paramName);

		public bool TryValidate(double value, out string text)
		{
			if (double.IsNaN(value))
			{
				text = "NaN";
				return false;
			}

			if (double.IsPositiveInfinity(value))
			{
				text = "∞";
				return false;
			}

			if (double.IsNegativeInfinity(value))
			{
				text = "-∞";
				return false;
			}

			text = "";
			return true;
		}

		public void AppendFormatZero(double value, StringBuilder stringBuilder)
		{
			var isNegative = value.IsNegative();

			if (IsZeroSigned && isNegative)
			{
				stringBuilder.Append(CultureInfo.InvariantCulture.NumberFormat.NegativeSign);
			}

			AppendFormatZero(stringBuilder);
		}

		public void AppendFormatZero(StringBuilder stringBuilder)
		{
			if (FractionDigits == 0 &&
				IntegerDigits == 0)
			{
				stringBuilder.Append('0');
			}

			stringBuilder.Append('0', IntegerDigits);

			if (!IsDecimalPointAlwaysDisplayed &&
				FractionDigits == 0)
			{
				return;
			}

			stringBuilder.Append(CultureInfo.InvariantCulture.NumberFormat.NumberDecimalSeparator);
			stringBuilder.Append('0', FractionDigits);
		}

		public void AppendFormatDouble(double value, StringBuilder stringBuilder)
		{
			var plain = MathExtensions.ToPlainString(Math.Abs(value));
			var separatorIndex = plain.IndexOf('.');
			var integerDigits = separatorIndex == -1 ? plain : plain.Substring(0, separatorIndex);
			var fraction = separatorIndex == -1 ? "" : plain.Substring(separatorIndex + 1);

			AppendFormatIntegerPart(value < 0, integerDigits, stringBuilder);
			AppendFormatFractionPart(integerDigits.Length, fraction, stringBuilder);
		}

		public void AppendFormatInteger(bool isNegative, ulong magnitude, StringBuilder stringBuilder)
		{
			if (magnitude == 0)
			{
				AppendFormatZero(stringBuilder);
				return;
			}

			AppendFormatIntegerDigits(isNegative, magnitude, stringBuilder);

			var fractionDigits = Math.Max(FractionDigits, SignificantDigits - magnitude.GetLength());
			if (fractionDigits > 0 || IsDecimalPointAlwaysDisplayed)
			{
				stringBuilder.Append(CultureInfo.InvariantCulture.NumberFormat.NumberDecimalSeparator);
				stringBuilder.Append('0', fractionDigits);
			}
		}

		private void AppendFormatIntegerPart(bool isNegative, string integerDigits, StringBuilder stringBuilder)
		{
			if (integerDigits == "0" &&
				IntegerDigits == 0)
			{
				if (isNegative)
				{
					stringBuilder.Append(CultureInfo.InvariantCulture.NumberFormat.NegativeSign);
				}

				return;
			}

			AppendFormatIntegerDigits(isNegative, integerDigits, stringBuilder);
		}

		private void AppendFormatIntegerDigits(bool isNegative, ulong magnitude, StringBuilder stringBuilder)
			=> AppendFormatIntegerDigits(isNegative, magnitude.ToString(CultureInfo.InvariantCulture), stringBuilder);

		private void AppendFormatIntegerDigits(bool isNegative, string digits, StringBuilder stringBuilder)
		{
			if (isNegative)
			{
				stringBuilder.Append(CultureInfo.InvariantCulture.NumberFormat.NegativeSign);
			}

			var length = Math.Max(digits.Length, IntegerDigits);
			var groupSeparator = CultureInfo.InvariantCulture.NumberFormat.NumberGroupSeparator;

			for (var i = 0; i < length; i++)
			{
				if (IsGrouped && i > 0 && (length - i) % 3 == 0)
				{
					stringBuilder.Append(groupSeparator);
				}

				var digitIndex = i - (length - digits.Length);
				stringBuilder.Append(digitIndex < 0 ? '0' : digits[digitIndex]);
			}
		}

		private void AppendFormatFractionPart(int integerPartLen, string fraction, StringBuilder stringBuilder)
		{
			var fractionDigits = Math.Max(FractionDigits, SignificantDigits - integerPartLen);

			if (fraction.Length > 0 || fractionDigits > 0 || IsDecimalPointAlwaysDisplayed)
			{
				stringBuilder.Append(CultureInfo.InvariantCulture.NumberFormat.NumberDecimalSeparator);
				stringBuilder.Append(fraction);
				stringBuilder.Append('0', Math.Max(0, fractionDigits - fraction.Length));
			}
		}

		private bool HasInvalidGroupSize(string text)
		{
			var numberFormat = CultureInfo.InvariantCulture.NumberFormat;
			var decimalSeperatorIndex = text.LastIndexOf(numberFormat.NumberDecimalSeparator, StringComparison.Ordinal);
			var groupSize = numberFormat.NumberGroupSizes[0];
			var groupSeperatorLength = numberFormat.NumberGroupSeparator.Length;
			var groupSeperator = numberFormat.NumberGroupSeparator;

			var preIndex = text.IndexOf(groupSeperator, StringComparison.Ordinal);
			var Index = -1;

			if (preIndex != -1)
			{
				while (preIndex + groupSeperatorLength < text.Length)
				{
					Index = text.IndexOf(groupSeperator, preIndex + groupSeperatorLength, StringComparison.Ordinal);

					if (Index == -1)
					{
						if (decimalSeperatorIndex - preIndex - groupSeperatorLength != groupSize)
						{
							return true;
						}

						break;
					}
					else if (Index - preIndex != groupSize)
					{
						return true;
					}

					preIndex = Index;
				}
			}

			return false;
		}

		public double? ParseDouble(string text)
		{
			if (text.IndexOf(' ') != -1)
			{
				return null;
			}

			if (HasInvalidGroupSize(text))
			{
				return null;
			}

			if (!double.TryParse(text,
				NumberStyles.Float | NumberStyles.AllowThousands,
				CultureInfo.InvariantCulture, out double value))
			{
				return null;
			}

			if (value == 0 &&
				text.IndexOf(CultureInfo.InvariantCulture.NumberFormat.NegativeSign, StringComparison.Ordinal) != -1)
			{
				return -0d;
			}

			return value;
		}
	}
}
