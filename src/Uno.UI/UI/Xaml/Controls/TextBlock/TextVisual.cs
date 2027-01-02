using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Uno;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.UI.Xaml;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;

#nullable enable

namespace Microsoft.UI.Composition
{
	internal class TextVisual : ContainerVisual
	{
		private readonly WeakReference<TextBlock> _owner;

		public TextVisual(Compositor compositor, TextBlock owner) : base(compositor)
		{
			_owner = new WeakReference<TextBlock>(owner);
		}

		internal override void Paint(in PaintingSession session)
		{
			if (_owner.TryGetTarget(out var owner))
			{
				owner.Draw(in session);
			}
		}

		internal override bool CanPaint() => true;

		// Text is drawn from the parsed layout, which repaints when it changes (TextBlock.ParsedText), not from the
		// arranged size: a block resized while its lines stay the same keeps its recording, as a move does.
		private protected override void OnPropertyChangedCore(string? propertyName, bool isSubPropertyChange)
		{
			if (propertyName is nameof(Size))
			{
				Compositor.InvalidateRender(this, translationOnly: true);
				return;
			}

			base.OnPropertyChangedCore(propertyName, isSubPropertyChange);
		}

		// As on WinUI, a wrapped line's trailing whitespace is highlighted past the block's width, and a line shorter than
		// its glyphs highlights past its height: so it doesn't paint within its size. Damage and culling use these bounds,
		// or such a highlight is never repainted away, or not painted at all when the block itself is outside a clip.
		private protected override bool TryBuildPaintedBounds(out Rect bounds)
		{
			// A resize keeps these cached bounds (see OnPropertyChangedCore), so the size in them can be out of date. That is fine:
			// what Draw paints follows the lines below, not the size.
			bounds = new Rect(0, 0, Math.Max(0f, EffectiveSize.X), Math.Max(0f, EffectiveSize.Y));
			if (_owner.TryGetTarget(out var owner) && owner.ParsedText is UnicodeText text)
			{
				var painted = text.GetPaintedExtent().extent;
				painted.X += owner.Padding.Left;
				painted.Y += owner.Padding.Top;
				bounds.Union(painted);
			}
			return true;
		}

		private protected override bool TryGetLocalPaintBounds(out Rect bounds) => TryGetPaintedBounds(out bounds);

		// Draw rounds backgrounds and highlights to whole pixels and makes neighbors overlap, so they reach up to a pixel past
		// their line. A glyph is hinted anew for a scaled display, which moves its edges about as much. Only repaints need that
		// pixel. In the bounds, it would take text flush with a shadowed border's edge out of the border, and the shadow off its
		// fast path.
		internal override float DamageRegionSamplingMargin
			=> _owner.TryGetTarget(out var owner) && owner.ParsedText is UnicodeText text ? 1 + text.GetPaintedExtent().slack : 1;
	}
}
