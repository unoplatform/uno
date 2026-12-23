using System;
using System.Numerics;

using static Microsoft.UI.Composition.SubPropertyHelpers;

namespace Microsoft.UI.Composition;

internal class AnimationMemberAccessExpressionSyntax : AnimationExpressionSyntax
{
	private CompositionObject _source;

	public AnimationMemberAccessExpressionSyntax(AnimationExpressionSyntax expression, ExpressionAnimationToken identifier)
	{
		Expression = expression;
		Identifier = identifier;
	}

	public AnimationExpressionSyntax Expression { get; }
	public ExpressionAnimationToken Identifier { get; }

	public override object Evaluate(CompositionAnimation expressionAnimation)
	{
		var leftValue = Expression.Evaluate(expressionAnimation);
		var propertyName = (string)Identifier.Value;
		if (leftValue is CompositionAnimation animation && propertyName.Equals("Target", StringComparison.OrdinalIgnoreCase))
		{
			// 'this.Target' is the object the animation is running on.
			return animation.AnimationTargetObject
				?? throw new ArgumentException("Cannot resolve 'this.Target': the animation has no target object.");
		}

		if (leftValue is CompositionObject leftCompositionObject)
		{
			// Key-frame animations evaluate their expressions on demand, so they needn't know about changes.
			if (_source != leftCompositionObject && expressionAnimation is ExpressionAnimation expression)
			{
				_source = leftCompositionObject;
				expression.AddInput(leftCompositionObject, propertyName);
			}

			return leftCompositionObject.GetAnimatableProperty(propertyName, string.Empty);
		}
		else
		{
			return GetSubProperty(propertyName, leftValue);
		}

		throw new ArgumentException($"Cannot find evaluate property '{propertyName}' on object of type '{leftValue?.GetType()}'.");
	}
}
