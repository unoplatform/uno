#nullable enable

using System;
using System.Globalization;
using System.Numerics;
using Uno.Foundation.Logging;
using Windows.UI;

namespace Microsoft.UI.Composition;

internal static class SubPropertyHelpers
{
	internal static T ValidateValue<T>(object? value)
	{
		if (value is T t)
		{
			return t;
		}

		// Only attempt Convert.ChangeType for values that implement IConvertible — vector and
		// matrix structs explicitly do not, and feeding them to Convert.ChangeType throws an
		// InvalidCastException that surfaces as a confusing top-level handler crash. A value that is
		// neither already T nor cleanly convertible (typically a vector evaluation racing through a
		// scalar property setter during a source switch) falls through to default(T) below — the
		// setter then writes that default rather than crashing.
		if (value is IConvertible)
		{
			try
			{
				if (Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture) is T changed)
				{
					return changed;
				}
			}
			catch (InvalidCastException)
			{
				// fall through to default
			}
			catch (FormatException)
			{
				// fall through to default
			}
		}

		// The value is dropped and the caller's property is written with default(T) (0 / false /
		// zero-vector), not its previous value. Log so this mismatch is diagnosable instead of
		// silently zeroing an animated property.
		if (typeof(SubPropertyHelpers).Log().IsEnabled(LogLevel.Warning))
		{
			typeof(SubPropertyHelpers).Log().Warn($"Cannot convert value '{value}' of type '{value?.GetType()}' to '{typeof(T)}'; using default('{typeof(T)}') instead.");
		}

