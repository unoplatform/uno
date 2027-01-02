#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Windows.Foundation;
using Windows.UI.Core;
using Uno.Extensions;

namespace Microsoft.UI.Xaml.Media
{
	/// <summary>
	/// Transform :  Based on the WinRT Transform
	///
	/// https://msdn.microsoft.com/en-us/library/system.windows.media.transform(v=vs.110).aspx
	/// </summary>
	// Transform isn't supposed to be abstract, but since the constructor is private protected, it
	// cannot be subclassed outside of Uno. So it doesn't matter much whether it's abstract or not.
	// We keep it abstract for now to force subclasses to implement the abstract method ToMatrix.
	public abstract partial class Transform : GeneralTransform, IShareableDependencyObject
	{
		private bool _isClone;

		private protected Transform()
		{
		}

		bool IShareableDependencyObject.IsClone => _isClone;

		DependencyObject IShareableDependencyObject.Clone() => Clone();

		/// <summary>
		/// Creates a copy with the current values of this transform (CNoParentShareableDependencyObject::Clone).
		/// </summary>
		internal Transform Clone()
		{
			var clone = CloneCore();
			clone._isClone = true;
			return clone;
		}

		private protected abstract Transform CloneCore();

		protected static PropertyChangedCallback NotifyChangedCallback { get; } = (snd, args) =>
		{
			if (snd is Transform transform)
			{
				transform.NotifyChanged();
			}
		};

		private WeakEventHelper.WeakEventCollection? _changedHandlers;

		/// <summary>
		/// Registers a handler notified when a value of this transform changes (usually this means that the
		/// <see cref="MatrixCore"/> has been updated), without keeping the handler's target alive: a transform can be
		/// shared (Style setter, resource) and outlive the elements, brushes, geometries and groups that use it.
		/// </summary>
		/// <returns>A disposable that keeps the registration alive; dispose it to unregister.</returns>
		internal IDisposable RegisterChanged(EventHandler handler)
			=> WeakEventHelper.RegisterEvent(
				_changedHandlers ??= new(),
				handler,
				(h, s, e) => (h as EventHandler)?.Invoke(s, (EventArgs)e!));

		protected void NotifyChanged()
		{
			MatrixCore = ToMatrix(new Point(0, 0));
			_changedHandlers?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>
		/// The matrix used by this transformation
		/// </summary>
		/// <remarks>This matrix does not include any origin point (i.e. equivalent to `.ToMatrix(default(Point))`)</remarks>
		internal Matrix3x2 MatrixCore { get; private set; } = Matrix3x2.Identity;

		/// <summary>
		/// Converts the transform to a standard transform matrix
		/// </summary>
		/// <param name="relativeOrigin">The origin of the transform relative to the <paramref name="viewSize"/>.</param>
		/// <param name="viewSize">The size of the view to transform, in virtual pixels</param>
		/// <returns>An affine matrix of the transformation</returns>
		internal Matrix3x2 ToMatrix(Point relativeOrigin, Size viewSize)
			=> ToMatrix(new Point(relativeOrigin.X * viewSize.Width, relativeOrigin.Y * viewSize.Height));

		/// <summary>
		/// Converts the transform to a standard transform matrix
		/// </summary>
		/// <param name="absoluteOrigin">The absolute origin of the transform, in virtual pixels.</param>
		/// <returns>An affine matrix of the transformation</returns>
		internal abstract Matrix3x2 ToMatrix(Point absoluteOrigin);

		#region GeneralTransform overrides
		/// <inheritdoc />
		protected override GeneralTransform InverseCore
		{
			get
			{
				var matrix = MatrixCore;
				if (matrix.IsIdentity)
				{
					return this;
				}
				else
				{
					// The Inverse transform is not expected to reflect future changes on this transform
					// It means that it's acceptable to capture the current 'Matrix'
					return new MatrixTransform
					{
						Matrix = new Matrix(matrix.Inverse())
					};
				}
			}
		}

		/// <inheritdoc />
		protected override bool TryTransformCore(Point inPoint, out Point outPoint)
		{
			var matrix = MatrixCore;
			if (matrix.IsIdentity)
			{
				outPoint = inPoint;
				return false;
			}
			else
			{
				outPoint = matrix.Transform(inPoint);
				return true;
			}
		}

		/// <inheritdoc />
		protected override Rect TransformBoundsCore(Rect rect)
		{
			return MatrixCore.Transform(rect);
		}

		/// <inheritdoc />
		internal override bool TryTransformInverse(Point inPoint, out Point outPoint)
		{
			if (!TryGetInverseMatrix(out var inverse))
			{
				outPoint = inPoint;
				return false;
			}

			outPoint = inverse.Transform(inPoint);
			return true;
		}

		/// <inheritdoc />
		internal override bool TryTransformBoundsInverse(Rect rect, out Rect outRect)
		{
			if (!TryGetInverseMatrix(out var inverse))
			{
				outRect = rect;
				return false;
			}

			outRect = inverse.Transform(rect);
			return true;
		}

		/// <summary>
		/// Inverts <see cref="MatrixCore"/> without allocating an intermediate <see cref="MatrixTransform"/>.
		/// </summary>
		private bool TryGetInverseMatrix(out Matrix3x2 inverse)
		{
			var matrix = MatrixCore;
			if (matrix.IsIdentity)
			{
				inverse = Matrix3x2.Identity;
				return true;
			}

			return Matrix3x2.Invert(matrix, out inverse);
		}
		#endregion
	}
}


