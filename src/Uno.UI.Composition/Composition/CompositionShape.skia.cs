#nullable enable

using System;
using System.Numerics;
using Windows.Foundation;
using Uno.Extensions;
using Uno.UI.Composition;

namespace Microsoft.UI.Composition;

public partial class CompositionShape
{
	private Matrix3x2 _combinedTransformMatrix = Matrix3x2.Identity;

	private protected Matrix3x2 CombinedTransformMatrix
	{
		get => _combinedTransformMatrix;
		private set => SetProperty(ref _combinedTransformMatrix, value);
	}

	private protected override void OnPropertyChangedCore(string? propertyName, bool isSubPropertyChange)
	{
		base.OnPropertyChangedCore(propertyName, isSubPropertyChange);

		switch (propertyName)
		{
			case nameof(TransformMatrix) or nameof(Scale) or nameof(RotationAngle) or nameof(CenterPoint) or nameof(Offset):
				// TransformMatrix is applied last, so Scale and RotationAngle act in the shape's own space.
				// LottieGen relies on this: it fuses a layer's offset and scale into TransformMatrix and
				// leaves rotation animated, which only spins in place if rotation precedes the offset.
				CombinedTransformMatrix = Transform2D.Create(default, Scale, RotationAngle, CenterPoint, Offset, TransformMatrix);
				break;
		}
	}

	internal virtual void Render(in Visual.PaintingSession session)
	{
		var transform = CombinedTransformMatrix;
		var hasTransform = !transform.IsIdentity;

		if (hasTransform)
		{
			session.Session.Save();
			session.Session.Concat(new Matrix4x4(transform));
		}

		Paint(in session);

		if (hasTransform)
		{
			session.Session.Restore();
		}
	}

	internal virtual void Paint(in Visual.PaintingSession session)
	{
	}

	internal virtual bool CanPaint() => false;

	internal virtual bool HitTest(Point point) => false;
}
