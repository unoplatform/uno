using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;

namespace Microsoft.UI.Composition;

internal class AnimationFunctionCallSyntax : AnimationExpressionSyntax
{
	private AnimationExpressionSyntax _identifierOrMemberAccess;
	private ImmutableArray<AnimationExpressionSyntax> _arguments;

	// The function is resolved once: an expression is evaluated every time one of its references changes.
	private IAnimationFunctionSpecification _specification;

	private static ImmutableArray<IAnimationFunctionSpecification> _specifications = ImmutableArray.Create<IAnimationFunctionSpecification>(
		Vector2FloatFloatFunctionSpecification.Instance,
		Vector3FloatFloatFloatFunctionSpecification.Instance,
		Vector4FloatFloatFloatFloatFunctionSpecification.Instance,
		PowFloatFloatFunctionSpecification.Instance,
		SquareFloatFunctionSpecification.Instance,
		ColorRgbFunctionSpecification.Instance,

		// Scalar math
		SqrtFloatFunctionSpecification.Instance,
		SinFloatFunctionSpecification.Instance,
		CosFloatFunctionSpecification.Instance,
		TanFloatFunctionSpecification.Instance,
		AsinFloatFunctionSpecification.Instance,
		AcosFloatFunctionSpecification.Instance,
		AtanFloatFunctionSpecification.Instance,
		CeilFloatFunctionSpecification.Instance,
		FloorFloatFunctionSpecification.Instance,
		RoundFloatFunctionSpecification.Instance,
		ModFloatFloatFunctionSpecification.Instance,
		LogFloatFunctionSpecification.Instance,
		Log10FloatFunctionSpecification.Instance,
		ExpFloatFunctionSpecification.Instance,

		// Matrix3x2 factories
		Matrix3x2FunctionSpecification.Instance,
		Matrix3x2CreateFromScaleVector2FunctionSpecification.Instance,
		Matrix3x2CreateScaleVector2FunctionSpecification.Instance,
		Matrix3x2CreateFromTranslationVector2FunctionSpecification.Instance,
		Matrix3x2CreateTranslationVector2FunctionSpecification.Instance,
		Matrix3x2CreateRotationFloatFunctionSpecification.Instance,
		Matrix3x2CreateSkewFloatFloatVector2FunctionSpecification.Instance,

		// Matrix4x4 factories
		Matrix4x4FunctionSpecification.Instance,
		Matrix4x4CreateFromScaleVector3FunctionSpecification.Instance,
		Matrix4x4CreateScaleVector3FunctionSpecification.Instance,
		Matrix4x4CreateFromTranslationVector3FunctionSpecification.Instance,
		Matrix4x4CreateTranslationVector3FunctionSpecification.Instance,
		Matrix4x4CreateFromAxisAngleVector3FloatFunctionSpecification.Instance,

		// Quaternion factories
		QuaternionCreateFromAxisAngleVector3FloatFunctionSpecification.Instance
	).AddRange(AnimationFunctions.All);

	public AnimationFunctionCallSyntax(AnimationExpressionSyntax identifierOrMemberAccess, ImmutableArray<AnimationExpressionSyntax> arguments)
	{
		_identifierOrMemberAccess = identifierOrMemberAccess;
		_arguments = arguments;
	}

	public override object Evaluate(CompositionAnimation expressionAnimation)
	{
		if (_specification is not null)
		{
			return EvaluateSpecification(_specification, expressionAnimation);
		}

		if (_identifierOrMemberAccess is AnimationIdentifierNameSyntax identifier)
		{
			return EvaluateFromIdentifier(identifier, expressionAnimation);
		}
		else if (_identifierOrMemberAccess is AnimationMemberAccessExpressionSyntax memberAccess)
		{
			return EvaluateFromMemberAccess(memberAccess, expressionAnimation);
		}

		throw new InvalidOperationException($"Unexpected type '{_identifierOrMemberAccess.GetType()}'");
	}

	private object EvaluateSpecification(IAnimationFunctionSpecification specification, CompositionAnimation expressionAnimation)
	{
		if (_arguments.Length != specification.ParametersLength)
		{
			string call = specification.ClassName is null ? specification.MethodName : $"{specification.ClassName}.{specification.MethodName}";
			throw new ArgumentException($"A call to '{call}' should have '{specification.ParametersLength}' argument(s). Found '{_arguments.Length}' argument(s).");
		}

		var arguments = new object[_arguments.Length];
		for (var i = 0; i < arguments.Length; i++)
		{
			arguments[i] = _arguments[i].Evaluate(expressionAnimation);
		}

		return specification.Evaluate(arguments);
	}

	private object EvaluateFromIdentifier(AnimationIdentifierNameSyntax identifier, CompositionAnimation expressionAnimation)
	{
		var name = (string)identifier.Identifier.Value;
		foreach (var specification in _specifications)
		{
			if (specification.ClassName is null &&
				// WinUI appears to be case-insensitive.
				// Actually, their usage of ExpressionAnimation in RefreshContainer uses `min` instead of `Min`
				specification.MethodName.Equals(name, StringComparison.OrdinalIgnoreCase) &&
				specification.ParametersLength == _arguments.Length)
			{
				_specification = specification;
				return EvaluateSpecification(specification, expressionAnimation);
			}
		}

		throw new NotSupportedException($"Unsupported function call '{name}' with argument length '{_arguments.Length}'.");
	}

	private object EvaluateFromMemberAccess(AnimationMemberAccessExpressionSyntax memberAccess, CompositionAnimation expressionAnimation)
	{
		// From https://learn.microsoft.com/en-us/uwp/api/windows.ui.composition.expressionanimation?view=winrt-22621
		// Supported calls with member access syntax are:
		// Matrix3x2.CreateFromScale(Vector2 scale)
		// Matrix3x2.CreateFromTranslation(Vector2 translation)
		// Matrix3x2.CreateSkew(Float x, Float y, Vector2 centerpoint)
		// Matrix3x2.CreateRotation(Float radians)
		// Matrix3x2.CreateTranslation(Vector2 translation)
		// Matrix3x2.CreateScale(Vector2 scale)
		// Matrix4x4.CreateFromScale(Vector3 scale)
		// Matrix4x4.CreateFromTranslation(Vector3 translation)
		// Matrix4x4.CreateTranslation(Vector3 translation)
		// Matrix4x4.CreateScale(Vector3 scale)
		// Matrix4x4.CreateFromAxisAngle(Vector3 axis, Float angle)
		// Quaternion.CreateFromAxisAngle(Vector3 axis, Scalar angle)
		if (memberAccess.Expression is not AnimationIdentifierNameSyntax identifier)
		{
			throw new ArgumentException("A function call throw member access should have the member access expression as an identifier.");
		}

		var className = (string)identifier.Identifier.Value;
		var methodName = (string)memberAccess.Identifier.Value;

		foreach (var specification in _specifications)
		{
			if (specification.ClassName?.Equals(className, StringComparison.OrdinalIgnoreCase) == true &&
				specification.MethodName.Equals(methodName, StringComparison.OrdinalIgnoreCase) &&
				specification.ParametersLength == _arguments.Length)
			{
				_specification = specification;
				return EvaluateSpecification(specification, expressionAnimation);
			}
		}

		throw new NotSupportedException($"Unsupported function call '{className}.{methodName}' with argument length '{_arguments.Length}'.");
	}
}
