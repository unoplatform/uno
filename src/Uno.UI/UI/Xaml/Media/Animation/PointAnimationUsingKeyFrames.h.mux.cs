// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference PointAnimation.h

#nullable enable

namespace Microsoft.UI.Xaml.Media.Animation;

partial class PointAnimationUsingKeyFrames
{
	public PointAnimationUsingKeyFrames()
	{
#if HAS_UNO
		KeyFrames = new PointKeyFrameCollection(this, isAutoPropertyInheritanceEnabled: false);
#endif
	}

	private protected override bool m_fUsesKeyFrames => true;
}
