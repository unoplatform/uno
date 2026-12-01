// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference controls\dev\TeachingTip\TestUI\TeachingTipInXamlPage.xaml.cs, tag winui3/release/2.7.0

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MUXControlsTestApp.Utilities;
using Uno.UI.Samples.Controls;
#if HAS_UNO // Private types are internal and available in Uno only.
using TeachingTipTestHooks = Microsoft.UI.Private.Controls.TeachingTipTestHooks;
#endif

namespace UITests.Microsoft_UI_Xaml_Controls.TeachingTipTests;

[Sample("TeachingTip", "WinUI", Name = nameof(TeachingTipInXamlPage))]
public sealed partial class TeachingTipInXamlPage : MUXTestPage
{
	public TeachingTipInXamlPage()
	{
		this.InitializeComponent();
#if HAS_UNO
		TeachingTipTestHooks.IdleStatusChanged += TeachingTipTestHooks_IdleStatusChanged;
		TeachingTipTestHooks.OpenedStatusChanged += TeachingTipTestHooks_OpenedStatusChanged;
#endif
	}

	private void OpenTeachingTipButton_Click(object sender, RoutedEventArgs e)
	{
		this.TestTeachingTip.IsOpen = true;
	}

	private void CloseTeachingTipButton_Click(object sender, RoutedEventArgs e)
	{
		this.TestTeachingTip.IsOpen = false;
	}

#if HAS_UNO
	private void TeachingTipTestHooks_OpenedStatusChanged(TeachingTip sender, object args)
	{
		if (this.TestTeachingTip.IsOpen)
		{
			this.IsOpenCheckBox.IsChecked = true;
		}
		else
		{
			this.IsOpenCheckBox.IsChecked = false;
		}
	}

	private void TeachingTipTestHooks_IdleStatusChanged(TeachingTip sender, object args)
	{
		if (TeachingTipTestHooks.GetIsIdle(this.TestTeachingTip))
		{
			this.IsIdleCheckBox.IsChecked = true;
		}
		else
		{
			this.IsIdleCheckBox.IsChecked = false;
		}
	}
#endif
}