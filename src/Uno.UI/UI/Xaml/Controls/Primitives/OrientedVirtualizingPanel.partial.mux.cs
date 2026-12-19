// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

// MUX Reference OrientedVirtualizingPanel_Partial.cpp, tag winui3/release/2.7.0

#nullable enable

using System;
using System.Collections.Generic;
using DirectUI;
using Windows.Foundation;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace Microsoft.UI.Xaml.Controls.Primitives;

partial class OrientedVirtualizingPanel
{
	/// <summary>
	/// Provides base class initialization behavior for OrientedVirtualizingPanel-derived classes.
	/// </summary>
	public OrientedVirtualizingPanel()
	{
		m_iVisibleCount = 0;
		m_iFirstVisibleChildIndex = -1;
		m_iBeforeTrail = 0;
		m_bNotifyHorizontalSnapPointsChanges = false;
		m_bNotifyVerticalSnapPointsChanges = false;
		m_bNotifiedHorizontalSnapPointsChanges = false;
		m_bNotifiedVerticalSnapPointsChanges = false;
		m_bAreSnapPointsKeysHorizontal = false;
		m_lowerMarginSnapPointKey = 0.0f;
		m_upperMarginSnapPointKey = 0.0f;
		m_irregularSnapPointKeysOffset = 0.0f;
		m_regularSnapPointKey = 0.0f;
	}

	// TODO Uno: NOT PORTED - IScrollInfo, container generation and virtualization (lines 74-2902 of OrientedVirtualizingPanel_Partial.cpp)

	// Returns the list of childen that have been realized by the Generator.
	// We must use this method whenever we interact with the Generator's index.
	// In recycling mode the Children collection also contains recycled containers and thus does
	// not map to the Generator's list.
	private protected IList<UIElement> GetRealizedChildren()
	{
#if !HAS_UNO // TODO Uno: needs the virtualization members. Nothing is recycled, so Children is the realized list.
		if (m_bIsVirtualizing && InRecyclingMode())
		{
			EnsureRealizedChildren();
			return m_tpRealizedChildren;
		}
		else
#endif
		{
			return Children;
		}
	}

	// TODO Uno: NOT PORTED - pixel delta translation (lines 2932-3269 of OrientedVirtualizingPanel_Partial.cpp)

	// Returns the Desired size of container
	// In case of FixedSizeItems, returns the calculated Fixed size
	private protected virtual Size GetDesiredSize(UIElement pChild) => pChild.DesiredSize;

	//  IScrollSnapPointsInfo implementation

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::get_AreHorizontalSnapPointsRegular
	//
	//  Synopsis:
	//    Returns True when the horizontal snap points are equidistant
	//
	//-------------------------------------------------------------------------

