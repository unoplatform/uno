// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoomAutomationPeer.g.cpp, SemanticZoomAutomationPeer.g.h, CSemanticZoomAutomationPeer.g.h, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

namespace Microsoft.UI.Xaml.Automation.Peers;

partial class SemanticZoomAutomationPeer
{
	// Constructors/destructors.
#if !HAS_UNO
	// TODO Uno: The generated constructor and destructor are empty, and CLR type identity replaces QueryInterfaceImpl and the
	// GetTypeIndex()/GetTypeIndexStatic() overrides (KnownTypeIndex::SemanticZoomAutomationPeer).
	// Uno has no core peer: CSemanticZoomAutomationPeer's constructor only calls SetIsCustomType(), and it overrides
	// GetTypeIndex() and ParticipatesInManagedTreeInternal() (returns PARTICIPATES_IN_MANAGED_TREE).
#endif

	// Properties.
	/// <summary>
	/// Gets a value that indicates whether the <see cref="Toggle"/> method can be called and result in a toggled view.
	/// </summary>
	public ToggleState ToggleState
	{
		get
		{
#if !HAS_UNO
			// TODO Uno: Uno automation peers do not check thread access.
			// IFC(CheckThread());
#endif
			return GetToggleStateImpl();
		}
	}

	// Events.

	// Methods.
	/// <summary>
	/// Cycles through the toggle states of a control.
	/// </summary>
	public void Toggle()
	{
#if !HAS_UNO
		// TODO Uno: Uno has no XAML telemetry, and its automation peers do not check thread access or strict API mode.
		// if (EventEnabledApiFunctionCallStart())
		// {
		//     XamlTelemetry::PublicApiCall(true, reinterpret_cast<uint64_t>(this), "SemanticZoomAutomationPeer_Toggle", 0);
		// }
		//
		// IFC(CheckThread());
		// IFC(DefaultStrictApiCheck(this));
#endif
		ToggleImpl();
#if !HAS_UNO
		// Cleanup:
		// if (EventEnabledApiFunctionCallStop())
		// {
		//     XamlTelemetry::PublicApiCall(false, reinterpret_cast<uint64_t>(this), "SemanticZoomAutomationPeer_Toggle", hr);
		// }
#endif
	}

	// Factory methods.
#if !HAS_UNO
	// TODO Uno: The public constructor (SemanticZoomAutomationPeer.partial.mux.cs) replaces SemanticZoomAutomationPeerFactory,
	// its CreateInstanceWithOwner method (ARG_NOTNULL(pOwner, "owner") is checked there) and
	// CreateActivationFactory_SemanticZoomAutomationPeer.
#endif
}
