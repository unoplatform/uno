#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Uno.Extensions.Specialized;
using Uno.Foundation.Logging;
using Uno.Helpers.Serialization;
using Uno.Storage.Internal;

namespace Windows.Storage;

internal class DataTypeSerializer
{
	private const char Separator = ':';
	private const string EmptyRect = "Empty.";

	public readonly static Type[] SupportedTypes = new[]
	{
		typeof(bool),
		typeof(byte),
		typeof(char),
		typeof(char),
		typeof(DateTimeOffset),
		typeof(double),
		typeof(Guid),
		typeof(short),
		typeof(int),
		typeof(long),
		typeof(object),
		typeof(Foundation.Point),
		typeof(Foundation.Rect),
		typeof(float),
		typeof(Foundation.Size),
		typeof(string),
		typeof(TimeSpan),
		typeof(byte),
		typeof(ushort),
		typeof(uint),
		typeof(ulong),
		typeof(Uri),
		typeof(ApplicationDataCompositeValue)
	};

	// Type.GetType costs a reflection lookup, and two of them for the Windows.Foundation types.
	private static readonly Dictionary<string, Type> _supportedTypesByName = CreateSupportedTypesByName();

	private static Dictionary<string, Type> CreateSupportedTypesByName()
	{
		Dictionary<string, Type> types = new(StringComparer.Ordinal);

		foreach (var type in SupportedTypes)
		{
			types[type.FullName!] = type;
		}

		return types;
	}

	public static string Serialize(object value)
	{
		if (value is null)
		{
			throw new ArgumentNullException(nameof(value));
		}

		var type = value.GetType();

		if (!SupportedTypes.Contains(type))
		{
			throw new NotSupportedException($"Type {value.GetType()} is not supported");
		}

		string serializedValue;
		if (type == typeof(ApplicationDataCompositeValue))
		{
			var composite = (ApplicationDataCompositeValue)value;
			serializedValue = SerializeCompositeValue(composite);
		}
		else if (value is DateTimeOffset dateTimeOffset)
		{
			// The default format stops at the second.
			serializedValue = dateTimeOffset.ToString("o", CultureInfo.InvariantCulture);
		}
		// Stored forms of their own: the ToString() of these types follows WinUI, which can change it.
		else if (value is Foundation.Point point)
		{
			serializedValue = FormatNumbers(point.X, point.Y);
		}
		else if (value is Foundation.Size size)
		{
			serializedValue = FormatNumbers(size.Width, size.Height);
		}
		else if (value is Foundation.Rect rect)
		{
			serializedValue = rect.IsEmpty ? EmptyRect : FormatNumbers(rect.X, rect.Y, rect.Width, rect.Height);
		}
		else if (value is Uri uri)
		{
			// ToString() unescapes, which loses a trailing "%20".
			serializedValue = uri.IsAbsoluteUri ? uri.AbsoluteUri : uri.OriginalString;
		}
		else
		{
			serializedValue = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
		}

		return value.GetType().FullName + ":" + serializedValue;
	}

	/// <summary>
	/// Reads back a value written by <see cref="Serialize"/>.
	/// </summary>
	/// <returns>
	/// The value, or <see langword="null"/> when <paramref name="value"/> is not one <see cref="Serialize"/> could
	/// have written: the stores are plain text that the app, other libraries, or in a browser any script of the
	/// same origin can write to.
	/// </returns>
	public static object? Deserialize(string? value)
	{
		if (value is null)
		{
			return null;
		}

		var index = value.IndexOf(Separator);

		if (index <= 0
			|| !_supportedTypesByName.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(value.AsSpan(0, index), out var dataType))
		{
			return null;
		}

		var valueField = value.Substring(index + 1);