	/// <summary>
	/// Gets a value that indicates whether the horizontal snap points for the OrientedVirtualizingPanel are equidistant from each other.
	/// </summary>
	public bool AreHorizontalSnapPointsRegular
	{
		get
		{
			var value = false;

			var orientation = GetPhysicalOrientation();

			if (orientation == Orientation.Horizontal)
			{
				value = AreScrollSnapPointsRegular();
			}

			// When the orientation is vertical, there are no horizontal snap points.
			// We simply return FALSE then.

			return value;
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::get_AreVerticalSnapPointsRegular
	//
	//  Synopsis:
	//    Returns True when the vertical snap points are equidistant
	//
	//-------------------------------------------------------------------------

	/// <summary>
	/// Gets a value that indicates whether the vertical snap points for the OrientedVirtualizingPanel are equidistant from each other.
	/// </summary>
	public bool AreVerticalSnapPointsRegular
	{
		get
		{
			var value = false;

			var orientation = GetPhysicalOrientation();

			if (orientation == Orientation.Vertical)
			{
				value = AreScrollSnapPointsRegular();
			}

			// When the orientation is horizontal, there are no vertical snap points.
			// We simply return FALSE then.

			return value;
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::GetIrregularSnapPoints
	//
	//  Synopsis:
	//    Returns a read-only collection of numbers representing the snap points for
	//    the provided orientation. Returns an empty collection when no snap points are present.
	//
	//-------------------------------------------------------------------------

	/// <summary>
	/// Returns the set of distances between irregular snap points for a specified orientation and alignment.
	/// </summary>
	/// <param name="orientation">The direction of the requested snap points.</param>
	/// <param name="alignment">The alignment used by the caller when applying the requested snap points.</param>
	/// <returns>The read-only collection of snap point distances.</returns>
	public IReadOnlyList<float>? GetIrregularSnapPoints(
		// The direction of the requested snap points.
		Orientation orientation,
		// The alignment used by the caller when applying the requested snap points.
		SnapPointsAlignment alignment) =>
		GetIrregularSnapPointsInternal(orientation, alignment);

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::GetRegularSnapPoints
	//
	//  Synopsis:
	//    Returns an original offset and interval for equidistant snap points for
	//    the provided orientation. Returns 0 when no snap points are present.
	//
	//-------------------------------------------------------------------------

	/// <summary>
	/// Gets the distance between regular snap points for a specified orientation and alignment.
	/// </summary>
	/// <param name="orientation">The direction of the requested snap points.</param>
	/// <param name="alignment">The alignment used by the caller when applying the requested snap points.</param>
	/// <param name="offset">The offset of the first snap point.</param>
	/// <returns>The distance between the equidistant snap points. Returns 0 when no snap points are present.</returns>
	public float GetRegularSnapPoints(
		// The direction of the requested snap points.
		Orientation orientation,
		// The alignment used by the caller when applying the requested snap points.
		SnapPointsAlignment alignment,
		// The offset of the first snap point.
		out float offset)
	{
		float childDim = 0.0f;
		float lowerMarginSnapPointKey = 0.0f;
		float upperMarginSnapPointKey = 0.0f;

		offset = 0.0f;
		// The interval between the regular snap points.
		float pInterval = 0.0f;

		var physicalOrientation = GetPhysicalOrientation();

		if (orientation == physicalOrientation)
		{
			var areScrollSnapPointsRegular = AreScrollSnapPointsRegular();

			if (!areScrollSnapPointsRegular)
			{
				// Accessing the regular snap points while AreScrollSnapPointsRegular is False is not supported.
				throw new InvalidOperationException("The snap points are not regular."); // TODO: Replace with custom error code. Something similar to InvalidOperationException.
			}

			ResetSnapPointKeys();

			GetCommonSnapPointKeys(out lowerMarginSnapPointKey, out upperMarginSnapPointKey);

			var spRealizedChildren = GetRealizedChildren();

#if !HAS_UNO // TODO Uno: needs the container generation members.
			debug_AssertRealizedChildrenEqualVisualChildren();
#endif

			for (int childIndex = m_iFirstVisibleChildIndex - m_iBeforeTrail;
				childIndex < m_iFirstVisibleChildIndex + m_iVisibleCount;
				childIndex++)
			{
				var spChild = spRealizedChildren[childIndex];
				if (spChild is not null)
				{
					var childDesiredSize = GetDesiredSize(spChild);

					if (orientation == Orientation.Vertical)
					{
						childDim = (float)childDesiredSize.Height;
					}
					else
					{
						childDim = (float)childDesiredSize.Width;
					}

					switch (alignment)
					{
						case SnapPointsAlignment.Near:
							offset = lowerMarginSnapPointKey;
							break;
						case SnapPointsAlignment.Center:
							// Snap points are centered on the children
							offset = childDim / 2 + lowerMarginSnapPointKey;
							break;
						case SnapPointsAlignment.Far:
							offset = upperMarginSnapPointKey;
							break;
					}

					pInterval = childDim;
					break;
				}
			}

			m_regularSnapPointKey = childDim;
			m_lowerMarginSnapPointKey = lowerMarginSnapPointKey;
			m_upperMarginSnapPointKey = upperMarginSnapPointKey;
			m_bAreSnapPointsKeysHorizontal = (orientation == Orientation.Horizontal);

			// Next snap point change needs to raise a notification
			if (m_bAreSnapPointsKeysHorizontal)
			{
				m_bNotifiedHorizontalSnapPointsChanges = false;
			}
			else
			{
				m_bNotifiedVerticalSnapPointsChanges = false;
			}
		}

		return pInterval;
	}

	/// <summary>
	/// Occurs when the measurements for horizontal snap points change.
	/// </summary>
	public event EventHandler<object> HorizontalSnapPointsChanged
	{
		//-------------------------------------------------------------------------
		//
		//  Function:   OrientedVirtualizingPanel::add_HorizontalSnapPointsChanged
		//
		//  Synopsis:
		//    Adds an event handler for the HorizontalSnapPointsChanged event.
		//
		//-------------------------------------------------------------------------
		add
		{
			if (m_horizontalSnapPointsChanged is null)
			{
				SetSnapPointsChangeNotificationsRequirement(
					true /*isForHorizontalSnapPoints*/,
					true /*notifyChanges*/);
			}

			m_horizontalSnapPointsChanged += value;
		}
		//-------------------------------------------------------------------------
		//
		//  Function:   OrientedVirtualizingPanel::remove_HorizontalSnapPointsChanged
		//
		//  Synopsis:
		//    Removes an event handler for the HorizontalSnapPointsChanged event.
		//
		//-------------------------------------------------------------------------
		remove
		{
			m_horizontalSnapPointsChanged -= value;

			if (m_horizontalSnapPointsChanged is null)
			{
				SetSnapPointsChangeNotificationsRequirement(
					true /*isForHorizontalSnapPoints*/,
					false /*notifyChanges*/);
			}
		}
	}

	/// <summary>
	/// Occurs when the measurements for vertical snap points change.
	/// </summary>
	public event EventHandler<object> VerticalSnapPointsChanged
	{
		//-------------------------------------------------------------------------
		//
		//  Function:   OrientedVirtualizingPanel::add_VerticalSnapPointsChanged
		//
		//  Synopsis:
		//    Adds an event handler for the VerticalSnapPointsChanged event.
		//
		//-------------------------------------------------------------------------
		add
		{
			if (m_verticalSnapPointsChanged is null)
			{
				SetSnapPointsChangeNotificationsRequirement(
					false /*isForHorizontalSnapPoints*/,
					true /*notifyChanges*/);
			}

			m_verticalSnapPointsChanged += value;
		}
		//-------------------------------------------------------------------------
		//
		//  Function:   OrientedVirtualizingPanel::remove_VerticalSnapPointsChanged
		//
		//  Synopsis:
		//    Removes an event handler for the VerticalSnapPointsChanged event.
		//
		//-------------------------------------------------------------------------
		remove
		{
			m_verticalSnapPointsChanged -= value;

			if (m_verticalSnapPointsChanged is null)
			{
				SetSnapPointsChangeNotificationsRequirement(
					false /*isForHorizontalSnapPoints*/,
					false /*notifyChanges*/);
			}
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::AreScrollSnapPointsRegular
	//
	//  Synopsis:
	//    Returns True because the base OrientedVirtualizingPanel's snap points are always equidistant.
	//
	//-------------------------------------------------------------------------
	private protected virtual bool AreScrollSnapPointsRegular() => true;

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::OnAreScrollSnapPointsRegularChanged
	//
	//  Synopsis:
	//    Called when the AreSnapPointsChanged property changed.
	//
	//-------------------------------------------------------------------------
	private protected virtual void OnAreScrollSnapPointsRegularChanged()
	{
		var spRealizedChildren = GetRealizedChildren();
		var nCount = spRealizedChildren.Count;

		NotifySnapPointsChanges(spRealizedChildren, nCount);
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::OnHorizontalSnapPointsChanged
	//
	//  Synopsis:
	//    Raises the HorizontalSnapPointsChanged event.
	//
	//-------------------------------------------------------------------------
	private void OnHorizontalSnapPointsChanged()
	{
		// Create the args
		var spArgs = new EventArgs();

		// Raise the event
		m_horizontalSnapPointsChanged?.Invoke(this, spArgs);
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::OnVerticalSnapPointsChanged
	//
	//  Synopsis:
	//    Raises the VerticalSnapPointsChanged event.
	//
	//-------------------------------------------------------------------------
	private void OnVerticalSnapPointsChanged()
	{
		// Create the args
		var spArgs = new EventArgs();

		// Raise the event
		m_verticalSnapPointsChanged?.Invoke(this, spArgs);
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::GetRegularSnapPointKeys
	//
	//  Synopsis:
	//    Determines the keys for regular snap points.
	//
	//-------------------------------------------------------------------------
	private protected void GetRegularSnapPointKeys(
		Orientation orientation,
		IList<UIElement>? pRealizedChildren,
		int nCount,
		out float pSnapPointKey,
		out float pLowerMarginSnapPointKey,
		out float pUpperMarginSnapPointKey)
	{
		pSnapPointKey = 0.0f;
		pLowerMarginSnapPointKey = 0.0f;
		pUpperMarginSnapPointKey = 0.0f;

		for (int childIndex = m_iFirstVisibleChildIndex - m_iBeforeTrail;
			childIndex < m_iFirstVisibleChildIndex + m_iVisibleCount;
			childIndex++)
		{
			var spChild = pRealizedChildren![childIndex];
			if (spChild is not null)
			{
				var childDesiredSize = GetDesiredSize(spChild);

				if (orientation == Orientation.Vertical)
				{
					pSnapPointKey = (float)childDesiredSize.Height;
				}
				else
				{
					pSnapPointKey = (float)childDesiredSize.Width;
				}
				break;
			}
		}

		GetCommonSnapPointKeys(out pLowerMarginSnapPointKey, out pUpperMarginSnapPointKey);
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::GetCommonSnapPointKeys
	//
	//  Synopsis:
	//    Determines the common keys for regular and irregular snap points.
	//    Those keys are the left/right margins for a horizontal panel,
	//    or the top/bottom margins for a vertical panel.
	//
	//-------------------------------------------------------------------------
	private protected void GetCommonSnapPointKeys(
		out float pLowerMarginSnapPointKey,
		out float pUpperMarginSnapPointKey)
	{
		pLowerMarginSnapPointKey = 0.0f;
		pUpperMarginSnapPointKey = 0.0f;

		var orientation = GetPhysicalOrientation();

		var margins = Margin;
		if (orientation == Orientation.Horizontal)
		{
			pLowerMarginSnapPointKey = (float)margins.Left;
			pUpperMarginSnapPointKey = (float)margins.Right;
		}
		else
		{
			pLowerMarginSnapPointKey = (float)margins.Top;
			pUpperMarginSnapPointKey = (float)margins.Bottom;
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::NotifySnapPointsChanges
	//
	//  Synopsis:
	//    Checks if the snap point keys have changed and a notification needs
	//    to be raised.
	//
	//-------------------------------------------------------------------------
	// TODO Uno: the panels' ArrangeOverride has to call this once their layout is ported.
	private protected virtual void NotifySnapPointsChanges(
		IList<UIElement>? pRealizedChildren,
		int nCount)
	{
		float snapPointKey = 0.0f;
		float lowerMarginSnapPointKey = 0.0f;
		float upperMarginSnapPointKey = 0.0f;
		var notifyForHorizontalSnapPoints = false;
		var notifyForVerticalSnapPoints = false;

#if !HAS_UNO // TODO Uno: needs the container generation members.
		debug_AssertRealizedChildrenEqualVisualChildren();
#endif

		var areScrollSnapPointsRegular = AreScrollSnapPointsRegular();
		var orientation = GetPhysicalOrientation();

		if (orientation == Orientation.Vertical)
		{
			if ((m_regularSnapPointKey != -1.0) &&
				m_bAreSnapPointsKeysHorizontal && m_bNotifyHorizontalSnapPointsChanges)
			{
				// Last computed snap point keys were for horizontal orientation.
				// New orientation is vertical.
				// Consumer wants notifications for horizontal snap points.
				notifyForHorizontalSnapPoints = true;
			}
		}
		else
		{
			if ((m_regularSnapPointKey != -1.0) &&
				!m_bAreSnapPointsKeysHorizontal && m_bNotifyVerticalSnapPointsChanges)
			{
				// Last computed snap point keys were for vertical orientation.
				// New orientation is horizontal.
				// Consumer wants notifications for vertical snap points.
				notifyForVerticalSnapPoints = true;
			}
		}

		if ((m_bNotifyHorizontalSnapPointsChanges && orientation == Orientation.Horizontal &&
			m_bAreSnapPointsKeysHorizontal && !m_bNotifiedHorizontalSnapPointsChanges) ||
			(m_bNotifyVerticalSnapPointsChanges && orientation == Orientation.Vertical &&
			!m_bAreSnapPointsKeysHorizontal && !m_bNotifiedVerticalSnapPointsChanges))
		{
			if (m_regularSnapPointKey != -1.0)
			{
				if (areScrollSnapPointsRegular)
				{
					GetRegularSnapPointKeys(orientation, pRealizedChildren, nCount, out snapPointKey, out lowerMarginSnapPointKey, out upperMarginSnapPointKey);
					if (m_regularSnapPointKey != snapPointKey ||
						m_lowerMarginSnapPointKey != lowerMarginSnapPointKey ||
						m_upperMarginSnapPointKey != upperMarginSnapPointKey)
					{
						if (m_bAreSnapPointsKeysHorizontal)
						{
							notifyForHorizontalSnapPoints = true;
						}
						else
						{
							notifyForVerticalSnapPoints = true;
						}
					}
				}
				else
				{
					if (m_bAreSnapPointsKeysHorizontal)
					{
						notifyForHorizontalSnapPoints = true;
					}
					else
					{
						notifyForVerticalSnapPoints = true;
					}
				}
			}
		}

		if (notifyForHorizontalSnapPoints)
		{
			NotifySnapPointChanges(true /*isForHorizontalSnapPoints*/);
		}

		if (notifyForVerticalSnapPoints)
		{
			NotifySnapPointChanges(false /*isForHorizontalSnapPoints*/);
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::NotifySnapPointChanges
	//
	//  Synopsis:
	//
	//
	//
	//-------------------------------------------------------------------------
	private protected void NotifySnapPointChanges(bool isForHorizontalSnapPoints)
	{
		if ((isForHorizontalSnapPoints && m_bNotifyHorizontalSnapPointsChanges && !m_bNotifiedHorizontalSnapPointsChanges) ||
			(!isForHorizontalSnapPoints && m_bNotifyVerticalSnapPointsChanges && !m_bNotifiedVerticalSnapPointsChanges))
		{
			if (isForHorizontalSnapPoints)
			{
				// Raise HorizontalSnapPointsChanged event.
				m_bNotifiedHorizontalSnapPointsChanges = true;
				OnHorizontalSnapPointsChanged();
			}
			else
			{
				// Raise VerticalSnapPointsChanged event.
				m_bNotifiedVerticalSnapPointsChanges = true;
				OnVerticalSnapPointsChanged();
			}
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::RefreshRegularSnapPointKeys
	//
	//  Synopsis:
	//    Refreshes the m_regularSnapPointKey field based on a single child.
	//    Refreshes also the m_lowerMarginSnapPointKey/m_upperMarginSnapPointKey fields based
	//    on the current margins.
	//
	//-------------------------------------------------------------------------
	private protected void RefreshRegularSnapPointKeys()
	{
		float snapPointKey = 0.0f;
		float lowerMarginSnapPointKey = 0.0f;
		float upperMarginSnapPointKey = 0.0f;

		MUX_ASSERT(AreScrollSnapPointsRegular());

		var orientation = GetPhysicalOrientation();

		ResetSnapPointKeys();

		m_regularSnapPointKey = 0.0f;

		var spRealizedChildren = GetRealizedChildren();
		var nCount = spRealizedChildren.Count;

#if !HAS_UNO // TODO Uno: needs the container generation members.
		debug_AssertRealizedChildrenEqualVisualChildren();
#endif

		GetRegularSnapPointKeys(orientation, spRealizedChildren, nCount, out snapPointKey, out lowerMarginSnapPointKey, out upperMarginSnapPointKey);

		m_bAreSnapPointsKeysHorizontal = (orientation == Orientation.Horizontal);
		m_regularSnapPointKey = snapPointKey;
		m_lowerMarginSnapPointKey = lowerMarginSnapPointKey;
		m_upperMarginSnapPointKey = upperMarginSnapPointKey;
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::ResetSnapPointKeys
	//
	//  Synopsis:
	//    Resets regular snap point keys.
	//
	//-------------------------------------------------------------------------
	private protected virtual void ResetSnapPointKeys()
	{
		m_regularSnapPointKey = -1.0f;
		m_lowerMarginSnapPointKey = 0;
		m_upperMarginSnapPointKey = 0;
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::SetSnapPointsChangeNotificationsRequirement
	//
	//  Synopsis:
	//    Determines whether the OrientedVirtualizingPanel must call NotifySnapPointsChanged
	//    when snap points change or not.
	//
	//-------------------------------------------------------------------------
	private protected virtual void SetSnapPointsChangeNotificationsRequirement(
		bool isForHorizontalSnapPoints,
		bool notifyChanges)
	{
		var orientation = GetPhysicalOrientation();
		if (isForHorizontalSnapPoints)
		{
			m_bNotifyHorizontalSnapPointsChanges = notifyChanges;
			if (orientation == Orientation.Horizontal && notifyChanges)
			{
				RefreshRegularSnapPointKeys();
				m_bNotifiedHorizontalSnapPointsChanges = false;
			}
		}
		else
		{
			m_bNotifyVerticalSnapPointsChanges = notifyChanges;
			if (orientation == Orientation.Vertical && notifyChanges)
			{
				RefreshRegularSnapPointKeys();
				m_bNotifiedVerticalSnapPointsChanges = false;
			}
		}
	}

	// TODO Uno: NOT PORTED - IManipulationDataProvider (lines 4049-4279 of OrientedVirtualizingPanel_Partial.cpp)

	private protected virtual IReadOnlyList<float>? GetIrregularSnapPointsInternal(
		// The direction of the requested snap points.
		Orientation orientation,
		// The alignment used by the caller when applying the requested snap points.
		SnapPointsAlignment alignment) => null;

	Orientation IOrientedPanel.LogicalOrientation => GetLogicalOrientation();

	Orientation IOrientedPanel.PhysicalOrientation => GetPhysicalOrientation();

	// Logical Orientation override
	private protected virtual Orientation GetLogicalOrientation() => Orientation.Vertical;

	// Physical Orientation override
	private protected virtual Orientation GetPhysicalOrientation() => Orientation.Vertical;

	// TODO Uno: NOT PORTED - item lookup, insertion and pagination (lines 4319-4725 of OrientedVirtualizingPanel_Partial.cpp)
}
