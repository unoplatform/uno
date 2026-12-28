#nullable enable

using System;
using System.Numerics;
using Windows.Foundation;

using static Microsoft.UI.Composition.SubPropertyHelpers;

namespace Microsoft.UI.Composition;

public partial class CompositionViewBox : CompositionObject
{
	private float _verticalAlignmentRatio;
	private CompositionStretch _stretch;
	private Vector2 _size;
	private Vector2 _offset;
	private float _horizontalAlignmentRatio;

	internal CompositionViewBox(Compositor compositor) : base(compositor)
	{
	}

	public float VerticalAlignmentRatio
	{
		get => _verticalAlignmentRatio;
		set => SetProperty(ref _verticalAlignmentRatio, value);
	}

	public CompositionStretch Stretch
	{
		get => _stretch;
		set => SetEnumProperty(ref _stretch, value);
	}

	public Vector2 Size
	{
		get => _size;
		set => SetProperty(ref _size, value);
	}

	public Vector2 Offset
	{
		get => _offset;
		set => SetProperty(ref _offset, value);
	}

	public float HorizontalAlignmentRatio
	{
		get => _horizontalAlignmentRatio;
		set => SetProperty(ref _horizontalAlignmentRatio, value);
	}

	internal Rect GetRect()
		=> new(
			x: Offset.X,
			y: Offset.Y,
			width: Size.X,
			height: Size.Y);

	internal override object GetAnimatableProperty(string propertyName, string subPropertyName)
	{
		if (propertyName.Equals(nameof(Size), StringComparison.OrdinalIgnoreCase))
		{
			return GetVector2(subPropertyName, Size);
		}
		else if (propertyName.Equals(nameof(Offset), StringComparison.OrdinalIgnoreCase))
		{
			return GetVector2(subPropertyName, Offset);
		}
		else if (propertyName.Equals(nameof(HorizontalAlignmentRatio), StringComparison.OrdinalIgnoreCase))
		{
			return HorizontalAlignmentRatio;
		}
		else if (propertyName.Equals(nameof(VerticalAlignmentRatio), StringComparison.OrdinalIgnoreCase))
		{
			return VerticalAlignmentRatio;
		}
		else
		{
			return base.GetAnimatableProperty(propertyName, subPropertyName);
		}
	}

	private protected override void SetAnimatableProperty(ReadOnlySpan<char> propertyName, ReadOnlySpan<char> subPropertyName, object? propertyValue)
	{
		if (propertyName.Equals(nameof(Size), StringComparison.OrdinalIgnoreCase))
		{
			Size = UpdateVector2(subPropertyName, Size, propertyValue);
		}
		else if (propertyName.Equals(nameof(Offset), StringComparison.OrdinalIgnoreCase))
		{
			Offset = UpdateVector2(subPropertyName, Offset, propertyValue);
		}
		else if (propertyName.Equals(nameof(HorizontalAlignmentRatio), StringComparison.OrdinalIgnoreCase))
		{
			HorizontalAlignmentRatio = ValidateValue<float>(propertyValue);
		}
		else if (propertyName.Equals(nameof(VerticalAlignmentRatio), StringComparison.OrdinalIgnoreCase))
		{
			VerticalAlignmentRatio = ValidateValue<float>(propertyValue);
		}
		else
		{
			base.SetAnimatableProperty(propertyName, subPropertyName, propertyValue);
		}
	}
}
