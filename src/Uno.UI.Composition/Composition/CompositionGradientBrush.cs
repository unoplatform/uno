#nullable enable

using System;
using System.Numerics;
using Uno.Extensions;
using Uno.UI.Composition;

using static Microsoft.UI.Composition.SubPropertyHelpers;

namespace Microsoft.UI.Composition
{
	public partial class CompositionGradientBrush : CompositionBrush, I2DTransformableObject
	{
		private CompositionGradientExtendMode _extendMode;
		private CompositionMappingMode _mappingMode = CompositionMappingMode.Relative;
		private Matrix3x2 _transformMatrix = Matrix3x2.Identity;
		private Matrix3x2 _relativeTransformMatrix = Matrix3x2.Identity;
		private Vector2 _scale = new Vector2(1, 1);
		private float _rotationAngle;
		private Vector2 _offset;
		private Vector2 _centerPoint;
		private Vector2 _anchorPoint;

		internal CompositionGradientBrush(Compositor compositor)
			: base(compositor)
		{
			ColorStops = new CompositionColorGradientStopCollection(this);
		}

		public CompositionColorGradientStopCollection ColorStops { get; }

		public CompositionGradientExtendMode ExtendMode
		{
			get => _extendMode;
			set => SetEnumProperty(ref _extendMode, value);
		}

		public CompositionMappingMode MappingMode
		{
			get => _mappingMode;
			set => SetEnumProperty(ref _mappingMode, value);
		}

		public Matrix3x2 TransformMatrix
		{
			get => _transformMatrix;
			set => SetProperty(ref _transformMatrix, value);
		}

		public Vector2 Scale
		{
			get => _scale;
			set => SetProperty(ref _scale, value);
		}

		public float RotationAngleInDegrees
		{
			get => (float)MathEx.ToDegree(_rotationAngle);
			set => RotationAngle = (float)MathEx.ToRadians(value);
		}

		public float RotationAngle
		{
			get => _rotationAngle;
			set => SetProperty(ref _rotationAngle, value);
		}

		public Vector2 Offset
		{
			get => _offset;
			set => SetProperty(ref _offset, value);
		}

		/// <summary>The point of the painted area, as a fraction of its size, that <see cref="Offset"/> places.</summary>
		public Vector2 AnchorPoint
		{
			get => _anchorPoint;
			set => SetProperty(ref _anchorPoint, value);
		}

		public Vector2 CenterPoint
		{
			get => _centerPoint;
			set => SetProperty(ref _centerPoint, value);
		}

		internal Matrix3x2 RelativeTransformMatrix
		{
			get => _relativeTransformMatrix;
			set => SetProperty(ref _relativeTransformMatrix, value);
		}

		internal void InvalidateColorStops()
		{
			OnPropertyChanged(nameof(ColorStops), true);
		}

		internal override object GetAnimatableProperty(string propertyName, string subPropertyName)
		{
			if (propertyName.Equals(nameof(Offset), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, Offset);
			}
			else if (propertyName.Equals(nameof(AnchorPoint), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, AnchorPoint);
			}
			else if (propertyName.Equals(nameof(CenterPoint), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, CenterPoint);
			}
			else if (propertyName.Equals(nameof(Scale), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, Scale);
			}
			else if (propertyName.Equals(nameof(RotationAngle), StringComparison.OrdinalIgnoreCase))
			{
				return RotationAngle;
			}
			else if (propertyName.Equals(nameof(RotationAngleInDegrees), StringComparison.OrdinalIgnoreCase))
			{
				return RotationAngleInDegrees;
			}
			else if (propertyName.Equals(nameof(TransformMatrix), StringComparison.OrdinalIgnoreCase))
			{
				return GetMatrix3x2(subPropertyName, TransformMatrix);
			}
			else
			{
				return base.GetAnimatableProperty(propertyName, subPropertyName);
			}
		}

		private protected override void SetAnimatableProperty(ReadOnlySpan<char> propertyName, ReadOnlySpan<char> subPropertyName, object? propertyValue)
		{
			if (propertyName.Equals(nameof(Offset), StringComparison.OrdinalIgnoreCase))
			{
				Offset = UpdateVector2(subPropertyName, Offset, propertyValue);
			}
			else if (propertyName.Equals(nameof(AnchorPoint), StringComparison.OrdinalIgnoreCase))
			{
				AnchorPoint = UpdateVector2(subPropertyName, AnchorPoint, propertyValue);
			}
			else if (propertyName.Equals(nameof(CenterPoint), StringComparison.OrdinalIgnoreCase))
			{
				CenterPoint = UpdateVector2(subPropertyName, CenterPoint, propertyValue);
			}
			else if (propertyName.Equals(nameof(Scale), StringComparison.OrdinalIgnoreCase))
			{
				Scale = UpdateVector2(subPropertyName, Scale, propertyValue);
			}
			else if (propertyName.Equals(nameof(RotationAngle), StringComparison.OrdinalIgnoreCase))
			{
				RotationAngle = ValidateValue<float>(propertyValue);
			}
			else if (propertyName.Equals(nameof(RotationAngleInDegrees), StringComparison.OrdinalIgnoreCase))
			{
				RotationAngleInDegrees = ValidateValue<float>(propertyValue);
			}
			else if (propertyName.Equals(nameof(TransformMatrix), StringComparison.OrdinalIgnoreCase))
			{
				TransformMatrix = UpdateMatrix3x2(subPropertyName, TransformMatrix, propertyValue);
			}
			else
			{
				base.SetAnimatableProperty(propertyName, subPropertyName, propertyValue);
			}
		}

		private protected override void OnPropertyChangedCore(string? propertyName, bool isSubPropertyChange)
		{
			switch (propertyName)
			{
				case nameof(ColorStops):
					OnColorStopsChanged(ColorStops);
					break;
				case nameof(ExtendMode):
					OnExtendModeChanged(ExtendMode);
					break;
				case nameof(MappingMode):
					OnMappingModeChanged(MappingMode);
					break;
				default:
					break;
			}
		}

		partial void OnExtendModeChanged(CompositionGradientExtendMode extendMode);
		partial void OnColorStopsChanged(CompositionColorGradientStopCollection colorStops);
		partial void OnMappingModeChanged(CompositionMappingMode mappingMode);
	}
}
