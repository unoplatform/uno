#nullable enable

using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Uno.Globalization.NumberFormatting;

internal static class MathExtensions
{
	public static int GetLength(this int input)
	{
		if (input == 0)
		{
			return 1;
		}

		return (int)Math.Floor(Math.Log10(Math.Abs(input))) + 1;
	}

	public static int GetLength(this ulong input)
	{
		var length = 1;
		while (input >= 10)
		{
			input /= 10;
			length++;
		}

		return length;
	}

	// Plain (never scientific) shortest round-trip decimal text of a non-negative finite double.
	public static string ToPlainString(double value)
	{
		var text = value.ToString("R", CultureInfo.InvariantCulture);
		var exponentIndex = text.IndexOf('E');

		if (exponentIndex == -1)
		{
			return text;
		}

		var mantissa = text.Substring(0, exponentIndex);
		var exponent = int.Parse(text.Substring(exponentIndex + 1), CultureInfo.InvariantCulture);
		var pointIndex = mantissa.IndexOf('.');
		var digits = pointIndex == -1 ? mantissa : mantissa.Remove(pointIndex, 1);
		var integerLength = (pointIndex == -1 ? mantissa.Length : pointIndex) + exponent;

		if (integerLength <= 0)
		{
			return "0." + new string('0', -integerLength) + digits;
		}

		if (integerLength >= digits.Length)
		{
			return digits + new string('0', integerLength - digits.Length);
		}

		return digits.Substring(0, integerLength) + "." + digits.Substring(integerLength);
	}

	// Digits of the integer part of a finite double ("0" when |value| < 1), without any range limit.
	public static string GetIntegerDigits(double value)
	{
		var plain = ToPlainString(Math.Abs(value));
		var pointIndex = plain.IndexOf('.');
		return pointIndex == -1 ? plain : plain.Substring(0, pointIndex);
	}

	public static double MultiplyByPow10(this double value, int pow10)
	{
		if (double.IsInfinity(value))
		{
			return value;
		}

		if (double.IsNaN(value))
		{
			return value;
		}

		var numberDecimalSeparator = CultureInfo.InvariantCulture.NumberFormat.NumberDecimalSeparator;
		var text = value.ToString(CultureInfo.InvariantCulture);
		var indexOfSeperator = text.IndexOf(numberDecimalSeparator, StringComparison.Ordinal);

		if (indexOfSeperator == -1)
		{
			var stringBuilder = new StringBuilder();
			stringBuilder.Append(text);
			stringBuilder.Append('0', pow10);
			return double.Parse(stringBuilder.ToString(), CultureInfo.InvariantCulture);
		}

		var fractionLength = text.Length - indexOfSeperator - numberDecimalSeparator.Length;
		var diff = fractionLength - pow10;

		if (diff <= 0)
		{
			var stringBuilder = new StringBuilder();
			stringBuilder.Append(text);
			stringBuilder.Remove(indexOfSeperator, numberDecimalSeparator.Length);
			stringBuilder.Append('0', -diff);
			return double.Parse(stringBuilder.ToString(), CultureInfo.InvariantCulture);
		}
		else
		{
			var stringBuilder = new StringBuilder();
			stringBuilder.Append(text, 0, indexOfSeperator);
			stringBuilder.Append(text, indexOfSeperator + numberDecimalSeparator.Length, pow10);
			stringBuilder.Append(numberDecimalSeparator);

			var startIndex = indexOfSeperator + numberDecimalSeparator.Length + pow10;
			stringBuilder.Append(text, startIndex, text.Length - startIndex);

			return double.Parse(stringBuilder.ToString(), CultureInfo.InvariantCulture);
		}
	}
}
