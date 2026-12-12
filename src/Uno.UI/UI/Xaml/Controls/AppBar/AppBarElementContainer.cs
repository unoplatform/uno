// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference dxaml\xcp\dxaml\lib\AppBarElementContainer_Partial.cpp, dxaml\xcp\dxaml\lib\AppBarElementContainer_Partial.h

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Represents a container that allows an element that doesn't implement ICommandBarElement to be displayed in a command bar.
/// </summary>
public partial class AppBarElementContainer : global::Microsoft.UI.Xaml.Controls.ContentControl, ICommandBarElement, ICommandBarElement2, ICommandBarOverflowElement, ICommandBarElement3
{
	public AppBarElementContainer()
	{
		DefaultStyleKey = typeof(AppBarElementContainer);
	}

	protected override void OnApplyTemplate()
	{
	}
}
