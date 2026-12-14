// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoom.cpp, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

using Uno.UI.Xaml;

namespace Microsoft.UI.Xaml.Controls;

partial class SemanticZoom
{
	internal override void EnterImpl(EnterParams @params, int depth)
	{
#if !HAS_UNO
		// TODO Uno: The views are not children of the SemanticZoom; WinUI enters them (non-live) so that their names
		// get registered in the SemanticZoom's namescope. Uno registers x:Name through the XAML generator and does not
		// port the name registration of Enter, while a non-live UIElement.Enter/Leave still resets layout state
		// (FrameworkElement.EnterImpl) and raises Unloaded (UIElement.LeaveImpl) on views that are live in the template.
		// if (!params.fSkipNameRegistration)
		// {
		//     CDependencyObject *pZoomOutView = GetZoomOutView();
		//     CDependencyObject *pZoomInView = GetZoomInView();
		//
		//     EnterParams newParams(params);
		//     newParams.fIsLive = FALSE;
		//
		//     if (pZoomOutView)
		//     {
		//         IFC_RETURN(pZoomOutView->Enter(pNamescopeOwner, newParams));
		//     }
		//     if (pZoomInView)
		//     {
		//         IFC_RETURN(pZoomInView->Enter(pNamescopeOwner, newParams));
		//     }
		// }
#endif

		base.EnterImpl(@params, depth);
	}

	internal override void LeaveImpl(LeaveParams @params)
	{
#if !HAS_UNO
		// TODO Uno: See EnterImpl; the non-live Leave of the views only undoes the namescope registration.
		// if (!params.fSkipNameRegistration)
		// {
		//     CDependencyObject *pZoomOutView = GetZoomOutView();
		//     CDependencyObject *pZoomInView = GetZoomInView();
		//
		//     LeaveParams newParams(params);
		//     newParams.fIsLive = FALSE;
		//
		//     if (pZoomOutView)
		//     {
		//         IFC_RETURN(pZoomOutView->Leave(pNamescopeOwner, newParams));
		//     }
		//     if (pZoomInView)
		//     {
		//         IFC_RETURN(pZoomInView->Leave(pNamescopeOwner, newParams));
		//     }
		// }
#endif

		base.LeaveImpl(@params);
	}
}
