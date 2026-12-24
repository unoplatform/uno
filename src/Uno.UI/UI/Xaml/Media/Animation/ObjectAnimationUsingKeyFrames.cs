// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ObjectAnimationUsingKeyFrames.h

#nullable enable

using Microsoft.UI.Xaml.Markup;

namespace Microsoft.UI.Xaml.Media.Animation;

/// <summary>
/// Animates the value of an Object property along a set of key frames.
/// </summary>
[ContentProperty(Name = nameof(KeyFrames))]
public sealed partial class ObjectAnimationUsingKeyFrames : Timeline
{
}
