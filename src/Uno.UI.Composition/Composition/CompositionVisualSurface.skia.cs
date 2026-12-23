#nullable enable

using System;
using System.Numerics;
using Uno.Disposables;
using Uno.UI.Composition;

namespace Microsoft.UI.Composition
{
	public partial class CompositionVisualSurface : CompositionObject, ICompositionSurface, IPaintableSurface
	{
		private bool _isPainting;

		void IPaintableSurface.Paint(global::Uno.UI.Composition.Drawing.IDrawingSession session, float opacity, global::Windows.Foundation.Rect bounds)
		{
			// A source that contains this surface would paint itself endlessly.
			if (SourceVisual is not { } sourceVisual || _isPainting)
			{
				return;
			}

			_isPainting = true;
			int save = session.Save();
			try
			{
				// Note that this is applied before the SourceOffset translates the canvas' matrix, so
				var size = (this as IPaintableSurface).Size;
				session.ClipRect(new global::Windows.Foundation.Rect(0, 0, size.X, size.Y));

				// The source is shown without its own opacity and that of its ancestors. But visuals cache what they paint with
				// that opacity in it, so to share the cache this walk uses it as well, and takes it back out of the result.
				// Fully transparent, the source isn't rendered elsewhere, and there is nothing to share.
				var sourceOpacity = sourceVisual.GetTotalOpacity();
				if (sourceOpacity == 0)
				{
					sourceOpacity = 1f;
				}

				var surfaceOpacity = opacity / sourceOpacity;
				using var opacityFilter = surfaceOpacity == 1f ? null : session.Factory.CreateColorMatrixColorFilter(
				[
					1, 0, 0, 0, 0,
					0, 1, 0, 0, 0,
					0, 0, 1, 0, 0,
					0, 0, 0, surfaceOpacity, 0,
				]);
				if (opacityFilter is not null)
				{
					session.SaveLayer(opacityFilter);
				}

				sourceVisual.RenderRootVisual(session, SourceOffset, opacityOverride: sourceOpacity);
			}
			finally
			{
				session.RestoreToCount(save);
				_isPainting = false;
			}
		}

		Vector2 IPaintableSurface.Size => SourceSize switch
		{
			{ X: > 0.0f, Y: > 0.0f } => SourceSize,
			_ => SourceVisual switch
			{
				{ EffectiveSize: { X: > 0.0f, Y: > 0.0f } } => SourceVisual.EffectiveSize,
				_ => new Vector2(1000, 1000)
			}
		};
	}
}
