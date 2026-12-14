// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
// MUX Reference EasingFunctions.cpp

using System;

namespace Microsoft.UI.Xaml.Media.Animation;

public partial class SineEase : EasingFunctionBase
{
	private protected override float EaseInCore(float normalizedTime)
		=> 1.0f - MathF.Sin((1.0f - normalizedTime) * (FloatPi / 2.0f));
}
