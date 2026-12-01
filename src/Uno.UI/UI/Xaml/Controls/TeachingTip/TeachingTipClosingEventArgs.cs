// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference controls\dev\TeachingTip\TeachingTipClosingEventArgs.cpp, commit 11df1aa

#nullable enable

using Windows.Foundation;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Provides data for the TeachingTip.Closing event.
/// </summary>
public partial class TeachingTipClosingEventArgs
{
	private Deferral? m_deferral;
	private int m_deferralCount;

	internal TeachingTipClosingEventArgs(TeachingTipCloseReason reason) =>
		Reason = reason;

	/// <summary>
	/// Gets a constant that specifies whether the cause of the Closing event was due to user
	/// interaction (Close button click), light-dismissal, or programmatic closure.
	/// </summary>
	public TeachingTipCloseReason Reason { get; } = TeachingTipCloseReason.CloseButton;

	/// <summary>
	/// Gets or sets a value that indicates whether the Closing event should be canceled.
	/// </summary>
	public bool Cancel { get; set; }

	/// <summary>
	/// Gets a deferral object for managing the work done in the Closing event handler.
	/// </summary>
	public Deferral GetDeferral()
	{
		m_deferralCount++;

		var instance = new Deferral(() =>
		{
			// TODO Uno: CheckThread() is not ported.
			DecrementDeferralCount();
		});
		return instance;
	}

	internal void SetDeferral(Deferral deferral) => m_deferral = deferral;

	internal void DecrementDeferralCount()
	{
		MUX_ASSERT(m_deferralCount > 0);
		m_deferralCount--;
		if (m_deferralCount == 0)
		{
			m_deferral!.Complete();
		}
	}

	internal void IncrementDeferralCount() => m_deferralCount++;
}