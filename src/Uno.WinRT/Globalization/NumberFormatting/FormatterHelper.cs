#nullable enable

using System;
using System.Globalization;
using System.Text;
using Windows.Globalization.NumberFormatting;

namespace Uno.Globalization.NumberFormatting
{
	internal partial class FormatterHelper : ISignificantDigitsOption, ISignedZeroOption
	{
		public FormatterHelper()
		{
		}

		public bool IsDecimalPointAlwaysDisplayed { get; set; }

		public int IntegerDigits { get; set; } = 1;

		public bool IsGrouped { get; set; }

		public int FractionDigits { get; set; } = 2;

		public bool IsZeroSigned { get; set; }

		public int SignificantDigits { get; set; }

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
			AppendFormatIntegerPart(value, stringBuilder);
			AppendFormatFractionPart(value, stringBuilder);
		}

		private void AppendFormatIntegerPart(double value, StringBuilder stringBuilder)
		{
			var integerPart = Math.Truncate(value);

			if (integerPart == 0d &&
				IntegerDigits == 0)
			{
				return;
			}

			// The integer part of a double can exceed int.MaxValue, so it is
			// formatted from the double itself instead of an (int) cast.
			if (value.IsNegative())
			{
				stringBuilder.Append(CultureInfo.InvariantCulture.NumberFormat.NegativeSign);
				integerPart = Math.Abs(integerPart);
			}

			var digits = integerPart.ToString("F0", CultureInfo.InvariantCulture);

			if (digits.Length < IntegerDigits)
			{
				digits = digits.PadLeft(IntegerDigits, '0');
			}

			if (IsGrouped)
			{
				AppendGrouped(digits, stringBuilder);
			}
			else
			{
				stringBuilder.Append(digits);
			}
		}

		private static void AppendGrouped(string digits, StringBuilder stringBuilder)
		{
			var numberFormat = CultureInfo.InvariantCulture.NumberFormat;
			var groupSeparator = numberFormat.NumberGroupSeparator;
			var groupSize = numberFormat.NumberGroupSizes[0];
			var firstGroupLength = digits.Length % groupSize;

			if (firstGroupLength > 0)
			{
				stringBuilder.Append(digits, 0, firstGroupLength);
			}

			for (var index = firstGroupLength; index < digits.Length; index += groupSize)
			{
				if (index > 0)
				{
					stringBuilder.Append(groupSeparator);
				}

				stringBuilder.Append(digits, index, groupSize);
			}
		}

		private void AppendFormatFractionPart(double value, StringBuilder stringBuilder)
		{
			var numberDecimalSeparator = CultureInfo.InvariantCulture.NumberFormat.NumberDecimalSeparator;

			var integerPartLen = value.GetLength();
			var fractionDigits = Math.Max(FractionDigits, SignificantDigits - integerPartLen);
			var rounded = Math.Round(value, fractionDigits, MidpointRounding.AwayFromZero);
			var needZeros = value == rounded;
			var formattedFractionPart = needZeros ? value.ToString($"F{fractionDigits}", CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture);
			var indexOfDecimalSeperator = formattedFractionPart.LastIndexOf(numberDecimalSeparator, StringComparison.Ordinal);

			if (indexOfDecimalSeperator != -1)
			{
				stringBuilder.Append(formattedFractionPart, indexOfDecimalSeperator, formattedFractionPart.Length - indexOfDecimalSeperator);
			}
			else if (IsDecimalPointAlwaysDisplayed)
			{
				stringBuilder.Append(CultureInfo.InvariantCulture.NumberFormat.NumberDecimalSeparator);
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
