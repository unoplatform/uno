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

		internal TextBlock? TextOwner => _owner.TryGetTarget(out var owner) ? owner : null;

		internal override void Paint(in PaintingSession session)
		{
			if (_owner.TryGetTarget(out var owner))
			{
				owner.Draw(in session);
			}
		}

		internal override bool CanPaint() => true;

		internal override bool PaintsWithinOwnSize => true;

		// Text is drawn from the parsed layout, which repaints when it changes (TextBlock.ParsedText), not from the
		// arranged size: a block resized while its lines stay the same keeps its recording, as a move does. Mirrored
		// text is the exception: its layout view mirrors it back across the arranged width. So is a Clip line that may be
		// cut, at the text area's end, at the old width or the new one.
		private protected override void OnPropertyChangedCore(string? propertyName, bool isSubPropertyChange)
		{
			if (propertyName is nameof(Size) && (TextOwner is not { } owner || (!owner.IsTextMirrored && !owner.CutMayDependOnArrangedWidth())))
			{
				Compositor.InvalidateRender(this, translationOnly: true);
				return;
			}

			base.OnPropertyChangedCore(propertyName, isSubPropertyChange);
		}
	}
}