		return default!;
	}

	internal static Color UpdateColor(ReadOnlySpan<char> subPropertyName, Color existingValue, object? propertyValue)
	{
		if (subPropertyName.Length == 0)
		{
			return ValidateValue<Color>(propertyValue);
		}

		if (subPropertyName.Equals("A", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.A = ValidateValue<byte>(propertyValue);
		}
		else if (subPropertyName.Equals("R", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.R = ValidateValue<byte>(propertyValue);
		}
		else if (subPropertyName.Equals("G", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.G = ValidateValue<byte>(propertyValue);
		}
		else if (subPropertyName.Equals("B", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.B = ValidateValue<byte>(propertyValue);
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}

		return existingValue;
	}

	internal static Matrix3x2 UpdateMatrix3x2(ReadOnlySpan<char> subPropertyName, Matrix3x2 existingValue, object? propertyValue)
	{
		if (subPropertyName.Length == 0)
		{
			return ValidateValue<Matrix3x2>(propertyValue);
		}

		if ((subPropertyName.Equals("M11", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_11", StringComparison.Ordinal)))
		{
			existingValue.M11 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M12", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_12", StringComparison.Ordinal)))
		{
			existingValue.M12 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M21", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_21", StringComparison.Ordinal)))
		{
			existingValue.M21 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M22", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_22", StringComparison.Ordinal)))
		{
			existingValue.M22 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M31", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_31", StringComparison.Ordinal)))
		{
			existingValue.M31 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M32", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_32", StringComparison.Ordinal)))
		{
			existingValue.M32 = ValidateValue<float>(propertyValue);
		}
		else
		{
			throw new Exception($"Cannot update Matrix3x2 with a sub-property named '{subPropertyName}'.");
		}

		return existingValue;
	}

	internal static Matrix4x4 UpdateMatrix4x4(ReadOnlySpan<char> subPropertyName, Matrix4x4 existingValue, object? propertyValue)
	{
		if (subPropertyName.Length == 0)
		{
			return ValidateValue<Matrix4x4>(propertyValue);
		}

		if ((subPropertyName.Equals("M11", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_11", StringComparison.Ordinal)))
		{
			existingValue.M11 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M12", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_12", StringComparison.Ordinal)))
		{
			existingValue.M12 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M13", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_13", StringComparison.Ordinal)))
		{
			existingValue.M13 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M14", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_14", StringComparison.Ordinal)))
		{
			existingValue.M14 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M21", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_21", StringComparison.Ordinal)))
		{
			existingValue.M21 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M22", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_22", StringComparison.Ordinal)))
		{
			existingValue.M22 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M23", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_23", StringComparison.Ordinal)))
		{
			existingValue.M23 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M24", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_24", StringComparison.Ordinal)))
		{
			existingValue.M24 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M31", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_31", StringComparison.Ordinal)))
		{
			existingValue.M31 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M32", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_32", StringComparison.Ordinal)))
		{
			existingValue.M32 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M33", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_33", StringComparison.Ordinal)))
		{
			existingValue.M33 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M34", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_34", StringComparison.Ordinal)))
		{
			existingValue.M34 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M41", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_41", StringComparison.Ordinal)))
		{
			existingValue.M41 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M42", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_42", StringComparison.Ordinal)))
		{
			existingValue.M42 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M43", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_43", StringComparison.Ordinal)))
		{
			existingValue.M43 = ValidateValue<float>(propertyValue);
		}
		else if ((subPropertyName.Equals("M44", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_44", StringComparison.Ordinal)))
		{
			existingValue.M44 = ValidateValue<float>(propertyValue);
		}
		else
		{
			throw new Exception($"Cannot update Matrix3x2 with a sub-property named '{subPropertyName}'.");
		}

		return existingValue;
	}

	internal static Quaternion UpdateQuaternion(ReadOnlySpan<char> subPropertyName, Quaternion existingValue, object? propertyValue)
	{
		if (subPropertyName.Length == 0)
		{
			return ValidateValue<Quaternion>(propertyValue);
		}

		if (subPropertyName.Equals("X", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.X = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("Y", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.Y = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("Z", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.Z = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("W", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.W = ValidateValue<float>(propertyValue);
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}

		return existingValue;
	}

	internal static Vector2 UpdateVector2(ReadOnlySpan<char> subPropertyName, Vector2 existingValue, object? propertyValue)
	{
		if (subPropertyName.Length == 0)
		{
			// A scalar assigned to a whole vector broadcasts to every component (WinUI semantics).
			// LottieGen animates e.g. a shape's Scale with a single scalar keyframe for uniform show/hide.
			if (propertyValue is float scalar)
			{
				return new Vector2(scalar);
			}

			return ValidateValue<Vector2>(propertyValue);
		}

		if (subPropertyName.Equals("X", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.X = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("Y", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.Y = ValidateValue<float>(propertyValue);
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}

		return existingValue;
	}

	internal static Vector3 UpdateVector3(ReadOnlySpan<char> subPropertyName, Vector3 existingValue, object? propertyValue)
	{
		if (subPropertyName.Length == 0)
		{
			if (propertyValue is float scalar)
			{
				return new Vector3(scalar);
			}

			return ValidateValue<Vector3>(propertyValue);
		}

		if (subPropertyName.Equals("X", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.X = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("Y", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.Y = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("Z", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.Z = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("XY", StringComparison.OrdinalIgnoreCase))
		{
			var xy = ValidateValue<Vector2>(propertyValue);
			existingValue.X = xy.X;
			existingValue.Y = xy.Y;
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}

		return existingValue;
	}

	internal static Vector4 UpdateVector4(ReadOnlySpan<char> subPropertyName, Vector4 existingValue, object? propertyValue)
	{
		if (subPropertyName.Length == 0)
		{
			if (propertyValue is float scalar)
			{
				return new Vector4(scalar);
			}

			return ValidateValue<Vector4>(propertyValue);
		}

		if (subPropertyName.Equals("X", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.X = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("Y", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.Y = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("Z", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.Z = ValidateValue<float>(propertyValue);
		}
		else if (subPropertyName.Equals("W", StringComparison.OrdinalIgnoreCase))
		{
			existingValue.W = ValidateValue<float>(propertyValue);
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}

		return existingValue;
	}

	internal static object GetColor(string subPropertyName, Color existingValue)
	{
		if (subPropertyName.Length == 0)
		{
			return existingValue;
		}

		if (subPropertyName.Equals("A", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.A;
		}
		else if (subPropertyName.Equals("R", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.R;
		}
		else if (subPropertyName.Equals("G", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.G;
		}
		else if (subPropertyName.Equals("B", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.B;
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}
	}

	internal static object GetMatrix3x2(string subPropertyName, Matrix3x2 existingValue)
	{
		if (subPropertyName.Length == 0)
		{
			return existingValue;
		}

		if ((subPropertyName.Equals("M11", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_11", StringComparison.Ordinal)))
		{
			return existingValue.M11;
		}
		else if ((subPropertyName.Equals("M12", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_12", StringComparison.Ordinal)))
		{
			return existingValue.M12;
		}
		else if ((subPropertyName.Equals("M21", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_21", StringComparison.Ordinal)))
		{
			return existingValue.M21;
		}
		else if ((subPropertyName.Equals("M22", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_22", StringComparison.Ordinal)))
		{
			return existingValue.M22;
		}
		else if ((subPropertyName.Equals("M31", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_31", StringComparison.Ordinal)))
		{
			return existingValue.M31;
		}
		else if ((subPropertyName.Equals("M32", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_32", StringComparison.Ordinal)))
		{
			return existingValue.M32;
		}
		else
		{
			throw new Exception($"Cannot update Matrix3x2 with a sub-property named '{subPropertyName}'.");
		}
	}

	internal static object GetMatrix4x4(string subPropertyName, Matrix4x4 existingValue)
	{
		if (subPropertyName.Length == 0)
		{
			return existingValue;
		}

		if ((subPropertyName.Equals("M11", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_11", StringComparison.Ordinal)))
		{
			return existingValue.M11;
		}
		else if ((subPropertyName.Equals("M12", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_12", StringComparison.Ordinal)))
		{
			return existingValue.M12;
		}
		else if ((subPropertyName.Equals("M13", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_13", StringComparison.Ordinal)))
		{
			return existingValue.M13;
		}
		else if ((subPropertyName.Equals("M14", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_14", StringComparison.Ordinal)))
		{
			return existingValue.M14;
		}
		else if ((subPropertyName.Equals("M21", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_21", StringComparison.Ordinal)))
		{
			return existingValue.M21;
		}
		else if ((subPropertyName.Equals("M22", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_22", StringComparison.Ordinal)))
		{
			return existingValue.M22;
		}
		else if ((subPropertyName.Equals("M23", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_23", StringComparison.Ordinal)))
		{
			return existingValue.M23;
		}
		else if ((subPropertyName.Equals("M24", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_24", StringComparison.Ordinal)))
		{
			return existingValue.M24;
		}
		else if ((subPropertyName.Equals("M31", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_31", StringComparison.Ordinal)))
		{
			return existingValue.M31;
		}
		else if ((subPropertyName.Equals("M32", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_32", StringComparison.Ordinal)))
		{
			return existingValue.M32;
		}
		else if ((subPropertyName.Equals("M33", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_33", StringComparison.Ordinal)))
		{
			return existingValue.M33;
		}
		else if ((subPropertyName.Equals("M34", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_34", StringComparison.Ordinal)))
		{
			return existingValue.M34;
		}
		else if ((subPropertyName.Equals("M41", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_41", StringComparison.Ordinal)))
		{
			return existingValue.M41;
		}
		else if ((subPropertyName.Equals("M42", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_42", StringComparison.Ordinal)))
		{
			return existingValue.M42;
		}
		else if ((subPropertyName.Equals("M43", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_43", StringComparison.Ordinal)))
		{
			return existingValue.M43;
		}
		else if ((subPropertyName.Equals("M44", StringComparison.OrdinalIgnoreCase) || subPropertyName.Equals("_44", StringComparison.Ordinal)))
		{
			return existingValue.M44;
		}
		else
		{
			throw new Exception($"Cannot update Matrix3x2 with a sub-property named '{subPropertyName}'.");
		}
	}

	internal static object GetQuaternion(string subPropertyName, Quaternion existingValue)
	{
		if (subPropertyName.Length == 0)
		{
			return existingValue;
		}

		if (subPropertyName.Equals("X", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.X;
		}
		else if (subPropertyName.Equals("Y", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.Y;
		}
		else if (subPropertyName.Equals("Z", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.Z;
		}
		else if (subPropertyName.Equals("W", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.W;
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}
	}

	internal static object GetVector2(string subPropertyName, Vector2 existingValue)
	{
		if (subPropertyName.Length == 0)
		{
			return existingValue;
		}

		if (subPropertyName.Equals("X", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.X;
		}
		else if (subPropertyName.Equals("Y", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.Y;
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}
	}

	internal static object GetVector3(string subPropertyName, Vector3 existingValue)
	{
		if (subPropertyName.Length == 0)
		{
			return existingValue;
		}

		if (subPropertyName.Equals("X", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.X;
		}
		else if (subPropertyName.Equals("Y", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.Y;
		}
		else if (subPropertyName.Equals("Z", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.Z;
		}
		else if (subPropertyName.Equals("XY", StringComparison.OrdinalIgnoreCase))
		{
			return new Vector2(existingValue.X, existingValue.Y);
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}
	}

	internal static object GetVector4(string subPropertyName, Vector4 existingValue)
	{
		if (subPropertyName.Length == 0)
		{
			return existingValue;
		}

		if (subPropertyName.Equals("X", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.X;
		}
		else if (subPropertyName.Equals("Y", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.Y;
		}
		else if (subPropertyName.Equals("Z", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.Z;
		}
		else if (subPropertyName.Equals("W", StringComparison.OrdinalIgnoreCase))
		{
			return existingValue.W;
		}
		else
		{
			throw new Exception($"Cannot update color with a sub-property named '{subPropertyName}'.");
		}
	}

	internal static void TryUpdateFromProperties(CompositionPropertySet? properties, ReadOnlySpan<char> propertyName, ReadOnlySpan<char> subPropertyName, object? propertyValue)
	{
		if (properties is not null)
		{
			var propertyNameString = propertyName.ToString();
			if (properties.TryGetBoolean(propertyNameString, out _) == CompositionGetValueStatus.Succeeded)
			{
				properties.SetValueFromAnimation(propertyNameString, ValidateValue<bool>(propertyValue));
			}
			else if (properties.TryGetColor(propertyNameString, out var color) == CompositionGetValueStatus.Succeeded)
			{
				properties.SetValueFromAnimation(propertyNameString, UpdateColor(subPropertyName, color, propertyValue));
			}
			else if (properties.TryGetMatrix3x2(propertyNameString, out var matrix3x2) == CompositionGetValueStatus.Succeeded)
			{
				properties.SetValueFromAnimation(propertyNameString, UpdateMatrix3x2(subPropertyName, matrix3x2, propertyValue));
			}
			else if (properties.TryGetMatrix4x4(propertyNameString, out var matrix4x4) == CompositionGetValueStatus.Succeeded)
			{
				properties.SetValueFromAnimation(propertyNameString, UpdateMatrix4x4(subPropertyName, matrix4x4, propertyValue));
			}
			else if (properties.TryGetQuaternion(propertyNameString, out var quaternion) == CompositionGetValueStatus.Succeeded)
			{
				properties.SetValueFromAnimation(propertyNameString, UpdateQuaternion(subPropertyName, quaternion, propertyValue));
			}
			else if (properties.TryGetScalar(propertyNameString, out _) == CompositionGetValueStatus.Succeeded)
			{
				properties.SetValueFromAnimation(propertyNameString, ValidateValue<float>(propertyValue));
			}
			else if (properties.TryGetVector2(propertyNameString, out var vector2) == CompositionGetValueStatus.Succeeded)
			{
				properties.SetValueFromAnimation(propertyNameString, UpdateVector2(subPropertyName, vector2, propertyValue));
			}
			else if (properties.TryGetVector3(propertyNameString, out var vector3) == CompositionGetValueStatus.Succeeded)
			{
				properties.SetValueFromAnimation(propertyNameString, UpdateVector3(subPropertyName, vector3, propertyValue));
			}
			else if (properties.TryGetVector4(propertyNameString, out var vector4) == CompositionGetValueStatus.Succeeded)
			{
				properties.SetValueFromAnimation(propertyNameString, UpdateVector4(subPropertyName, vector4, propertyValue));
			}
			else
			{
				throw new Exception($"Unable to set property '{propertyName}'");
			}
		}
		else
		{
			throw new Exception($"Unable to set property '{propertyName}'");
		}
	}

	internal static object TryGetFromProperties(CompositionPropertySet? properties, string propertyName, string subPropertyName)
	{
		if (properties?.TryGetValueNonGeneric(propertyName, out var value) == true)
		{
			return subPropertyName.Length == 0 ? value : GetSubProperty(subPropertyName, value);
		}

		throw new Exception($"Unable to get property '{propertyName}'.");
	}

	internal static object GetSubProperty(string subPropertyName, object value)
	{
		if (value is Vector2 vector2)
		{
			return GetVector2(subPropertyName, vector2);
		}
		else if (value is Vector3 vector3)
		{
			return GetVector3(subPropertyName, vector3);
		}
		else if (value is Vector4 vector4)
		{
			return GetVector4(subPropertyName, vector4);
		}
		else if (value is Color color)
		{
			return GetColor(subPropertyName, color);
		}
		else if (value is Quaternion quaternion)
		{
			return GetQuaternion(subPropertyName, quaternion);
		}
		else if (value is Matrix3x2 matrix3x2)
		{
			return GetMatrix3x2(subPropertyName, matrix3x2);
		}
		else if (value is Matrix4x4 matrix4x4)
		{
			return GetMatrix4x4(subPropertyName, matrix4x4);
		}

		throw new ArgumentException($"Cannot find property '{subPropertyName}' on object of type '{value?.GetType()}'.");
	}
}
