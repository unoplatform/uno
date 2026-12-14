// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference SemanticZoomLocation_Partial.h, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

//  Abstract:
//      This customization ensures that the location bounds is initialized
//      with the right value

partial class SemanticZoomLocation
{
	// protected in WinUI, where the activation factory constructs the object; public here as WinUI's public constructor.
	/// <summary>
	/// Initializes a new instance of the <see cref="SemanticZoomLocation"/> class.
	/// </summary>
	public SemanticZoomLocation()
	{
#if HAS_UNO
		// TODO Uno specific: ctl::ComObject<T>::CreateInstance calls Initialize() after construction; Uno has no such step.
		Initialize();
#endif
	}

	private void Initialize()
	{
		// Object initializer like the C++ aggregate: Rect's constructor rejects a negative size when
		// FoundationFeatureConfiguration.Rect.AllowNegativeWidthHeight is off.
		Rect defaultValue = new Rect { X = 0, Y = 0, Width = -1, Height = -1 };
		Point defaultPoint = new Point(0, 0);
		Rect defaultRemainder = new Rect(0, 0, 0, 0);

#if !HAS_UNO
		// TODO Uno: The base ctl::WeakReferenceSource::Initialize() only registers the object for reference tracking.
		// IFC(SemanticZoomLocationGenerated::Initialize());
#endif

		ZoomPoint = defaultPoint;
		Bounds = defaultValue;
		Remainder = defaultRemainder;

		// Used on phone when displaying the jumplist
		m_bIsBottomAlignment = true;
	}

	// Used on phone when displaying the jumplist
	internal void SetIsBottomAlignment(bool bottomAlignment) => m_bIsBottomAlignment = bottomAlignment;

	internal bool GetIsBottomAlignment() => m_bIsBottomAlignment;

	private bool m_bIsBottomAlignment;
}
