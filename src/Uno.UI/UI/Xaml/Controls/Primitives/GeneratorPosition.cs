// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference GeneratorPosition_Partial.cpp, commit 502893e0a

using System;

namespace Microsoft.UI.Xaml.Controls.Primitives;

/// <summary>
/// Used to describe the position of an item that is managed by ItemContainerGenerator.
/// </summary>
public partial struct GeneratorPosition : IEquatable<GeneratorPosition>
{
	/// <summary>
	/// Initializes a new instance of the GeneratorPosition struct with the specified index and offset.
	/// </summary>
	/// <param name="index">An index that is relative to the generated (realized) items.</param>
	/// <param name="offset">An offset that is relative to the ungenerated (unrealized) items near the indexed item.</param>
	public GeneratorPosition(int index, int offset)
	{
		Index = index;
		Offset = offset;
	}

	/// <summary>
	/// Gets or sets the index that is relative to the generated (realized) items.
	/// </summary>
	public int Index { get; set; }

	/// <summary>
	/// Gets or sets the offset that is relative to the ungenerated (unrealized) items near the indexed item.
	/// </summary>
	public int Offset { get; set; }

	/// <inheritdoc />
	public override bool Equals(object o) => o is GeneratorPosition other && Equals(other);

	/// <inheritdoc />
	public bool Equals(GeneratorPosition other) => Index == other.Index && Offset == other.Offset;

	/// <inheritdoc />
	public override int GetHashCode() => HashCode.Combine(Index, Offset);

	/// <inheritdoc />
	public override string ToString() => $"GeneratorPosition ({Index},{Offset})";

	public static bool operator ==(GeneratorPosition gp1, GeneratorPosition gp2) => gp1.Equals(gp2);

	public static bool operator !=(GeneratorPosition gp1, GeneratorPosition gp2) => !gp1.Equals(gp2);
}
