#nullable enable

using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Media.Animation;

partial class ObjectAnimationUsingKeyFrames
{
	internal override bool IsAnimation() => true;

	private protected override IEnumerable<IKeyFrame> KeyFrames_Core => KeyFrames.Items;

	private protected override bool m_enableDependentAnimation => EnableDependentAnimation;

	internal override void OnBegin()
	{
		base.OnBegin();

		foreach (var keyFrame in KeyFrames.Items)
		{
			keyFrame.TargetType = m_pTargetDependencyProperty?.Type;
		}

		EnsureKeyFrameThemeResources();
	}

	/// <summary>
	/// Resolves the key frames' theme resources again, as they may have been materialized in another theme context. The
	/// theme is the one of the storyboard, or that of the target when the storyboard has none (it never entered a tree).
	/// </summary>
	private void EnsureKeyFrameThemeResources()
	{
		if (GetResolvedTargetObject() is not FrameworkElement targetElement)
		{
			return;
		}

		Theme? storyboardTheme = GetTheme() is var theme && theme != Theme.None ? theme : null;

		// preferAppResourceOverride lets an app-level key override win over the generic template default (WinUI
		// GetKeyOverrideFromApplicationResourcesNoRef).
		foreach (var keyFrame in KeyFrames.Items)
		{
			keyFrame.UpdateAllThemeReferences(targetElement, ownerThemeOverride: storyboardTheme, preferAppResourceOverride: true);
		}
	}
}
