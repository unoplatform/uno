#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Markup;

namespace Microsoft.UI.Xaml.Media.Animation;

/// <summary>
/// Represents the preconfigured opacity animation that applies to controls when they are removed from UI or hidden.
/// </summary>
/// <remarks>
/// TODO Uno: WinUI implements the theme animations as dynamic timelines (CDynamicTimeline) that generate their child
/// animations from the theme. Here it animates the Opacity of the element's TransitionTarget to 0 with the default
/// animation duration, leaving UIElement.Opacity to the storyboard.
/// </remarks>
public partial class FadeOutThemeAnimation : Timeline
{
	private float m_vFrom;
	private float m_vTo;
	private float m_vBaseValue;
	private float m_vNonAnimatedBaseValue;
	private float m_vCurrentValue;

	public FadeOutThemeAnimation()
	{
	}

	/// <summary>
	/// Identifies the TargetName dependency property.
	/// </summary>
	public static DependencyProperty TargetNameProperty { get; } = DependencyProperty.Register(
		"TargetName", typeof(string), typeof(FadeOutThemeAnimation), new FrameworkPropertyMetadata(string.Empty));

	/// <summary>
	/// Gets or sets the reference name of the control element being targeted.
	/// </summary>
	public string TargetName
	{
		get => (string)GetValue(TargetNameProperty);
		set => SetValue(TargetNameProperty, value);
	}

	internal override bool IsAnimation() => true;

	private protected override Type? AnimatedPropertyType => typeof(double);

	private protected override bool IsToDefault => false;

	internal override void OnBegin()
	{
		// If ThemeAnimation's TargetName is not set, get its Storyboard.TargetName core attached property.
		var targetName = string.IsNullOrEmpty(TargetName) ? Storyboard.GetTargetName(this) : TargetName;

		var target = string.IsNullOrEmpty(targetName)
			? null
			: (NameScope.GetNameScope(this)?.FindName(targetName) ?? ResolveName(targetName, GetTimingParent())) as DependencyObject;

		// UIElement.TransitionTarget is not a DP, so the animation targets the TransitionTarget itself.
		if ((target ?? Target) is UIElement element)
		{
			Target = element.TransitionTarget ??= new TransitionTarget();
		}

		SetTargetProperty(TransitionTarget.OpacityProperty);

		// FeatureConfiguration.ThemeAnimation.DefaultThemeAnimationDuration unless it was set.
		m_duration = Duration;

		base.OnBegin();
	}

	private protected override void InterpolateCurrentValue(float rPercentEnd)
		=> m_vCurrentValue = m_vFrom * (1.0f - rPercentEnd) + rPercentEnd * m_vTo;

	private protected override void GetAnimationBaseValue()
	{
		if (GetResolvedTargetObject()?.GetValue(TransitionTarget.OpacityProperty) is double value)
		{
			m_vBaseValue = (float)value;
		}
	}

	private protected override bool FindIndependentAnimationTargetsRecursive(DependencyObject pTargetObject, DependencyObject? pSender, List<DependencyObject>? pIATargets)
		=> DoubleAnimation.FindIndependentAnimationTargetsRecursive(this, TransitionTarget.OpacityProperty, pTargetObject, pSender, pIATargets);

	private protected override void ValueAssign(AssignmentOperand destOperand, AssignmentOperand sourceOperand)
		=> GetInternalOperand(destOperand) = GetInternalOperand(sourceOperand);

	private protected override object? ValueAssign(AssignmentOperand sourceOperand) => (double)GetInternalOperand(sourceOperand);

	private protected override void ValueAssign(AssignmentOperand destOperand, object? sourceOperand)
		=> GetInternalOperand(destOperand) = DoubleAnimation.ToFloat(sourceOperand);

	private ref float GetInternalOperand(AssignmentOperand operand)
	{
		switch (operand)
		{
			case AssignmentOperand.From:
				return ref m_vFrom;
			case AssignmentOperand.To:
			case AssignmentOperand.By:
				return ref m_vTo;
			case AssignmentOperand.BaseValue:
				return ref m_vBaseValue;
			case AssignmentOperand.NonAnimatedBaseValue:
				return ref m_vNonAnimatedBaseValue;
			case AssignmentOperand.CurrentValue:
				return ref m_vCurrentValue;
			default:
				throw new ArgumentOutOfRangeException(nameof(operand));
		}
	}
}
