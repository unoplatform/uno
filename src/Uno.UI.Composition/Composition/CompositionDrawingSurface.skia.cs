#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;

namespace Microsoft.UI.Composition;

public partial class CompositionDrawingSurface : ICompositionTextureSurface
{
	// Partial updates replay on top of each other for a new renderer, up to this many.
	private const int MaxReplayedUpdates = 64;

	// Everything drawn since the last full redraw. The first _rasterized of them are in _texture already.
	private readonly List<IRenderRecord> _updates = new();
	private int _rasterized;
	private bool _hasDroppedUpdates;
	private ITexture? _texture;
	private IDrawingFactory? _textureFactory;
	private (ICommandRecorder Recorder, bool IsFullRedraw)? _drawing;

	Vector2? ICompositionTextureSurface.Size
		=> _size is { Width: > 0, Height: > 0 } && (_updates.Count > 0 || _texture is not null) ? new Vector2(_size.Width, _size.Height) : null;

	/// <summary>
	/// Starts drawing, in pixels of the surface. As on WinUI, the area being drawn starts out transparent and the rest
	/// of the surface stays as it is.
	/// </summary>
	/// <param name="updateRect">The area to draw, or null for the whole surface.</param>
	internal IDrawingSession BeginDraw(Rect? updateRect = null)
	{
		if (_drawing is not null)
		{
			throw new InvalidOperationException("The surface is already being drawn.");
		}

		Rect surface = new(0, 0, _size.Width, _size.Height);
		var area = updateRect ?? surface;
		if (area.Left < 0 || area.Top < 0 || area.Right > surface.Right || area.Bottom > surface.Bottom)
		{
			throw new ArgumentException("The area to update has to be within the surface.", nameof(updateRect));
		}

		var recorder = new CommandListRecorder(_textureFactory!);
		recorder.ClipRect(area);
		recorder.Clear(global::Microsoft.UI.Colors.Transparent);
		_drawing = (recorder, area == surface);
		return recorder;
	}

	/// <summary>Ends the drawing started by <see cref="BeginDraw"/> and shows it.</summary>
	internal void EndDraw()
	{
		if (_drawing is not { } drawing)
		{
			throw new InvalidOperationException("The surface isn't being drawn.");
		}

		_drawing = null;
		var update = drawing.Recorder.Finish();
		if (drawing.IsFullRedraw)
		{
			ResetContent();
		}

		_updates.Add(update);
		OnPropertyChanged(null, isSubPropertyChange: false);
	}

	ITexture? ICompositionTextureSurface.GetTexture(IDrawingFactory factory)
	{
		if (!ReferenceEquals(factory, _textureFactory))
		{
			var isReplaced = _textureFactory is not null;
			DisposeTexture();
			_textureFactory = factory;
			if (isReplaced && _hasDroppedUpdates)
			{
				_device.RaiseRenderingDeviceReplaced();
			}
		}

		if (_rasterized < _updates.Count && _size is { Width: > 0, Height: > 0 })
		{
			var previous = _texture;
			var isDroppingUpdates = _updates.Count > MaxReplayedUpdates;
			void Render(IDrawingSession session)
			{
				if (previous is not null)
				{
					session.DrawImage(previous, 0, 0);
				}

				for (var i = _rasterized; i < _updates.Count; i++)
				{
					var count = session.Save();
					_updates[i].Replay(session);
					session.RestoreToCount(count);
				}
			}

			_texture = isDroppingUpdates
				? factory.RenderOffscreen(_size.Width, _size.Height, Render)
				: factory.RenderOffscreenDeferred(_size.Width, _size.Height, Render);
			previous?.Dispose();
			_rasterized = _updates.Count;

			if (isDroppingUpdates)
			{
				// Something that keeps updating a part of the surface must not grow forever.
				ReleaseUpdates();
				_hasDroppedUpdates = true;
			}
		}

		return _texture;
	}

	partial void ResetContent()
	{
		ReleaseUpdates();
		DisposeTexture();
		_hasDroppedUpdates = false;
		OnPropertyChanged(null, isSubPropertyChange: false);
	}

	private void ReleaseUpdates()
	{
		foreach (var update in _updates)
		{
			update.Dispose();
		}

		_updates.Clear();
		_rasterized = 0;
	}

	private void DisposeTexture()
	{
		_texture?.Dispose();
		_texture = null;
		_rasterized = 0;
	}

	private protected override void DisposeInternal()
	{
		base.DisposeInternal();
		ReleaseUpdates();
		DisposeTexture();
	}
}
