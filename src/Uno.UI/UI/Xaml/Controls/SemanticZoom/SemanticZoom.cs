// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoom_Partial.h

#nullable enable

using Microsoft.UI.Xaml.Markup;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Represents a scrolling control that incorporates two views that have a semantic relationship.
/// For example, the ZoomedOutView might be an index of titles, and the ZoomedInView might include
/// details and summaries for each of the title entries. Views can be changed using zoom or other interactions.
/// </summary>
[ContentProperty(Name = nameof(ZoomedInView))]
public partial class SemanticZoom : Control
{
}
