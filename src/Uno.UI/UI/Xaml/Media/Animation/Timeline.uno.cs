#nullable enable

using System;
using Microsoft.UI.Xaml.Data;
using Uno.Foundation.Logging;
using Uno.UI.DataBinding;

namespace Microsoft.UI.Xaml.Media.Animation;

partial class Timeline : IThemeChangeAware
{
	private BindingPath? _propertyPath;
	private ElementNameSubject? _targetNameSubject;
	private string? _targetNameSubjectName;

	/// <summary>
	/// The target set by <see cref="Storyboard.SetTarget(Timeline, DependencyObject)"/> (the manual target).
	/// </summary>
	internal DependencyObject? Target
	{
		get => GetTargetObjectNoRef();
		set => m_manualTargetObjectWeakRef = value is null ? null : new WeakReference<DependencyObject>(value);
	}

	/// <summary>
	/// The namescope the timeline was parsed in, when its XAML was loaded at run time.
	/// </summary>
	internal NameScope? ParsedNameScope { get; set; }

	/// <summary>
	/// Sets the element that compiled XAML found for <c>Storyboard.TargetName</c>. The subject gets it later when it is
	/// materialized lazily (x:Load, ElementStub).
	/// </summary>
	internal void SetElementNameTarget(ElementNameSubject subject)
	{
		_targetNameSubject = subject;
		_targetNameSubjectName = Storyboard.GetTargetName(this);
	}

	/// <summary>The resolved target object (m_targetObjectWeakRef).</summary>
	private protected DependencyObject? GetResolvedTargetObject()
		=> m_targetObjectWeakRef is not null && m_targetObjectWeakRef.TryGetTarget(out var target) ? target : null;

	/// <summary>
	/// CCoreServices::ParsePropertyPath: walks a property path ("(UIElement.RenderTransform).(CompositeTransform.TranslateX)")
	/// down to the object and the property it ends on.
	/// </summary>
	private bool ParsePropertyPath(ref DependencyObject targetObject, out DependencyProperty? property, string path)
	{
		property = null;

		var propertyPath = GetPropertyPath(path, targetObject);

		// Animating a brush or transform shared with other elements must not affect them.
		propertyPath.CloneShareableObjectsInPath();

		IBindingItem? leaf = null;
		foreach (var item in propertyPath.GetPathItems())
		{
			leaf = item;
		}

		if (leaf?.DataContext is not DependencyObject leafObject || string.IsNullOrEmpty(leaf.PropertyName))
		{
			return false;
		}

		property = DependencyProperty.GetProperty(leafObject.GetType(), leaf.PropertyName);
		if (property is null)
		{
			return false;
		}

		targetObject = leafObject;
		return true;
	}

	private BindingPath GetPropertyPath(string path, DependencyObject target)
	{
		if (_propertyPath is null || _propertyPath.Path != path)
		{
			if (_propertyPath is not null)
			{
				_propertyPath.DataContext = null;
				_propertyPath.Dispose();
			}

			_propertyPath = new BindingPath(path: path, fallbackValue: null, forAnimations: true, allowPrivateMembers: false);
		}

		_propertyPath.DataContext = target;
		return _propertyPath;
	}

	/// <summary>
	/// The path of the targeted property bound to the current target. Lets the visual state manager find out which
	/// properties a storyboard animates.
	/// </summary>
	internal BindingPath? PropertyInfo
	{
		get
		{
			var targetProperty = Storyboard.GetTargetProperty(this);
			if (string.IsNullOrEmpty(targetProperty))
			{
				return null;
			}

			var target = Target ?? (Storyboard.GetTargetName(this) is { Length: > 0 } name ? ResolveName(name, GetTimingParent()) : null);

			return target is null ? null : GetPropertyPath(targetProperty, target);
		}
	}

