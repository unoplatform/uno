#nullable enable

using System;
using System.Numerics;
using Microsoft.UI.Composition.Interactions;
using Uno.Extensions;
using Uno.UI.Composition;

using static Microsoft.UI.Composition.SubPropertyHelpers;

namespace Microsoft.UI.Composition
{
	public partial class Visual : CompositionObject, I3DTransformableObject
	{
		private Vector2 _size;
		private Vector3 _offset;
		private Vector2 _relativeSizeAdjustment;
		private Vector3 _relativeOffsetAdjustment;
		private Vector3 _arrangeOffset;
		private Vector3 _scale = new Vector3(1, 1, 1);
		private Vector3 _centerPoint;
		private Quaternion _orientation = Quaternion.Identity;
		private float _rotationAngle;
		private Vector3 _rotationAxis = new Vector3(0, 0, 1);
		private Matrix4x4 _transformMatrix = Matrix4x4.Identity;
		private bool _isVisible = true;
		private float _opacity = 1.0f;
		private CompositionCompositeMode _compositeMode;
		private ICompositionTarget? _compositionTarget;
		private ContainerVisual? _parent;

		internal Visual(Compositor compositor) : base(compositor)
		{
			InitializePartial();
		}

		partial void InitializePartial();

		internal VisualInteractionSource? VisualInteractionSource { get; set; }

		internal bool IsTranslationEnabled { get; set; }

		public Matrix4x4 TransformMatrix
		{
			get => _transformMatrix;
			set
			{
				var oldValue = _transformMatrix;
				if (SetProperty(ref _transformMatrix, value))
				{
					OnTransformMatrixChanged(oldValue, value);
				}
			}
		}

		partial void OnTransformMatrixChanged(Matrix4x4 oldValue, Matrix4x4 newValue);

		public Vector3 Offset
		{
			get => _offset;
			set
			{
				if (SetProperty(ref _offset, value))
				{
					OnOffsetChanged(value);
				}
			}
		}

		partial void OnOffsetChanged(Vector3 value);

		internal Vector3 ArrangeOffset
		{
			get => _arrangeOffset;
			set
			{
				if (SetProperty(ref _arrangeOffset, value))
				{
					OnArrangeOffsetChanged(value);
				}
			}
		}

		partial void OnArrangeOffsetChanged(Vector3 value);

		public bool IsVisible
		{
			get => _isVisible;
			set
			{
				if (SetProperty(ref _isVisible, value))
				{
					OnIsVisibleChanged(value);
				}
			}
		}

		partial void OnIsVisibleChanged(bool value);

		public CompositionCompositeMode CompositeMode
		{
			get => _compositeMode;
			set => SetEnumProperty(ref _compositeMode, value);
		}

		public Vector3 CenterPoint
		{
			get => _centerPoint;
			set
			{
				if (SetProperty(ref _centerPoint, value))
				{
					OnCenterPointChanged(value);
				}
			}
		}

		partial void OnCenterPointChanged(Vector3 value);

		public Vector3 Scale
		{
			get => _scale;
			set
			{
				if (SetProperty(ref _scale, value))
				{
					OnScaleChanged(value);
				}
			}
		}

		partial void OnScaleChanged(Vector3 value);

		public Quaternion Orientation
		{
			get => _orientation;
			set
			{
				if (!_orientation.Equals(value))
				{
					SetProperty(ref _orientation, value);
					OnOrientationChanged(value);
				}
			}
		}

		partial void OnOrientationChanged(Quaternion value);

		public float RotationAngleInDegrees
		{
			get => (float)MathEx.ToDegree(_rotationAngle);
			set => RotationAngle = (float)MathEx.ToRadians(value);
		}

		public float RotationAngle
		{
			get => _rotationAngle;
			set
			{
				if (!_rotationAngle.Equals(value))
				{
					SetProperty(ref _rotationAngle, value);
					OnRotationAngleChanged(value);
				}
			}
		}

		partial void OnRotationAngleChanged(float value);

		public Vector2 Size
		{
			get => _size;
			set
			{
				if (SetProperty(ref _size, value))
				{
					OnSizeChanged(value);
				}
			}
		}

		partial void OnSizeChanged(Vector2 value);

		public Vector2 RelativeSizeAdjustment
		{
			get => _relativeSizeAdjustment;
			set
			{
				if (SetProperty(ref _relativeSizeAdjustment, value))
				{
					OnRelativeSizeAdjustmentChanged();
				}
			}
		}

		partial void OnRelativeSizeAdjustmentChanged();

		public Vector3 RelativeOffsetAdjustment
		{
			get => _relativeOffsetAdjustment;
			set => SetProperty(ref _relativeOffsetAdjustment, value);
		}

