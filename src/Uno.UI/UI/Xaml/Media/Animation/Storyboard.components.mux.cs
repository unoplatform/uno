// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference components/animation/Storyboard.cpp

#nullable enable

namespace Microsoft.UI.Xaml.Media.Animation;

partial class Storyboard
{
#if !HAS_UNO
	// TODO Uno: NOT PORTED - SynchronizeDCompAnimationAfterResume, FireDCompAnimationCompleted and MakeCompositionAnimationVirtual:
	// composition animations.
#endif

	internal bool IsPaused() => m_fIsPaused;
}
