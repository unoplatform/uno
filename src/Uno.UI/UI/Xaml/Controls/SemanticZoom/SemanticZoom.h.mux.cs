// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoom.h, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

namespace Microsoft.UI.Xaml.Controls;

partial class SemanticZoom
{
#if !HAS_UNO
	// TODO Uno: CSemanticZoom is the core (CControl) half of SemanticZoom. Uno has a single managed object, so the
	// core constructor, destructor, DECLARE_CREATE, GetTypeIndex and ParticipatesInManagedTreeInternal have no equivalent.
	// protected:
	//     CSemanticZoom(_In_ CCoreServices *pCore)
	//         : CControl(pCore)
	//     {
	//         SetIsCustomType();
	//     }
	//
	//     ~CSemanticZoom() override
	//     {
	//     }
	//
	// public:
	//     DECLARE_CREATE(CSemanticZoom);
	//
	//     KnownTypeIndex GetTypeIndex() const final
	//     {
	//         return KnownTypeIndex::SemanticZoom;
	//     }
	//
	//     XUINT32 ParticipatesInManagedTreeInternal() final
	//     {
	//         return PARTICIPATES_IN_MANAGED_TREE;
	//     }
#endif

#if !HAS_UNO
	// TODO Uno: These helpers are only used by the non-live Enter/Leave of the views in EnterImpl/LeaveImpl
	// (SemanticZoom.mux.cs), which is not compiled in Uno. Uno has no sparse value table (m_pValueTable);
	// GetValue(property) as DependencyObject is the closest equivalent.
	private DependencyObject? GetSparseValue(DependencyProperty property)
	{
		// if (m_pValueTable)
		// {
		//     auto& value = (*m_pValueTable)[propertyIndex];
		//     return value.value.AsObject();
		// }
		//
		// return nullptr;
		return GetValue(property) as DependencyObject;
	}

	private DependencyObject? GetZoomOutView() => GetSparseValue(ZoomedOutViewProperty);

	private DependencyObject? GetZoomInView() => GetSparseValue(ZoomedInViewProperty);
#endif
}
