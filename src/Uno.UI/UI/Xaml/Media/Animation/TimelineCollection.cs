// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// MUX Reference TimelineCollection.cpp, TimingCollection.cpp, tag winui3/release/2.5.1, commit ba3a8d59e

#nullable enable

using System;
using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Media.Animation;

public sealed partial class TimelineCollection : DependencyObjectCollection<Timeline>, IList<Timeline>, IEnumerable<Timeline>
{
	private readonly Timeline? _timingOwner;

	public TimelineCollection()
	{
	}

	internal TimelineCollection(Timeline owner, bool isAutoPropertyInheritanceEnabled)
	{
		_timingOwner = owner;
		IsAutoPropertyInheritanceEnabled = isAutoPropertyInheritanceEnabled;
		this.SetParent(owner);
	}

	public new void Add(Timeline element) => base.Add(element);

	private protected override void OnModifying() => _timingOwner?.CheckCanBeModified();

	// CTimingCollection::RemoveAt ignores the removal while the storyboard runs.
	private protected override bool CanRemoveItems() => _timingOwner?.CanBeModified() ?? true;

	// CTimelineCollection::Append
	private protected override void ValidateItem(Timeline item)
	{
		if (_timingOwner is null)
		{
			return;
		}

		// A timeline belongs to a single timing parent, like any element associated with a collection (CDOCollection).
		if (item.GetTimingParent() is not null)
		{
			throw new ArgumentException("Element is already the child of another element.");
		}

		CycleCheck(item);
	}

	// Checks if adding the timeline would form a cycle in the timing tree.
	private void CycleCheck(Timeline pObject)
	{
		for (var pParent = _timingOwner; pParent is not null; pParent = pParent.GetTimingParent())
		{
			if (pParent == pObject)
			{
				throw new ArgumentException("A timeline cannot be its own timing ancestor.");
			}
		}
	}

	private protected override void OnAdded(Timeline d)
	{
		base.OnAdded(d);
		d.SetTimingParent(_timingOwner);
	}

	// TODO Uno specific: the timing parent stands for the association WinUI clears when an object leaves a collection.
	private protected override void OnRemoved(Timeline d)
	{
		base.OnRemoved(d);
		d.SetTimingParent(null);
	}
}
