// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemsChangedEventArgs.g.h, commit 502893e0a

namespace Microsoft.UI.Xaml.Controls.Primitives;

/// <summary>
/// Provides data for the ItemsChanged event.
/// </summary>
public partial class ItemsChangedEventArgs
{
	internal ItemsChangedEventArgs()
	{
	}

	/// <summary>
	/// Gets the action that occurred on the items collection.
	/// </summary>
	public int Action { get; internal set; }

	/// <summary>
	/// Gets the number of items that were involved in the change.
	/// </summary>
	public int ItemCount { get; internal set; }

	/// <summary>
	/// Gets the number of UI elements involved in the change.
	/// </summary>
	public int ItemUICount { get; internal set; }

	/// <summary>
	/// Gets the position in the collection before the change occurred.
	/// </summary>
	public GeneratorPosition OldPosition { get; internal set; }

	/// <summary>
	/// Gets the position in the collection where the change occurred.
	/// </summary>
	public GeneratorPosition Position { get; internal set; }
}
