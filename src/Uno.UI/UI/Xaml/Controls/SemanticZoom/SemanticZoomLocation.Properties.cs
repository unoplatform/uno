// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoomLocation.g.cpp, SemanticZoomLocation.g.h, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

partial class SemanticZoomLocation
{
	// Constructors/destructors.
#if !HAS_UNO
	// TODO Uno: The generated base constructor only value-initializes the fields, as C# does; it runs as part of the
	// SemanticZoomLocation constructor (SemanticZoomLocation.partial.h.mux.cs). The destructor is empty, CLR type identity
	// replaces QueryInterfaceImpl, and the public constructor replaces CreateActivationFactory_SemanticZoomLocation.
	// DirectUI::SemanticZoomLocationGenerated::SemanticZoomLocationGenerated(): m_zoomPoint(), m_bounds(), m_remainder()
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
	/// Gets or sets the sizing bounds of the item as it exists in the current view of a <see cref="SemanticZoom"/>.
	/// </summary>
	public Rect Bounds
	{
		get => m_bounds;
		set => m_bounds = value;
	}

	/// <summary>
	/// Gets or sets the display item as it exists in the current view of a <see cref="SemanticZoom"/>.
	/// </summary>
	public object? Item
	{
		get => m_pItem;
		set => m_pItem = value;
	}

	internal Rect Remainder
	{
		get => m_remainder;
		set => m_remainder = value;
	}

	internal Point ZoomPoint
	{
		get => m_zoomPoint;
		set => m_zoomPoint = value;
	}

	// Events.

	// Methods.

	// Fields.
	private Rect m_bounds;
	private object? m_pItem;
	private Rect m_remainder;
	private Point m_zoomPoint;
}
