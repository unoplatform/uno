// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference dxaml\xcp\dxaml\lib\AppBarLightDismiss_Partial.cpp, dxaml\xcp\dxaml\lib\AppBarLightDismiss_Partial.h

#nullable enable

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.Xaml.Controls;

/// <summary>
/// Accessibility element the ApplicationBarService puts over the content while a non-sticky
/// app bar is open, so assistive technology can light-dismiss it.
/// </summary>
internal partial class AppBarLightDismiss : Grid
{
	// Create AppBarLightDismissAutomationPeer to represent the AppBarLightDismiss.
	protected override AutomationPeer OnCreateAutomationPeer() => new AppBarLightDismissAutomationPeer(this);

	internal void AutomationClick()
	{
		var applicationBarService = XamlRoot.GetImplementationForElement(this)?.GetApplicationBarService();
		applicationBarService?.CloseAllNonStickyAppBars();
	}
}