		public float Opacity
		{
			get => _opacity;
			set => SetProperty(ref _opacity, value);
		}

		internal bool IsHighContrastOpacityOverrideActive { get; set; }

		public Vector3 RotationAxis
		{
			get => _rotationAxis;
			set
			{
				if (SetProperty(ref _rotationAxis, value))
				{
					OnRotationAxisChanged(value);
				}
			}
		}

		partial void OnRotationAxisChanged(Vector3 value);

		public ContainerVisual? Parent
		{
			get => _parent;
			internal set
			{
				if (!ReferenceEquals(_parent, value))
				{
					// Stop tracked animations only when the visual is being detached from a
					// parent (becoming an orphan). Stopping on attach would tear down animations
					// that were configured before the visual was inserted into the tree (a common
					// pattern with composition-driven animated visual sources, e.g. LottieGen).
					if (value is null)
					{
						StopAllAnimations();
					}
				}

				_parent = value;
#if __SKIA__
				SetMatrixDirty();
				if (_relativeSizeAdjustment != Vector2.Zero)
				{
					OnRelativeSizeAdjustmentChanged();
				}

				if (value is not null)
				{
					Compositor.TrackPendingAnimations();
				}
				SetAsNativeHostVisual(value?.IsNativeHostVisual ?? false, inherited: true);
#endif
			}
		}

		internal ICompositionTarget? CompositionTarget
		{
			get => _compositionTarget ?? Parent?.CompositionTarget; // TODO: can this be cached?
			set
			{
				_compositionTarget = value;
#if __SKIA__
				if (value is not null)
				{
					Compositor.TrackPendingAnimations();
				}
#endif
			}
		}

		private protected override void OnPropertyChangedCore(string? propertyName, bool isSubPropertyChange)
		{
			Compositor.InvalidateRender(this, translationOnly: propertyName is nameof(Offset) or nameof(ArrangeOffset) or nameof(AnchorPoint) or "ScrollTranslation" or nameof(RelativeOffsetAdjustment));
#if __SKIA__
			if (propertyName == nameof(Opacity))
			{
				InvalidateSubtreePaint();

				// Render() early-returns when Opacity is 0, so PaintStep never runs to damage the vacated
				// region. Mirror OnIsVisibleChanged and damage the last-rendered region (recursively).
				if (Opacity == 0 && CompositionTarget is { } target)
				{
					ContributeRemovalDamage(target);
				}
			}
			else if (propertyName is nameof(Clip) or LayoutClipPropertyName or nameof(TransitionClip))
			{
				// The clip reveals or hides part of this subtree while descendants keep their content and
				// transform, so they would report no damage on their own. Raise the signal Render carries down
				// to them, and drop this visual's own cached children picture — otherwise the subtree is not
				// walked at all, and no descendant gets the chance to report it.
				_clipChangedSincePaint = true;
				InvalidateParentChildrenPicture(includeSelf: true);
			}
#endif
		}

