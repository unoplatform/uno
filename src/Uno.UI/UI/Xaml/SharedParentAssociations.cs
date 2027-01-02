#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.DataBinding;

namespace Microsoft.UI.Xaml;

/// <summary>
/// The objects that hold a transform, solid color brush, projection or rectangle geometry as the value of one of their
/// properties, like the parent list of WinUI's CMultiParentShareableDependencyObject.
/// </summary>
/// <remarks>
/// Uno parents only some property values, and a single parent at most. The animation engine needs every user of an
/// animated brush or transform to tell whether the animation is independent (CAnimation::CheckElementUsingAnimatedTarget).
/// </remarks>
internal static class SharedParentAssociations
{
	private static readonly ConditionalWeakTable<DependencyObject, Holders> _holders = new();

	/// <summary>
	/// Moves the association of <paramref name="owner"/> from the previous to the new effective value of a property.
	/// </summary>
	internal static void Update(
		DependencyObject owner,
		DependencyProperty property,
		object? previousValue,
		DependencyPropertyValuePrecedences previousPrecedence,
		object? newValue,
		DependencyPropertyValuePrecedences newPrecedence)
	{
		// An inherited value belongs to the ancestor that sets it (e.g. Foreground), as in WinUI, where only setting a
		// value associates it.
		var previous = previousPrecedence == DependencyPropertyValuePrecedences.Inheritance ? null : AsTracked(previousValue);
		var current = newPrecedence == DependencyPropertyValuePrecedences.Inheritance ? null : AsTracked(newValue);

		if (ReferenceEquals(previous, current)
			// A custom property doesn't parent its value.
			|| property.OwnerType.Assembly != typeof(SharedParentAssociations).Assembly)
		{
			return;
		}

		if (previous is not null)
		{
			Remove(owner, previous);
		}

		if (current is not null)
		{
			Add(owner, current);
		}
	}

	/// <summary>
	/// Associates <paramref name="value"/> with one more property (or collection item) of <paramref name="owner"/>.
	/// </summary>
	internal static void Add(DependencyObject owner, DependencyObject value)
	{
		_holders.GetOrCreateValue(value).Add(owner.SelfWeakReference);
		TimeManager.OnObjectAssociated();
	}

	/// <summary>
	/// Removes one association, so an object used by two properties of the same owner keeps the other.
	/// </summary>
	internal static void Remove(DependencyObject owner, DependencyObject value)
	{
		if (_holders.TryGetValue(value, out var holders))
		{
			holders.Remove(owner.SelfWeakReference);
		}
	}

	/// <summary>
	/// Adds the live holders of <paramref name="value"/> to <paramref name="destination"/>, but <paramref name="except"/>.
	/// </summary>
	internal static void AddParents(DependencyObject value, List<DependencyObject> destination, DependencyObject? except)
	{
		if (_holders.TryGetValue(value, out var holders))
		{
			holders.CopyTo(destination, except);
		}
	}

	// Runs on every property change, so only the types whose users an animation looks up (FindIndependentAnimationTargetsRecursive).
	private static DependencyObject? AsTracked(object? value)
		=> value is DependencyObject instance && instance is (Transform or SolidColorBrush or Projection or RectangleGeometry) ? instance : null;

	private sealed class Holders
	{
		private readonly List<ManagedWeakReference> _references = new(1);
		private int _pruneThreshold = 8;

		internal void Add(ManagedWeakReference holder)
		{
			// Pruning on every addition would be quadratic for a brush shared by thousands of elements.
			if (_references.Count >= _pruneThreshold)
			{
				_references.RemoveAll(static reference => !reference.IsAlive);
				_pruneThreshold = Math.Max(8, _references.Count * 2);
			}

			_references.Add(holder);
		}

		internal void Remove(ManagedWeakReference holder)
		{
			// The latest holders are the most likely to go first.
			for (var i = _references.Count - 1; i >= 0; i--)
			{
				if (ReferenceEquals(_references[i], holder))
				{
					// The order doesn't matter: don't shift the items of a large list.
					_references[i] = _references[^1];
					_references.RemoveAt(_references.Count - 1);
					return;
				}
			}
		}

		internal void CopyTo(List<DependencyObject> destination, DependencyObject? except)
		{
			foreach (var reference in _references)
			{
				if (reference.TargetOrNull is DependencyObject holder && !ReferenceEquals(holder, except))
				{
					destination.Add(holder);
				}
			}
		}
	}
}
