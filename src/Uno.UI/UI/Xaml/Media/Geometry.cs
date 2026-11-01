using System.Drawing;
using Microsoft.UI.Xaml;
using System;
using System.ComponentModel;
using Uno.Media;
using Windows.Foundation;

using Rect = Windows.Foundation.Rect;
using Uno.UI.Composition.Drawing;

namespace Microsoft.UI.Xaml.Media
{
	[TypeConverter(typeof(GeometryConverter))]
	public partial class Geometry : DependencyObject, IDisposable
	{
		internal Geometry()
		{
			InitializeBinder();
		}

		internal event Action GeometryChanged;

		/// <summary>The objects listening to <see cref="GeometryChanged"/>: the users of this geometry.</summary>
		internal Delegate[] GetGeometryChangedListeners() => GeometryChanged?.GetInvocationList() ?? Array.Empty<Delegate>();

		private protected void RaiseGeometryChanged()
			=> GeometryChanged?.Invoke();

		public static implicit operator Geometry(string data)
		{
			return Parsers.ParseGeometry(data);
		}

		public Rect Bounds => ComputeBounds();

		public static Geometry Empty => new PathGeometry();

		public static double StandardFlatteningTolerance => 0.25;

		private protected virtual Rect ComputeBounds()
		{
			throw new NotImplementedException($"Bounds property is not implemented on {GetType().Name}.");
		}

		#region Transform

		public Transform Transform
		{
			get => (Transform)this.GetValue(TransformProperty);
			set => this.SetValue(TransformProperty, value);
		}

		public static DependencyProperty TransformProperty { get; } =
			DependencyProperty.Register(
				"Transform",
				typeof(Transform),
				typeof(Geometry),
				new FrameworkPropertyMetadata(default(Transform), propertyChangedCallback: (s, args) => ((Geometry)s).OnTransformChanged(args))
			);

		private IDisposable _transformChangedRegistration;

		private void OnTransformChanged(DependencyPropertyChangedEventArgs args)
		{
			RaiseGeometryChanged();

			// Weak registration: a transform shared across geometries must not root the discarded ones, and through
			// their GeometryChanged handlers the paths and clipped elements using them.
			_transformChangedRegistration?.Dispose();
			_transformChangedRegistration = (args.NewValue as Transform)?.RegisterChanged(OnTransformSubChanged);
		}

		private void OnTransformSubChanged(object sender, EventArgs e)
			=> RaiseGeometryChanged();

		#endregion

		public virtual void Dispose() { throw new InvalidOperationException(); }

#nullable enable
		// TODO: Can we mark Geometry and GetGeometry method as abstract?
		// While this will diverge from UWP, it doesn't seem to matter whether it's abstract or not because
		// this class doesn't have public constructors in UWP, which makes it not-inheritable either way.
		internal virtual IGeometry? GetGeometry() => throw new NotSupportedException($"Geometry {this} is not supported");

		/// <remarks>
		/// Note: Try not to depend on this. See the note in <see cref="Microsoft.UI.Composition.CompositionSpriteShape.NegativeFillGeometry"/>
		/// </remarks>
		internal virtual IGeometry? GetFilledGeometry() => null;

		/// <summary>
		/// Returns the geometry with the <see cref="Transform"/> applied, if any.
		/// </summary>
		internal IGeometry? GetTransformedGeometry() => ApplyTransform(GetGeometry());

		/// <summary>
		/// Returns the filled geometry with the <see cref="Transform"/> applied, if any.
		/// </summary>
		internal IGeometry? GetTransformedFilledGeometry() => ApplyTransform(GetFilledGeometry());

		private IGeometry? ApplyTransform(IGeometry? geometry)
		{
			if (geometry is null)
			{
				return null;
			}

			if (Transform is { MatrixCore: var matrix } && !matrix.IsIdentity)
			{
				return geometry.Transform(matrix);
			}

			return geometry;
		}
#nullable disable
	}
}
