// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference MonochromaticOverlayPresenter.h, tag winui3/release/2.7.2, commit 1b5b1a0ccc0

#nullable enable

using Microsoft.UI.Composition;
using Windows.UI;

namespace Microsoft.UI.Xaml.Controls.Primitives;

partial class MonochromaticOverlayPresenter
{
	private CompositionEffectFactory? _effectFactory;
	private Color _replacementColor;
	private bool _needsBrushUpdate;
}
