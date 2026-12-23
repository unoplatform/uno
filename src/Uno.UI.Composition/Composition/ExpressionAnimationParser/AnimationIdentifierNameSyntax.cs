#nullable enable

using System;

namespace Microsoft.UI.Composition;

internal class AnimationIdentifierNameSyntax : AnimationExpressionSyntax
{
	private object? _result;
	private CompositionAnimation? _expressionAnimation;

	public ExpressionAnimationToken Identifier { get; }

	public AnimationIdentifierNameSyntax(ExpressionAnimationToken identifier)
	{
		Identifier = identifier;
	}

	public override object Evaluate(CompositionAnimation expressionAnimation)
	{
		if (_expressionAnimation is not null)
		{
			return _result!;
		}

		_expressionAnimation = expressionAnimation;

		var identifierValue = (string)Identifier.Value!;

		if (expressionAnimation.ReferenceParameters.TryGetValue(identifierValue, out var value))
		{
			_result = value;
		}
		else if (expressionAnimation.ScalarParameters.TryGetValue(identifierValue, out var scalarValue))
		{
			_result = scalarValue;
		}
		else if (expressionAnimation.Vector2Parameters.TryGetValue(identifierValue, out var vector2))
		{
			_result = vector2;
		}
		else if (expressionAnimation.Vector3Parameters.TryGetValue(identifierValue, out var vector3))
		{
			_result = vector3;
		}
		else if (identifierValue.Equals("Pi", StringComparison.OrdinalIgnoreCase))
		{
			_result = (float)Math.PI;
		}
		else if (identifierValue.Equals("True", StringComparison.OrdinalIgnoreCase))
		{
			_result = true;
		}
		else if (identifierValue.Equals("False", StringComparison.OrdinalIgnoreCase))
		{
			_result = false;
		}
		else if (identifierValue.Equals("this", StringComparison.OrdinalIgnoreCase))
		{
			// 'this.Target' (and friends) resolve against the animation itself.
			_result = expressionAnimation;
		}
		else
		{
			throw new ArgumentException($"Unrecognized identifier '{Identifier.Value}'.");
		}

		return _result;
	}
}