		internal override object GetAnimatableProperty(string propertyName, string subPropertyName)
		{
			if (propertyName.Equals(nameof(AnchorPoint), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, AnchorPoint);
			}
#if __SKIA__
			else if (propertyName.Equals(nameof(ScrollTranslation), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, ScrollTranslation);
			}
#endif
			else if (propertyName.Equals(nameof(CenterPoint), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector3(subPropertyName, CenterPoint);
			}
			else if (propertyName.Equals(nameof(Offset), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector3(subPropertyName, Offset);
			}
			else if (propertyName.Equals(nameof(Opacity), StringComparison.OrdinalIgnoreCase))
			{
				return Opacity;
			}
			else if (propertyName.Equals(nameof(Orientation), StringComparison.OrdinalIgnoreCase))
			{
				return GetQuaternion(subPropertyName, Orientation);
			}
			else if (propertyName.Equals(nameof(RotationAngle), StringComparison.OrdinalIgnoreCase))
			{
				return RotationAngle;
			}
			else if (propertyName.Equals(nameof(RotationAngleInDegrees), StringComparison.OrdinalIgnoreCase))
			{
				return RotationAngleInDegrees;
			}
			else if (propertyName.Equals(nameof(RotationAxis), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector3(subPropertyName, RotationAxis);
			}
			else if (propertyName.Equals(nameof(Size), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, Size);
			}
			else if (propertyName.Equals(nameof(RelativeSizeAdjustment), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, RelativeSizeAdjustment);
			}
			else if (propertyName.Equals(nameof(RelativeOffsetAdjustment), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector3(subPropertyName, RelativeOffsetAdjustment);
			}
			else if (propertyName.Equals(nameof(TransformMatrix), StringComparison.OrdinalIgnoreCase))
			{
				return GetMatrix4x4(subPropertyName, TransformMatrix);
			}
			else if (propertyName.Equals(nameof(Scale), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector3(subPropertyName, Scale);
			}
			else if (propertyName.Equals(nameof(IsVisible), StringComparison.OrdinalIgnoreCase))
			{
				return IsVisible;
			}
			else if (IsTranslationEnabled && propertyName.Equals("Translation", StringComparison.OrdinalIgnoreCase))
			{
				_ = Properties.TryGetVector3("Translation", out var translation);
				return GetVector3(subPropertyName, translation);
			}
			else
			{
				return base.GetAnimatableProperty(propertyName, subPropertyName);
			}
		}

		private protected override void SetAnimatableProperty(ReadOnlySpan<char> propertyName, ReadOnlySpan<char> subPropertyName, object? propertyValue)
		{
			if (propertyName.Equals(nameof(AnchorPoint), StringComparison.OrdinalIgnoreCase))
			{
				AnchorPoint = UpdateVector2(subPropertyName, AnchorPoint, propertyValue);
			}
#if __SKIA__
			else if (propertyName.Equals(nameof(ScrollTranslation), StringComparison.OrdinalIgnoreCase))
			{
				ScrollTranslation = UpdateVector2(subPropertyName, ScrollTranslation, propertyValue);
			}
#endif
			else if (propertyName.Equals(nameof(CenterPoint), StringComparison.OrdinalIgnoreCase))
			{
				CenterPoint = UpdateVector3(subPropertyName, CenterPoint, propertyValue);
			}
			else if (propertyName.Equals(nameof(Offset), StringComparison.OrdinalIgnoreCase))
			{
				Offset = UpdateVector3(subPropertyName, Offset, propertyValue);
			}
			else if (propertyName.Equals(nameof(Opacity), StringComparison.OrdinalIgnoreCase))
			{
				Opacity = ValidateValue<float>(propertyValue);
			}
			else if (propertyName.Equals(nameof(Orientation), StringComparison.OrdinalIgnoreCase))
			{
				Orientation = UpdateQuaternion(subPropertyName, Orientation, propertyValue);
			}
			else if (propertyName.Equals(nameof(RotationAngle), StringComparison.OrdinalIgnoreCase))
			{
				RotationAngle = ValidateValue<float>(propertyValue);
			}
			else if (propertyName.Equals(nameof(RotationAngleInDegrees), StringComparison.OrdinalIgnoreCase))
			{
				RotationAngleInDegrees = ValidateValue<float>(propertyValue);
			}
			else if (propertyName.Equals(nameof(RotationAxis), StringComparison.OrdinalIgnoreCase))
			{
				RotationAxis = UpdateVector3(subPropertyName, RotationAxis, propertyValue);
			}
			else if (propertyName.Equals(nameof(Size), StringComparison.OrdinalIgnoreCase))
			{
				Size = UpdateVector2(subPropertyName, Size, propertyValue);
			}
			else if (propertyName.Equals(nameof(RelativeSizeAdjustment), StringComparison.OrdinalIgnoreCase))
			{
				RelativeSizeAdjustment = UpdateVector2(subPropertyName, RelativeSizeAdjustment, propertyValue);
			}
			else if (propertyName.Equals(nameof(RelativeOffsetAdjustment), StringComparison.OrdinalIgnoreCase))
			{
				RelativeOffsetAdjustment = UpdateVector3(subPropertyName, RelativeOffsetAdjustment, propertyValue);
			}
			else if (propertyName.Equals(nameof(TransformMatrix), StringComparison.OrdinalIgnoreCase))
			{
				TransformMatrix = UpdateMatrix4x4(subPropertyName, TransformMatrix, propertyValue);
			}
			else if (propertyName.Equals(nameof(Scale), StringComparison.OrdinalIgnoreCase))
			{
				Scale = UpdateVector3(subPropertyName, Scale, propertyValue);
			}
			else if (propertyName.Equals(nameof(IsVisible), StringComparison.OrdinalIgnoreCase))
			{
				IsVisible = ValidateValue<bool>(propertyValue);
			}
			else if (IsTranslationEnabled && propertyName.Equals("Translation", StringComparison.OrdinalIgnoreCase))
			{
				_ = Properties.TryGetVector3("Translation", out var translation);
				Properties.InsertVector3("Translation", UpdateVector3(subPropertyName, translation, propertyValue));
				Compositor.InvalidateRender(this, translationOnly: true);
			}
			else
			{
				base.SetAnimatableProperty(propertyName, subPropertyName, propertyValue);
			}
		}
	}
}