		// One entry that no longer parses must not fail the read, nor the enumeration it is part of.
		try
		{
			if (dataType == typeof(string) || dataType == typeof(object))
			{
				return valueField;
			}
			else if (dataType == typeof(DateTimeOffset))
			{
				return DateTimeOffset.Parse(valueField, CultureInfo.InvariantCulture);
			}
			else if (dataType == typeof(Guid))
			{
				return Guid.Parse(valueField);
			}
			else if (dataType == typeof(TimeSpan))
			{
				return TimeSpan.Parse(valueField, CultureInfo.InvariantCulture);
			}
			else if (dataType == typeof(ApplicationDataCompositeValue))
			{
				return DeserializeCompositeValue(valueField);
			}
			else if (dataType == typeof(Foundation.Point))
			{
				// Up to 6.x, a point was stored as "[1, 2]".
				var parts = ParseNumbers(valueField.Trim('[', ']'), 2);
				return new Foundation.Point(parts[0], parts[1]);
			}
			else if (dataType == typeof(Foundation.Size))
			{
				var parts = ParseNumbers(valueField, 2);
				return new Foundation.Size(parts[0], parts[1]);
			}
			else if (dataType == typeof(Foundation.Rect))
			{
				if (valueField == EmptyRect)
				{
					return Foundation.Rect.Empty;
				}

				var parts = ParseNumbers(valueField, 4);

				// The constructor rejects the negative size of Rect.Empty, which was stored as numbers up to 5.0.
				return new Foundation.Rect { X = parts[0], Y = parts[1], Width = parts[2], Height = parts[3] };
			}
			else if (dataType == typeof(Uri))
			{
				// On Unix, "/path" would otherwise be read as an absolute file path.
				return new Uri(valueField, valueField.StartsWith('/') ? UriKind.Relative : UriKind.RelativeOrAbsolute);
			}
			else
			{
				return Convert.ChangeType(valueField, dataType, CultureInfo.InvariantCulture);
			}
		}
		catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException or ArgumentException or JsonException or InvalidOperationException)
		{
			if (typeof(DataTypeSerializer).Log().IsEnabled(LogLevel.Warning))
			{
				typeof(DataTypeSerializer).Log().Warn($"A stored setting of type {dataType.FullName} could not be read: {e.Message}");
			}

			return null;
		}
	}

	private static string FormatNumbers(params ReadOnlySpan<double> numbers)
	{
		var parts = new string[numbers.Length];

		for (var i = 0; i < parts.Length; i++)
		{
			parts[i] = numbers[i].ToString(CultureInfo.InvariantCulture);
		}

		return string.Join(',', parts);
	}

	private static double[] ParseNumbers(string value, int count)
	{
		var parts = value.Split(',');

		if (parts.Length != count)
		{
			throw new FormatException($"Expected {count} numbers.");
		}

		var numbers = new double[count];

		for (var i = 0; i < count; i++)
		{
			numbers[i] = double.Parse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture);
		}

		return numbers;
	}

	private static string SerializeCompositeValue(ApplicationDataCompositeValue composite)
	{
		Dictionary<string, string?> targetDictionary = new();
		foreach (var entry in composite)
		{
			string? serializedValue = null;
			if (entry.Value is not null)
			{
				serializedValue = Serialize(entry.Value);
			}

			targetDictionary.Add(entry.Key, serializedValue);
		}

		return JsonHelper.Serialize(targetDictionary, DataTypeSerializerContext.Default);
	}

	private static ApplicationDataCompositeValue DeserializeCompositeValue(string value)
	{
		var dictionary = JsonHelper.Deserialize<Dictionary<string, string?>>(value, DataTypeSerializerContext.Default);
		if (dictionary is null)
		{
			throw new InvalidOperationException("Failed to deserialize ApplicationDataCompositeValue");
		}

		var composite = new ApplicationDataCompositeValue();
		foreach (var entry in dictionary)
		{
			if (Deserialize(entry.Value) is { } nonNullValue)
			{
				composite.Add(entry.Key, nonNullValue);
			}
		}

		return composite;
	}
}
