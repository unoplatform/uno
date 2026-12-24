// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference TextBlock.cpp, tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

namespace Microsoft.UI.Xaml.Controls;

partial class TextBlock
{
	/// <summary>
	/// Gets the distance between the top of the <see cref="TextBlock"/> and the
	/// baseline of its first line of text.
	/// </summary>
	public double BaselineOffset
	{
		get
		{
			GetBaselineOffset(out var baselineOffset);
			return baselineOffset;
		}
	}

	// CTextBlock::GetBaselineOffset
	//
	// Summary: Retrieve baseline offset from TextView.
	//
	// WinUI's two text paths disagree here. Its block layout (inline content, a non-default CharacterSpacing or Clip
	// trimming) counts the top padding (ContainerNode::GetBaselineAlignmentOffset); its DirectWrite fast path (Text
	// otherwise) doesn't. Uno lays out every TextBlock the same way, so it takes the block layout's value for all.
	// Before the first measure there is no layout and WinUI gives 0 (m_hasBeenMeasured is false); a measured block keeps
	// its last layout, so it keeps its baseline when collapsed or detached, as WinUI's does.
	internal void GetBaselineOffset(out float pBaselineOffset)
		=> pBaselineOffset = HasTextLayout ? (float)LayoutView.FirstLineBaseline : 0;
}
