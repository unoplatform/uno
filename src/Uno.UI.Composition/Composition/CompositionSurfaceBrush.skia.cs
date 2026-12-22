#nullable enable

using System.Numerics;
using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;
using System.Diagnostics.CodeAnalysis;
using Uno.Extensions;

namespace Microsoft.UI.Composition
{
	public partial class CompositionSurfaceBrush : CompositionBrush, ISizedBrush
	{
		private global::Windows.UI.Color? _monochromeColor;

		internal global::Windows.UI.Color? MonochromeColor
		{
			get => _monochromeColor;
			set => SetObjectProperty(ref _monochromeColor, value);
		}

		internal override bool RequiresRepaintOnEveryFrame => Surface is IPaintableSurface;

		Vector2? ISizedBrush.Size => Surface switch
		{
			IPaintableSurface skiaSurface => skiaSurface.Size,
			_ when TryGetTextureSurface(Surface, out var textureSurface) => textureSurface.Size,
			_ => null
		};

		private Rect GetArrangedImageRect(Size sourceSize, Rect targetRect)
		{
			var size = GetArrangedImageSize(sourceSize, new Size(targetRect.Width, targetRect.Height));

			var point = new Point(targetRect.Left, targetRect.Top);
			point.X += (targetRect.Width - size.Width) * HorizontalAlignmentRatio;
			point.Y += (targetRect.Height - size.Height) * VerticalAlignmentRatio;
			return new Rect(point, size);
		}

		private Size GetArrangedImageSize(Size sourceSize, Size targetSize)
		{
			var sourceAspectRatio = sourceSize.AspectRatio();
			var targetAspectRatio = targetSize.AspectRatio();
			switch (Stretch)
			{
				default:
				case CompositionStretch.None:
					return sourceSize;
				case CompositionStretch.Fill:
					return targetSize;
				case CompositionStretch.Uniform:
					return targetAspectRatio > sourceAspectRatio
						? new Size(sourceSize.Width * targetSize.Height / sourceSize.Height, targetSize.Height)
						: new Size(targetSize.Width, sourceSize.Height * targetSize.Width / sourceSize.Width);
				case CompositionStretch.UniformToFill:
					return targetAspectRatio < sourceAspectRatio
						? new Size(sourceSize.Width * targetSize.Height / sourceSize.Height, targetSize.Height)
						: new Size(targetSize.Width, sourceSize.Height * targetSize.Width / sourceSize.Width);
			}
		}

		private static bool TryGetTextureSurface(ICompositionSurface? surface, [NotNullWhen(true)] out ICompositionTextureSurface? textureSurface)
		{
			textureSurface = surface as ICompositionTextureSurface ?? (surface as ICompositionImageSurfaceProvider)?.ImageSurface;
			return textureSurface is not null;
		}

		// Rows R, G, B, A of a 4x5 color matrix (last column the bias) scaling alpha alone.
		private static float[] OpacityMatrix(float opacity) =>
		[
			1, 0, 0, 0, 0,
			0, 1, 0, 0, 0,
			0, 0, 1, 0, 0,
			0, 0, 0, opacity, 0,
		];

		internal override bool CanPaint() => TryGetTextureSurface(Surface, out _) || Surface is IPaintableSurface;

		internal override bool TryPaint(IDrawingSession session, float opacity, Rect bounds)
		{
			if (bounds.Width <= 0 || bounds.Height <= 0)
			{
				return true;
			}

			if (Surface is IPaintableSurface paintableSurface)
			{
				if (opacity <= 0)
				{
					return true;
				}

				var count = session.Save();
				session.ClipRect(bounds);
				// Paintable surfaces (e.g. SVG) draw straight into the session: apply the opacity through a layer
				using var fade = opacity < 1 ? session.Factory.CreateColorMatrixColorFilter(OpacityMatrix(opacity)) : null;
				if (fade is not null)
				{
					session.SaveLayer(fade);
				}
				paintableSurface.Paint(session, bounds);
				session.RestoreToCount(count);
				return true;
			}

			if (!TryGetTextureSurface(Surface, out var textureSurface))
			{
				return false;
			}

			// Size comes from the current frame's IImage or a directly-retained texture (SVG) — never dereference
			// Image, which is null for a texture-backed surface.
			if (textureSurface.Size is not { } sourceSize)
			{
				return true;
			}

			var backgroundArea = GetArrangedImageRect(new Size(sourceSize.X, sourceSize.Y), bounds);
			if (backgroundArea.Width <= 0 || backgroundArea.Height <= 0)
			{
				return true;
			}

			// RelativeTransform is applied to the brush's output before it's mapped to the paint area;
			// Transform is applied after. (See the WPF brush-transform docs.)
			var matrix = Matrix3x2.Identity;
			matrix *= Matrix3x2.CreateScale((float)(backgroundArea.Width / sourceSize.X), (float)(backgroundArea.Height / sourceSize.Y));
			matrix *= Matrix3x2.CreateTranslation((float)backgroundArea.Left, (float)backgroundArea.Top);
			var boundsSize = new Vector2((float)bounds.Width, (float)bounds.Height);
			matrix *= Transform2D.Create(AnchorPoint * boundsSize, Scale, RotationAngle, CenterPoint, Offset, TransformMatrix);
			matrix *= Matrix3x2.CreateScale((float)bounds.Width, (float)bounds.Height).Inverse();
			matrix *= RelativeTransform;
			matrix *= Matrix3x2.CreateScale((float)bounds.Width, (float)bounds.Height);

			if (textureSurface.GetTexture(session.Factory) is not { } texture)
			{
				return true;
			}

			session.Save();

			// The surface can reach outside of what is painted, by its stretch or its transform.
			var painted = matrix.Transform(new Rect(0, 0, sourceSize.X, sourceSize.Y));
			if (painted.Left < bounds.Left - 0.01 || painted.Top < bounds.Top - 0.01 || painted.Right > bounds.Right + 0.01 || painted.Bottom > bounds.Bottom + 0.01)
			{
				session.ClipRect(bounds);
			}

			session.Concat(new Matrix4x4(matrix));
			if (MonochromeColor is { } color)
			{
				// Recolor the image to a single tint (its coverage kept), with opacity folded into the tint alpha.
				var faded = global::Windows.UI.Color.FromArgb((byte)(color.A * opacity), color.R, color.G, color.B);
				using var colorFilter = session.Factory.CreateTintColorFilter(faded);
				session.DrawImage(texture, 0, 0, colorFilter);
			}
			else
			{
				session.DrawImage(texture, 0, 0, opacity: opacity);
			}
			session.Restore();
			return true;
		}
	}
}
