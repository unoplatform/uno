#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.UI.Composition;
using Uno.Foundation.Logging;

namespace Uno.UI.Composition;

/// <summary>
/// Evaluates the expressions affected by a change, or by all the changes of a frame, once each and after the ones
/// they depend on. Evaluating them right away would do it again for every input and every path leading to them.
/// </summary>
internal sealed class ExpressionEvaluationQueue
{
	// Only expressions that depend on each other in a cycle get here. They continue with the next change.
	private const int MaxEvaluationsPerFlush = 100;
	private const int MaxOrder = 1_000_000;

	[ThreadStatic]
	private static ExpressionEvaluationQueue? _current;

	private readonly PriorityQueue<ExpressionAnimation, int> _queue = new();
	private int _deferrals;
	private int _evaluatingOrder = -1;
	private long _flush;

	internal static ExpressionEvaluationQueue Current => _current ??= new();

	/// <summary>Holds evaluations back until the matching <see cref="Resume"/>.</summary>
	internal void Defer() => _deferrals++;

	internal void Resume()
	{
		if (_deferrals == 1)
		{
			Flush();
		}

		_deferrals--;
	}

	internal void Enqueue(ExpressionAnimation expression)
	{
		// The order is learned as it goes: an expression comes after the ones that change what it reads.
		if (expression.EvaluationOrder <= _evaluatingOrder)
		{
			expression.EvaluationOrder = Math.Min(_evaluatingOrder + 1, MaxOrder);
		}

		if (!expression.IsEvaluationPending)
		{
			expression.IsEvaluationPending = true;
			_queue.Enqueue(expression, expression.EvaluationOrder);
		}
	}

	/// <summary>Evaluates what is held back, unless it is being done already.</summary>
	internal void Flush()
	{
		if (_queue.Count == 0 || _evaluatingOrder >= 0)
		{
			return;
		}

		_flush++;
		_deferrals++;
		try
		{
			while (_queue.TryDequeue(out var expression, out var order))
			{
				if (order < expression.EvaluationOrder)
				{
					_queue.Enqueue(expression, expression.EvaluationOrder);
					continue;
				}

				expression.IsEvaluationPending = false;
				if (expression.CountEvaluation(_flush) <= MaxEvaluationsPerFlush)
				{
					_evaluatingOrder = order;
					Evaluate(expression);
				}
			}
		}
		finally
		{
			_evaluatingOrder = -1;
			_deferrals--;
		}
	}

	private void Evaluate(ExpressionAnimation expression)
	{
		try
		{
			expression.RaiseAnimationFrame();
		}
		catch (Exception e)
		{
			// The failure would repeat with every change, and must affect neither the others nor who made the change.
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"Stopping the expression '{expression.Expression}' after an evaluation error.", e);
			}

			expression.Stop();
		}
	}
}
