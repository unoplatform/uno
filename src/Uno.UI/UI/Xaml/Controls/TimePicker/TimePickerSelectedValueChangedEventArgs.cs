// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference dxaml\xcp\dxaml\lib\winrtgeneratedclasses\TimePickerSelectedValueChangedEventArgs.g.cpp

using System;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Provides event data for the TimePicker.SelectedTimeChanged event.
/// </summary>
public partial class TimePickerSelectedValueChangedEventArgs
{
	internal TimePickerSelectedValueChangedEventArgs()
	{
	}

	public TimeSpan? OldTime { get; internal set; }

	public TimeSpan? NewTime { get; internal set; }
}
