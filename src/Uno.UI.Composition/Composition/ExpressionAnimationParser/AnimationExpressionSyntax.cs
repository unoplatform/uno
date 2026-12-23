#nullable enable

namespace Microsoft.UI.Composition;

internal abstract class AnimationExpressionSyntax
{
	public abstract object Evaluate(CompositionAnimation expressionAnimation);
}
