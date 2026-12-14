// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoomViewChangedEventArgs.g.cpp, SemanticZoomViewChangedEventArgs.g.h, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

namespace Microsoft.UI.Xaml.Controls;

partial class SemanticZoomViewChangedEventArgs
{
	// Constructors/destructors.
	/// <summary>
	/// Initializes a new instance of the <see cref="SemanticZoomViewChangedEventArgs"/> class.
	/// </summary>
	public SemanticZoomViewChangedEventArgs()
	{
		m_isSourceZoomedInView = false;
	}

#if !HAS_UNO
	// TODO Uno: The destructor is empty, CLR type identity replaces QueryInterfaceImpl, and the public constructor replaces
	// OnFrameworkCreateSemanticZoomViewChangedEventArgs and CreateActivationFactory_SemanticZoomViewChangedEventArgs.
	// DirectUI::SemanticZoomViewChangedEventArgs::~SemanticZoomViewChangedEventArgs()
	// {
	// }
#endif

	// Properties.
#if !HAS_UNO
	// TODO Uno: Each generated accessor starts with IFC(CheckThread()), which fails with RPC_E_WRONG_THREAD on any thread
	// other than the one that created the object. Uno does not track a creating thread for objects that are not DependencyObjects.
	// IFC(CheckThread());
#endif

	/// <summary>
	/// Gets or sets a value that indicates whether the starting view is the <see cref="SemanticZoom.ZoomedInView"/>.
	/// </summary>
	public bool IsSourceZoomedInView
	{
		get => m_isSourceZoomedInView;
		set => m_isSourceZoomedInView = value;
	}

	/// <summary>
	/// Provides information about the item and its bounds, for the item as represented in the previous view.
	/// </summary>
	public SemanticZoomLocation? SourceItem
	{
		get => m_pSourceItem;
		set => m_pSourceItem = value;
	}

	/// <summary>
	/// Provides information about the item and its bounds, once the view change is complete.
	/// </summary>
	public SemanticZoomLocation? DestinationItem
	{
		get => m_pDestinationItem;
		set => m_pDestinationItem = value;
	}

	// Methods.

	// Fields.
	private bool m_isSourceZoomedInView;
	private SemanticZoomLocation? m_pSourceItem;
	private SemanticZoomLocation? m_pDestinationItem;
}
