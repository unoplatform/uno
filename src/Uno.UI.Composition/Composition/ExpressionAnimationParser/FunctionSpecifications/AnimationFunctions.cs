#nullable enable

using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Windows.UI;

namespace Microsoft.UI.Composition;

/// <summary>Expression functions that are one line each, most of them overloaded by the type of their arguments.</summary>
internal static class AnimationFunctions
{
	public static ImmutableArray<IAnimationFunctionSpecification> All { get; } = ImmutableArray.Create<IAnimationFunctionSpecification>(
		new Function("Abs", 1, static p => p[0] switch
		{
			Vector2 v => Vector2.Abs(v),
			Vector3 v => Vector3.Abs(v),
			Vector4 v => Vector4.Abs(v),
			_ => MathF.Abs(Scalar(p[0])),
		}),
		new Function("Min", 2, static p => (p[0], p[1]) switch
		{
			(Vector2 a, Vector2 b) => Vector2.Min(a, b),
			(Vector3 a, Vector3 b) => Vector3.Min(a, b),
			(Vector4 a, Vector4 b) => Vector4.Min(a, b),
			_ => MathF.Min(Scalar(p[0]), Scalar(p[1])),
		}),
		new Function("Max", 2, static p => (p[0], p[1]) switch
		{
			(Vector2 a, Vector2 b) => Vector2.Max(a, b),
			(Vector3 a, Vector3 b) => Vector3.Max(a, b),
			(Vector4 a, Vector4 b) => Vector4.Max(a, b),
			_ => MathF.Max(Scalar(p[0]), Scalar(p[1])),
		}),
		new Function("Clamp", 3, static p => (p[0], p[1], p[2]) switch
		{
			(Vector2 v, Vector2 min, Vector2 max) => Vector2.Clamp(v, min, max),
			(Vector3 v, Vector3 min, Vector3 max) => Vector3.Clamp(v, min, max),
			(Vector4 v, Vector4 min, Vector4 max) => Vector4.Clamp(v, min, max),
			// Unlike Math.Clamp, this accepts a minimum above the maximum.
			_ => MathF.Min(MathF.Max(Scalar(p[0]), Scalar(p[1])), Scalar(p[2])),
		}),
		new Function("Lerp", 3, static p => (p[0], p[1]) switch
		{
			(Vector2 a, Vector2 b) => Vector2.Lerp(a, b, Scalar(p[2])),
			(Vector3 a, Vector3 b) => Vector3.Lerp(a, b, Scalar(p[2])),
			(Vector4 a, Vector4 b) => Vector4.Lerp(a, b, Scalar(p[2])),
			_ => Scalar(p[0]) + (Scalar(p[1]) - Scalar(p[0])) * Scalar(p[2]),
		}),

		// Scalars
		new Function("Ln", 1, static p => MathF.Log(Scalar(p[0]))),
		new Function("ToDegrees", 1, static p => Scalar(p[0]) * (180 / MathF.PI)),
		new Function("ToRadians", 1, static p => Scalar(p[0]) * (MathF.PI / 180)),

		// Vectors
		new Function("Length", 1, static p => p[0] switch
		{
			Vector2 v => v.Length(),
			Vector3 v => v.Length(),
			Vector4 v => v.Length(),
			Quaternion q => q.Length(),
			_ => null,
		}),
		new Function("LengthSquared", 1, static p => p[0] switch
		{
			Vector2 v => v.LengthSquared(),
			Vector3 v => v.LengthSquared(),
			Vector4 v => v.LengthSquared(),
			Quaternion q => q.LengthSquared(),
			_ => null,
		}),
		new Function("Distance", 2, static p => (p[0], p[1]) switch
		{
			(Vector2 a, Vector2 b) => Vector2.Distance(a, b),
			(Vector3 a, Vector3 b) => Vector3.Distance(a, b),
			(Vector4 a, Vector4 b) => Vector4.Distance(a, b),
			_ => null,
		}),
		new Function("DistanceSquared", 2, static p => (p[0], p[1]) switch
		{
			(Vector2 a, Vector2 b) => Vector2.DistanceSquared(a, b),
			(Vector3 a, Vector3 b) => Vector3.DistanceSquared(a, b),
			(Vector4 a, Vector4 b) => Vector4.DistanceSquared(a, b),
			_ => null,
		}),
		new Function("Normalize", 1, static p => p[0] switch
		{
			Vector2 v => Vector2.Normalize(v),
			Vector3 v => Vector3.Normalize(v),
			Vector4 v => Vector4.Normalize(v),
			Quaternion q => Quaternion.Normalize(q),
			_ => null,
		}),
		new Function("Transform", 2, static p => (p[0], p[1]) switch
		{
			(Vector2 v, Matrix3x2 m) => Vector2.Transform(v, m),
			(Vector4 v, Matrix4x4 m) => Vector4.Transform(v, m),
			_ => null,
		}),
		new Function("Scale", 2, static p => p[0] switch
		{
			Vector2 v => v * Scalar(p[1]),
			Vector3 v => v * Scalar(p[1]),
			Vector4 v => v * Scalar(p[1]),
			Matrix3x2 m => m * Scalar(p[1]),
			Matrix4x4 m => m * Scalar(p[1]),
			_ => null,
		}),

		// Matrices
		new Function("Inverse", 1, static p => p[0] switch
		{
			Matrix3x2 m => Matrix3x2.Invert(m, out var inverse) ? inverse : default,
			Matrix4x4 m => Matrix4x4.Invert(m, out var inverse) ? inverse : default,
			_ => null,
		}),
		new Function("Matrix4x4", 1, static p => p[0] is Matrix3x2 m ? new Matrix4x4(m) : null),

		// Quaternions
		new Function("Quaternion", 4, static p => new Quaternion(Scalar(p[0]), Scalar(p[1]), Scalar(p[2]), Scalar(p[3]))),
		new Function("Slerp", 3, static p => (p[0], p[1]) is (Quaternion a, Quaternion b) ? Quaternion.Slerp(a, b, Scalar(p[2])) : null),
		new Function("Concatenate", 2, static p => (p[0], p[1]) is (Quaternion a, Quaternion b) ? Quaternion.Concatenate(a, b) : null),

		// Colors
		new Function("ColorLerp", 3, LerpHsl),
		new Function("ColorLerpRGB", 3, static p => (p[0], p[1]) is (Color a, Color b) ? ColorKeyFrameAnimation.LerpRgb(a, b, Scalar(p[2])) : null),
		new Function("ColorLerpHSL", 3, LerpHsl),
		new Function("ColorHsl", 3, static p => ColorKeyFrameAnimation.FromHsl(255, Scalar(p[0]) * (180 / MathF.PI), Scalar(p[1]), Scalar(p[2]))));

	private static object? LerpHsl(object[] p)
		=> (p[0], p[1]) is (Color a, Color b) ? ColorKeyFrameAnimation.LerpHsl(a, b, Scalar(p[2]), shortestArc: false) : null;

	private static float Scalar(object value) => value is float scalar ? scalar : Convert.ToSingle(value, CultureInfo.InvariantCulture);

	/// <param name="evaluate">Returns null when there is no overload for the arguments.</param>
	private sealed class Function(string name, int parametersLength, Func<object[], object?> evaluate) : IAnimationFunctionSpecification
	{
		public int ParametersLength => parametersLength;

		public string MethodName => name;

		public string? ClassName => null;

		public object Evaluate(params object[] parameters)
			=> evaluate(parameters) ?? throw new ArgumentException($"There is no '{name}' for arguments of type '{string.Join("', '", Array.ConvertAll(parameters, p => p.GetType().Name))}'.");
	}
}
