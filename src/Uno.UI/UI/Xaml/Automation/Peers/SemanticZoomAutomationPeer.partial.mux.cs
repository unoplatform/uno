// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoomAutomationPeer_Partial.cpp, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

using System;
using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Automation.Peers;

partial class SemanticZoomAutomationPeer
{
#if !HAS_UNO
	// TODO Uno: The owner-taking CLR constructor replaces CreateInstanceWithOwnerImpl's COM aggregation factory.
	// IFCPTR(ppInstance);
	// IFCEXPECT(pOuter == NULL || ppInner != NULL);
	// IFCPTR(owner);
	// IFC(ctl::do_query_interface(ownerAsUIE, owner));
	//
	// IFC(ActivateInstance(pOuter,
	//         static_cast<SemanticZoom*>(owner)->GetHandle(),
	//         &pInner));
	// IFC(ctl::do_query_interface(pInstance, pInner));
	// IFC(static_cast<SemanticZoomAutomationPeer*>(pInstance)->put_Owner(ownerAsUIE));
#endif

	// Initializes a new instance of the SemanticZoomAutomationPeer class.
	/// <summary>
	/// Initializes a new instance of the <see cref="SemanticZoomAutomationPeer"/> class.
	/// </summary>
	/// <param name="owner">The <see cref="Controls.SemanticZoom"/> to create a peer for.</param>
	public SemanticZoomAutomationPeer(Controls.SemanticZoom owner) : base(owner)
	{
		// ARG_NOTNULL(pOwner, "owner") of the generated SemanticZoomAutomationPeerFactory::CreateInstanceWithOwner.
		ArgumentNullException.ThrowIfNull(owner);
	}

	// Deconstructor
#if HAS_UNO
	// TODO Uno: Original C++ destructor; it is empty, and Uno does not use finalizers.
	// SemanticZoomAutomationPeer::~SemanticZoomAutomationPeer()
	// {
	// }
#endif

	/// <inheritdoc />
	protected override object? GetPatternCore(PatternInterface patternInterface)
	{
		if (patternInterface == PatternInterface.Toggle)
		{
			return this;
		}
		else
		{
			return base.GetPatternCore(patternInterface);
		}
	}

	/// <inheritdoc />
	protected override string GetClassNameCore() => "SemanticZoom";

	/// <inheritdoc />
	protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.SemanticZoom;

	private void ToggleImpl()
	{
		var bIsEnabled = IsEnabled();
		if (!bIsEnabled)
		{
			// UIA_E_ELEMENTNOTENABLED
			throw new ElementNotEnabledException();
		}

		var pOwner = Owner;
		ArgumentNullException.ThrowIfNull(pOwner);
		((Controls.SemanticZoom)pOwner).AutomationSemanticZoomOnToggle();
	}

	private ToggleState GetToggleStateImpl()
	{
		var pOwner = Owner;
		ArgumentNullException.ThrowIfNull(pOwner);
		var isZoomedInViewActive = ((Controls.SemanticZoom)pOwner).IsZoomedInViewActive;

		if (isZoomedInViewActive)
		{
			return ToggleState.On;
		}
		else
		{
			return ToggleState.Off;
		}
	}

	internal void RaiseToggleStatePropertyChangedEvent(bool bNewValue)
	{
		ToggleState oldValue = ToggleState.On;
		ToggleState newValue = ToggleState.On;
#if !HAS_UNO
		// CValue valueOld;
		// CValue valueNew;
#endif

		if (bNewValue)
		{
			oldValue = ToggleState.Off;
		}
		else
		{
			newValue = ToggleState.Off;
		}

#if HAS_UNO
		// TODO Uno specific: Uno has no core peer to raise CValue-boxed changes on; AutomationPeer.RaisePropertyChangedEvent notifies the listener.
		RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, oldValue, newValue);
#else
		// IFC(CValueBoxer::BoxEnumValue(&valueOld, oldValue));
		// IFC(CValueBoxer::BoxEnumValue(&valueNew, newValue));
		//
		// IFC(CoreImports::AutomationRaiseAutomationPropertyChanged(static_cast<CAutomationPeer*>(GetHandle()), UIAXcp::APAutomationProperties::APToggleStateProperty, valueOld, valueNew));
#endif
	}

	/// <inheritdoc />
	protected override IList<AutomationPeer> GetChildrenCore()
	{
		var spAPChildren = new List<AutomationPeer>();

		var spOwner = Owner;
		ArgumentNullException.ThrowIfNull(spOwner);

		var spCurrentView = ((Controls.SemanticZoom)spOwner).AutomationGetActivePresenter();

		if (spCurrentView is not null)
		{
			UIElement spCurrentViewAsUI = spCurrentView;

#if HAS_UNO
			// TODO Uno specific: FrameworkElementAutomationPeer.GetAutomationPeerChildren(element, children) is private in Uno;
			// GetAutomationPeersForChildrenOfElement is its internal wrapper.
			spAPChildren.AddRange(GetAutomationPeersForChildrenOfElement(spCurrentViewAsUI));
#else
			GetAutomationPeerChildren(spCurrentViewAsUI, spAPChildren);
#endif
		}

		return spAPChildren;
	}
}
