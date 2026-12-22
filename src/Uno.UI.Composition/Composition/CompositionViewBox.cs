#nullable enable

using System;
using System.Numerics;
using Windows.Foundation;

using static Microsoft.UI.Composition.SubPropertyHelpers;

namespace Microsoft.UI.Composition;

public partial class CompositionViewBox : CompositionObject
{
	private float _verticalAlignmentRatio = 0.5f;
	private CompositionStretch _stretch = CompositionStretch.Uniform;
	private Vector2 _size;
	private Vector2 _offset;
	private float _horizontalAlignmentRatio = 0.5f;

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

	/// <summary>
	/// Maps this box onto an area of the given size.
	/// </summary>
	internal Matrix3x2 GetTransform(Vector2 target)
	{
		var transform = Matrix3x2.CreateTranslation(-Offset);
		if (Size.X <= 0 || Size.Y <= 0)
		{
			return transform;
		}

		var fill = target / Size;
		var scale = Stretch switch
		{
			CompositionStretch.None => Vector2.One,
			CompositionStretch.Fill => fill,
			CompositionStretch.UniformToFill => new Vector2(Math.Max(fill.X, fill.Y)),
			_ => new Vector2(Math.Min(fill.X, fill.Y)),
		};

		return transform
			* Matrix3x2.CreateScale(scale)
			* Matrix3x2.CreateTranslation((target - Size * scale) * new Vector2(HorizontalAlignmentRatio, VerticalAlignmentRatio));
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
