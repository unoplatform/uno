using System;
using System.Numerics;

namespace Microsoft.UI.Composition;

internal class AnimationBinaryExpressionSyntax : AnimationExpressionSyntax
{
	private readonly AnimationExpressionSyntax _left;
	private readonly ExpressionAnimationToken _operatorToken;
	private readonly AnimationExpressionSyntax _right;

	public AnimationBinaryExpressionSyntax(AnimationExpressionSyntax left, ExpressionAnimationToken operatorToken, AnimationExpressionSyntax right)
	{
		_left = left;
		_operatorToken = operatorToken;
		_right = right;
	}

	public override object Evaluate(CompositionAnimation expressionAnimation)
	{
		var leftValue = _left.Evaluate(expressionAnimation);
		if (_operatorToken.Kind is ExpressionAnimationTokenKind.AmpersandAmpersandToken or ExpressionAnimationTokenKind.PipePipeToken)
		{
			// As in C#, the right side is only evaluated when it decides the result.
			return AsBool(leftValue) == (_operatorToken.Kind is ExpressionAnimationTokenKind.PipePipeToken)
				? leftValue
				: AsBool(_right.Evaluate(expressionAnimation));
		}

		var rightValue = _right.Evaluate(expressionAnimation);
		if (_operatorToken.Kind == ExpressionAnimationTokenKind.PlusToken)
		{
			return (leftValue, rightValue) switch
			{
				(float leftFloat, float rightFloat) => leftFloat + rightFloat,
				(byte leftByte, byte rightByte) => leftByte + rightByte,
				(int leftInt, int rightInt) => leftInt + rightInt,
				(int leftInt, float rightFloat) => leftInt + rightFloat,
				(float leftFloat, int rightInt) => leftFloat + rightInt,
				(Vector3 leftVector3, Vector3 rightVector3) => leftVector3 + rightVector3,
				(Vector2 leftVector2, Vector2 rightVector2) => leftVector2 + rightVector2,
				(Vector4 leftVector4, Vector4 rightVector4) => leftVector4 + rightVector4,
				(Quaternion leftQuaternion, Quaternion rightQuaternion) => leftQuaternion + rightQuaternion,
				(Matrix3x2 leftMatrix, Matrix3x2 rightMatrix) => leftMatrix + rightMatrix,
				(Matrix4x4 leftMatrix, Matrix4x4 rightMatrix) => leftMatrix + rightMatrix,
				_ => throw new ArgumentException($"Cannot evaluate binary + between types '{leftValue.GetType()}' and '{rightValue.GetType()}'.")
			};
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.MinusToken)
		{
			return (leftValue, rightValue) switch
			{
				(float leftFloat, float rightFloat) => leftFloat - rightFloat,
				(byte leftByte, byte rightByte) => leftByte - rightByte,
				(int leftInt, int rightInt) => leftInt - rightInt,
				(int leftInt, float rightFloat) => leftInt - rightFloat,
				(float leftFloat, int rightInt) => leftFloat - rightInt,
				(Vector3 leftVector3, Vector3 rightVector3) => leftVector3 - rightVector3,
				(Vector2 leftVector2, Vector2 rightVector2) => leftVector2 - rightVector2,
				(Vector4 leftVector4, Vector4 rightVector4) => leftVector4 - rightVector4,
				(Quaternion leftQuaternion, Quaternion rightQuaternion) => leftQuaternion - rightQuaternion,
				(Matrix3x2 leftMatrix, Matrix3x2 rightMatrix) => leftMatrix - rightMatrix,
				(Matrix4x4 leftMatrix, Matrix4x4 rightMatrix) => leftMatrix - rightMatrix,
				_ => throw new ArgumentException($"Cannot evaluate binary - between types '{leftValue.GetType()}' and '{rightValue.GetType()}'.")
			};
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.MultiplyToken)
		{
			return (leftValue, rightValue) switch
			{
				(float leftFloat, float rightFloat) => leftFloat * rightFloat,
				(byte leftByte, byte rightByte) => leftByte * rightByte,
				(short leftShort, short rightShort) => leftShort * rightShort,
				(int leftInt, int rightInt) => leftInt * rightInt,
				(int leftInt, float rightFloat) => leftInt * rightFloat,
				(float leftFloat, int rightInt) => leftFloat * rightInt,
				(Vector3 leftVector3, Vector3 rightVector3) => leftVector3 * rightVector3,
				(Vector2 leftVector2, Vector2 rightVector2) => leftVector2 * rightVector2,
				(float leftFloat, Vector2 rightVector2) => leftFloat * rightVector2,
				(Vector2 leftVector2, float rightFloat) => leftVector2 * rightFloat,
				(int leftInt, Vector2 rightVector2) => (float)leftInt * rightVector2,
				(Vector2 leftVector2, int rightInt) => leftVector2 * (float)rightInt,
				(float leftFloat, Vector3 rightVector3) => leftFloat * rightVector3,
				(Vector3 leftVector3, float rightFloat) => leftVector3 * rightFloat,
				(Vector4 leftVector4, Vector4 rightVector4) => leftVector4 * rightVector4,
				(float leftFloat, Vector4 rightVector4) => leftFloat * rightVector4,
				(Vector4 leftVector4, float rightFloat) => leftVector4 * rightFloat,
				(Quaternion leftQuaternion, Quaternion rightQuaternion) => leftQuaternion * rightQuaternion,
				(Quaternion leftQuaternion, float rightFloat) => leftQuaternion * rightFloat,
				(Matrix3x2 leftMatrix, Matrix3x2 rightMatrix) => leftMatrix * rightMatrix,
				(Matrix3x2 leftMatrix, float rightFloat) => leftMatrix * rightFloat,
				(Matrix4x4 leftMatrix, Matrix4x4 rightMatrix) => leftMatrix * rightMatrix,
				(Matrix4x4 leftMatrix, float rightFloat) => leftMatrix * rightFloat,
				_ => throw new ArgumentException($"Cannot evaluate binary * between types '{leftValue.GetType()}' and '{rightValue.GetType()}'.")
			};
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.DivisionToken)
		{
			return (leftValue, rightValue) switch
			{
				(float leftFloat, float rightFloat) => leftFloat / rightFloat,
				(byte leftByte, byte rightByte) => leftByte / rightByte,
				(short leftShort, short rightShort) => leftShort / rightShort,
				(int leftInt, int rightInt) => leftInt / rightInt,
				(int leftInt, float rightFloat) => leftInt / rightFloat,
				(float leftFloat, int rightInt) => leftFloat / rightInt,
				(Vector3 leftVector3, Vector3 rightVector3) => leftVector3 / rightVector3,
				(Vector2 leftVector2, Vector2 rightVector2) => leftVector2 / rightVector2,
				(Vector4 leftVector4, Vector4 rightVector4) => leftVector4 / rightVector4,
				(Vector2 leftVector2, float rightFloat) => leftVector2 / rightFloat,
				(Vector3 leftVector3, float rightFloat) => leftVector3 / rightFloat,
				(Vector4 leftVector4, float rightFloat) => leftVector4 / rightFloat,
				_ => throw new ArgumentException($"Cannot evaluate binary / between types '{leftValue.GetType()}' and '{rightValue.GetType()}'.")
			};
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.ModuloToken)
		{
			return (leftValue, rightValue) switch
			{
				(float leftFloat, float rightFloat) => leftFloat % rightFloat,
				(int leftInt, int rightInt) => leftInt % rightInt,
				(int leftInt, float rightFloat) => leftInt % rightFloat,
				(float leftFloat, int rightInt) => leftFloat % rightInt,
				_ => throw new ArgumentException($"Cannot evaluate binary % between types '{leftValue.GetType()}' and '{rightValue.GetType()}'.")
			};
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.EqualsEqualsToken)
		{
			return AreEqual(leftValue, rightValue);
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.ExclamationEqualsToken)
		{
			return !AreEqual(leftValue, rightValue);
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.GreaterThanToken)
		{
			return (leftValue, rightValue) switch
			{
				(float leftFloat, float rightFloat) => leftFloat > rightFloat,
				(byte leftByte, byte rightByte) => leftByte > rightByte,
				(short leftShort, short rightShort) => leftShort > rightShort,
				(int leftInt, int rightInt) => leftInt > rightInt,
				(int leftInt, float rightFloat) => leftInt > rightFloat,
				(float leftFloat, int rightInt) => leftFloat > rightInt,
				_ => throw new ArgumentException($"Cannot evaluate binary > between types '{leftValue.GetType()}' and '{rightValue.GetType()}'.")
			};
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.GreaterThanEqualsToken)
		{
			return (leftValue, rightValue) switch
			{
				(float leftFloat, float rightFloat) => leftFloat >= rightFloat,
				(byte leftByte, byte rightByte) => leftByte >= rightByte,
				(short leftShort, short rightShort) => leftShort >= rightShort,
				(int leftInt, int rightInt) => leftInt >= rightInt,
				(int leftInt, float rightFloat) => leftInt >= rightFloat,
				(float leftFloat, int rightInt) => leftFloat >= rightInt,
				_ => throw new ArgumentException($"Cannot evaluate binary >= between types '{leftValue.GetType()}' and '{rightValue.GetType()}'.")
			};
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.LessThanToken)
		{
			return (leftValue, rightValue) switch
			{
				(float leftFloat, float rightFloat) => leftFloat < rightFloat,
				(byte leftByte, byte rightByte) => leftByte < rightByte,
				(short leftShort, short rightShort) => leftShort < rightShort,
				(int leftInt, int rightInt) => leftInt < rightInt,
				(int leftInt, float rightFloat) => leftInt < rightFloat,
				(float leftFloat, int rightInt) => leftFloat < rightInt,
				_ => throw new ArgumentException($"Cannot evaluate binary < between types '{leftValue.GetType()}' and '{rightValue.GetType()}'.")
			};
		}
		else if (_operatorToken.Kind == ExpressionAnimationTokenKind.LessThanEqualsToken)
		{
			return (leftValue, rightValue) switch
			{
				(float leftFloat, float rightFloat) => leftFloat <= rightFloat,
				(byte leftByte, byte rightByte) => leftByte <= rightByte,
				(short leftShort, short rightShort) => leftShort <= rightShort,
				(int leftInt, int rightInt) => leftInt <= rightInt,
				(int leftInt, float rightFloat) => leftInt <= rightFloat,
				(float leftFloat, int rightInt) => leftFloat <= rightInt,
				_ => throw new ArgumentException($"Cannot evaluate binary <= between types '{leftValue.GetType()}' and '{rightValue.GetType()}'.")
			};
		}

		throw new ArgumentException($"Unable to binary expression for operator '{_operatorToken.Kind}'.");
	}

	private bool AsBool(object value)
		=> value is bool result ? result : throw new ArgumentException($"Cannot evaluate '{_operatorToken.Kind}' on type '{value.GetType()}'. It needs bool values.");

	private static bool AreEqual(object left, object right)
		=> (left, right) switch
		{
			(float leftFloat, float rightFloat) => leftFloat == rightFloat,
			(int leftInt, float rightFloat) => leftInt == rightFloat,
			(float leftFloat, int rightInt) => leftFloat == rightInt,
			_ when left.GetType() == right.GetType() => left.Equals(right),
			_ => throw new ArgumentException($"Cannot compare types '{left.GetType()}' and '{right.GetType()}'.")
		};
}
