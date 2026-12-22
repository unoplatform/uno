using System;
using System.Numerics;

namespace Microsoft.UI.Composition;

internal sealed class AnimationUnaryExpressionSyntax : AnimationExpressionSyntax
{
	private readonly ExpressionAnimationToken _operatorToken;
	private readonly AnimationExpressionSyntax _operand;

	public AnimationUnaryExpressionSyntax(ExpressionAnimationToken operatorToken, AnimationExpressionSyntax operand)
	{
		_operatorToken = operatorToken;
		_operand = operand;
	}

	public override object Evaluate(CompositionAnimation expressionAnimation)
	{
		var value = _operand.Evaluate(expressionAnimation);
		if (_operatorToken.Kind == ExpressionAnimationTokenKind.PlusToken)
		{
			return value;
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.MinusToken)
		{
			return value switch
			{
				decimal valueDecimal => -valueDecimal,
				float valueFloat => -valueFloat,
				double valueDouble => -valueDouble,
				long valueLong => -valueLong,
				int valueInt => -valueInt,
				short valueShort => -valueShort,
				byte valueByte => -valueByte,
				Vector2 valueVector2 => -valueVector2,
				Vector3 valueVector3 => -valueVector3,
				Vector4 valueVector4 => -valueVector4,
				Quaternion valueQuaternion => -valueQuaternion,
				Matrix3x2 valueMatrix => -valueMatrix,
				Matrix4x4 valueMatrix => -valueMatrix,
				_ => throw new ArgumentException($"Unable to evaluate unary minus expression for type '{value.GetType()}'."),
			};
		}

		if (_operatorToken.Kind == ExpressionAnimationTokenKind.ExclamationToken)
		{
			return value is bool valueBool
				? !valueBool
				: throw new ArgumentException($"Unable to evaluate unary not expression for type '{value.GetType()}'.");
		}

		throw new ArgumentException($"Unable to evaluate unary expression for operator: '{_operatorToken.Kind}'.");
	}
}
