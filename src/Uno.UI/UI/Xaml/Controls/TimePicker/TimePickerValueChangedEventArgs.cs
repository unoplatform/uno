// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference dxaml\xcp\dxaml\lib\winrtgeneratedclasses\TimePickerValueChangedEventArgs.g.cpp

using System;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Provides event data for the TimePicker.TimeChanged event.
/// </summary>
public partial class TimePickerValueChangedEventArgs
{
	internal TimePickerValueChangedEventArgs(TimeSpan oldTime, TimeSpan newTime)
	{
		OldTime = oldTime;
		NewTime = newTime;
	}

	/// <summary>
	/// Gets the time previously selected in the picker.
	/// </summary>
	public TimeSpan OldTime { get; }

	/// <summary>
	/// Gets the new time selected in the picker.
	/// </summary>
	public TimeSpan NewTime { get; }

}
