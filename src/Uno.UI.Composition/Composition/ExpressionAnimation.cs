#nullable enable

using System;
using System.Collections.Generic;

namespace Microsoft.UI.Composition;

public partial class ExpressionAnimation : CompositionAnimation
{
	private AnimationExpressionSyntax? _parsedExpression;
	private string? _parsedExpressionText;
	private string _expression = string.Empty;

	// What the expression has read so far. Only changes of these properties require another evaluation.
	private readonly List<(CompositionObject Source, string PropertyName)> _inputs = new();
	private long _lastFlush;
	private int _evaluationsInFlush;

	internal ExpressionAnimation(Compositor compositor) : base(compositor)
	{
	}

	public string Expression
	{
		get => _expression;
		set => _expression = value ?? throw new ArgumentException();
	}

	// Evaluated when what it reads changes, not on every frame.
	internal override bool IsTrackedByCompositor => false;

	/// <summary>The position among the expressions evaluated together, after all those it depends on.</summary>
	internal int EvaluationOrder { get; set; }

	internal bool IsEvaluationPending { get; set; }

	/// <summary>Counts the evaluations within one flush of the <see cref="ExpressionEvaluationQueue"/>.</summary>
	internal int CountEvaluation(long flush)
	{
		if (_lastFlush != flush)
		{
			_lastFlush = flush;
			_evaluationsInFlush = 0;
		}

		return ++_evaluationsInFlush;
	}

	/// <summary>Has the expression evaluated again when the property changes.</summary>
	internal void AddInput(CompositionObject source, string propertyName)
	{
		var isNewSource = true;
		foreach (var input in _inputs)
		{
			if (input.Source == source)
			{
				if (input.PropertyName.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
				{
					return;
				}

				isNewSource = false;
			}
		}

		_inputs.Add((source, propertyName));
		if (isNewSource)
		{
			source.AddContext(this, null);
		}
	}

	/// <param name="propertyName">The property that changed, or null when it could be any.</param>
	internal bool IsAffectedBy(CompositionObject source, string? propertyName)
	{
		if (_parsedExpression is null)
		{
			return false;
		}

		if (propertyName is null)
		{
			return true;
		}

		foreach (var input in _inputs)
		{
			// By prefix, as RotationAngle also changes RotationAngleInDegrees.
			if (input.Source == source && input.PropertyName.StartsWith(propertyName, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	private void ReleaseExpression()
	{
		for (var i = 0; i < _inputs.Count; i++)
		{
			// Removes the only context there is for this source, the others find none.
			_inputs[i].Source.RemoveContext(this, null);
		}

		_inputs.Clear();
		_parsedExpression = null;
		_parsedExpressionText = null;
	}

	internal override object? Start(ReadOnlySpan<char> propertyName, ReadOnlySpan<char> subPropertyName, CompositionObject compositionObject)
	{
		base.Start(propertyName, subPropertyName, compositionObject);

		if (Expression.Length == 0)
		{
			throw new InvalidOperationException("Property 'Expression' should not be empty when starting an ExpressionAnimation");
		}

		if (_parsedExpression is null || !string.Equals(_parsedExpressionText, Expression, StringComparison.Ordinal))
		{
			ReleaseExpression();
			_parsedExpression = new ExpressionAnimationParser(Expression).Parse();
			_parsedExpressionText = Expression;
		}

		return _parsedExpression.Evaluate(this);
	}

	internal override object? Evaluate()
		=> _parsedExpression?.Evaluate(this);

	// Snapshot the expression + reference parameters so each target this animation is started on
	// evaluates independently, even if the source instance is later reconfigured for another target.
	internal override CompositionAnimation CloneAnimation()
	{
		var clone = new ExpressionAnimation(Compositor) { Expression = Expression };
		CopyParametersTo(clone);
		return clone;
	}

	internal override void Stop()
	{
		base.Stop();

		if (StartedObjectCount == 0)
		{
			ReleaseExpression();
		}
	}
}