	private DependencyObject? ResolveNameInScope(string name, Timeline? parentTimeline)
	{
		for (var timeline = this; timeline is not null; timeline = timeline == this ? parentTimeline : timeline.GetTimingParent())
		{
			// The name may have been changed from code since the XAML was parsed.
			if (timeline._targetNameSubjectName == name && timeline._targetNameSubject?.ElementInstance is DependencyObject target)
			{
				return target;
			}
		}

		var resolved = ParsedNameScope?.FindName(name) as DependencyObject ?? FindNameFrom(this, name);
		if (resolved is null && parentTimeline is not null)
		{
			resolved = FindNameFrom(parentTimeline, name);
		}

		if (resolved is null && this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"Failed to find target {name} on {this.GetParent()?.GetType()}");
		}

		return resolved;

		static DependencyObject? FindNameFrom(DependencyObject start, string name)
		{
			object? current = start;
			while ((current = current.GetParent()) is not null)
			{
				if (current is FrameworkElement fe)
				{
					// The namescope the timeline was parsed in. FindName only sees the elements below fe.
					return (NameScope.GetNameScope(fe)?.FindName(name) ?? fe.FindName(name)) as DependencyObject;
				}
			}

			return null;
		}
	}

	// The framework timelines that are neither animations nor storyboards: the theme animations, which WinUI implements as
	// dynamic timelines.
	private bool IsUnportedThemeTimeline()
		=> !IsAnimation() && this is not Storyboard && GetType().Assembly == typeof(Timeline).Assembly && GetType().Name.EndsWith("ThemeAnimation", StringComparison.Ordinal);

	// RepeatBehaviorVOHelper::Create: the core value only keeps the field that matters for its type, and the count of a
	// Duration or Forever repeat behavior is the default count (1), where the public struct has 0.
	private static RepeatBehavior RepeatBehaviorVOHelperCreate(RepeatBehavior value)
		=> value.Type switch
		{
			RepeatBehaviorType.Duration => new RepeatBehavior(value.Duration) { Count = 1 },
			RepeatBehaviorType.Forever => new RepeatBehavior { Type = RepeatBehaviorType.Forever, Count = 1 },
			_ => new RepeatBehavior(value.Count),
		};

	// XcpCeiling, as a frame request delay in milliseconds.
	private protected static uint XcpCeiling(double milliseconds)
	{
		var ceiling = Math.Ceiling(milliseconds);
		return ceiling <= 0 ? 0 : ceiling >= uint.MaxValue ? uint.MaxValue : (uint)ceiling;
	}

	/// <summary>
	/// Gives this timeline, its key frames and its child timelines the theme WinUI establishes when they enter the tree
	/// (CDependencyObject::EnterImpl theme block), so their {ThemeResource} references resolve in that theme.
	/// </summary>
	/// <remarks>
	/// TODO Uno: Uno's theme walk doesn't recurse into children that aren't UIElements yet, and visual state storyboards
	/// are materialized after their element entered the tree.
	/// </remarks>
	internal void EstablishTheme(Theme theme)
	{
		// A no-op for objects that already have the theme.
		NotifyThemeChanged(theme);
		NotifyChildrenOfThemeChange(theme, forceRefresh: false);
	}

	private void NotifyChildrenOfThemeChange(Theme theme, bool forceRefresh)
	{
		if (KeyFrames_Core is { } keyFrames)
		{
			foreach (var keyFrame in keyFrames)
			{
				(keyFrame as DependencyObject)?.NotifyThemeChanged(theme, forceRefresh);
			}
		}

		if (this is Storyboard storyboard)
		{
			foreach (var child in storyboard.Children)
			{
				child.NotifyThemeChanged(theme, forceRefresh);
				child.NotifyChildrenOfThemeChange(theme, forceRefresh: false);
			}
		}
	}

	void IThemeChangeAware.OnThemeChanged() => NotifyThemeChangedCore();

	// CDependencyObject::NotifyThemeChangedCore
	private protected virtual void NotifyThemeChangedCore()
	{
		if (IsProcessingThemeWalk)
		{
			// Not all of these are dependency properties, so the property walk doesn't reach them. A no-op for those it did.
			NotifyChildrenOfThemeChange(WalkTheme, WalkForceRefresh);
		}

		// TODO Uno specific: CAnimation is folded into Timeline.
		if (IsAnimation())
		{
			AnimationNotifyThemeChangedCore();
		}
	}
}
