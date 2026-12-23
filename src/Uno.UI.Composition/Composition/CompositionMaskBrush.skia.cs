#nullable enable

using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;

namespace Microsoft.UI.Composition
{
	public partial class CompositionMaskBrush : CompositionBrush
	{
		internal override bool RequiresRepaintOnEveryFrame => Source is not null && (Source.RequiresRepaintOnEveryFrame || (Mask?.RequiresRepaintOnEveryFrame ?? false));
		internal override bool HasLiveContent => Source is not null && (Source.HasLiveContent || (Mask?.HasLiveContent ?? false));
		internal override float DamageRegionSamplingMargin => global::System.Math.Max(Source?.DamageRegionSamplingMargin ?? 0, Mask?.DamageRegionSamplingMargin ?? 0);

		internal override bool TryPaint(IDrawingSession session, float opacity, Rect bounds)
		{
			if (Source is null)
			{
				return true;
			}

			// Without a mask, WinUI draws the source as it is.
			if (Mask is null)
			{
				return Source.TryPaint(session, opacity, bounds);
			}

			// The first SaveLayer + Clear creates a clean offscreen surface for the source, without having to
			// manage an SKSurface ourselves. The second layer with DstIn keeps only the source pixels covered
			// by the mask's alpha, producing the masking effect. Layer paints are opaque (alpha only modulates).
			session.SaveLayer();
			session.ClipRect(bounds);
			session.Clear(global::Microsoft.UI.Colors.Transparent);
			Source.TryPaint(session, opacity, bounds);
			session.SaveLayerMask();
			// The source has the opacity already, and the mask multiplies it.
			Mask.TryPaint(session, 1f, bounds);
			session.Restore();
			session.Restore();
			return true;
		}

		internal override bool CanPaint() => (Source?.CanPaint() ?? false) || (Mask?.CanPaint() ?? false);
	}
}
