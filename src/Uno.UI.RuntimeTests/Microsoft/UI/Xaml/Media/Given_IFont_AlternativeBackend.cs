#nullable enable

using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

#if __SKIA__
using System.Buffers.Binary;
using System.Threading.Tasks;
using SkiaSharp;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_IFont_AlternativeBackend
	{
#if __SKIA__
		// Proves IFont is backend-neutral: ManagedFont — a SkiaSharp-free implementation that reads glyph outlines
		// straight from the sfnt tables and emits them through the neutral IPathBuilder — produces the same outline
		// the Skia backend does for the same font+glyph, for both simple and composite (accented) glyphs.
		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		public void Alternative_Font_Backend_Matches_Skia_Outline()
		{
			const float size = 64f;

			// Skia is used only as a byte source (like reading a font file); it does no outline work here.
			if (!TryFindGlyfFont(size, out var typeface, out var managed))
			{
				Assert.Inconclusive("No TrueType 'glyf' font available in this environment; the IFont outline-parity seam was not exercised.");
				return;
			}

			using (typeface)
			{
				using var skFont = new SKFont(typeface, size) { Hinting = SKFontHinting.None };
				var skiaFont = new SkiaFont(skFont, new SkiaFontFace(skFont.Typeface));

				var matched = 0;
				var compositeMatched = 0;
				// Latin letters + accented letters (the accented ones are composite glyphs in most TrueType fonts).
				foreach (var ch in "loHITnx0éñüàçÅ")
				{
					var shaped = skFont.GetGlyphs(ch.ToString());
					if (shaped.Length != 1 || shaped[0] == 0)
					{
						continue; // not present in this font
					}

					var glyph = new ushort[] { shaped[0] };
					var position = new Vector2[] { Vector2.Zero };

					// Not disposed: these are the fonts' cache-owned per-glyph outlines (see GlyphOutlineRef).
					var alternativeOutline = BuildOutline(managed, glyph, position);
					var skiaOutline = BuildOutline(skiaFont, glyph, position);

					var a = alternativeOutline.Bounds;
					var s = skiaOutline.Bounds;
					if (s.Width <= 0 || s.Height <= 0)
					{
						continue; // no ink (e.g. a space) — nothing to compare
					}

					var composite = managed.IsCompositeGlyph(shaped[0]);
					Console.WriteLine($"[AltFontBackend] '{ch}' composite={composite} skia={s} alt={a}");

					// Two independent readers of the same font, same size, same neutral geometry space: the outlines
					// must land in the same place (small tolerance for curve-bounds rounding).
					const double tol = 1.0;
					Assert.AreEqual(s.Left, a.Left, tol, $"Left mismatch for '{ch}': skia={s}, alt={a}");
					Assert.AreEqual(s.Top, a.Top, tol, $"Top mismatch for '{ch}': skia={s}, alt={a}");
					Assert.AreEqual(s.Right, a.Right, tol, $"Right mismatch for '{ch}': skia={s}, alt={a}");
					Assert.AreEqual(s.Bottom, a.Bottom, tol, $"Bottom mismatch for '{ch}': skia={s}, alt={a}");

					matched++;
					if (composite)
					{
						compositeMatched++;
					}
				}

				Assert.IsTrue(matched >= 2, $"expected to validate several glyphs, only matched {matched}");
				Assert.IsTrue(compositeMatched >= 1, "expected to validate at least one composite (accented) glyph");
			}
		}

		// HarfBuzz reports y_offset y-up, while GlyphRun offsets are y-down, so an acute that GPOS raises above
		// the base letter must come back with a negative Y from both backends.
		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25289")]
		public void When_Shaping_Combining_Mark_Then_Raised_Mark_Has_Negative_Y_Offset()
		{
			const float size = 64f;
			const string text = "X\u0301";

			foreach (var candidate in EnumerateTypefaces())
			{
				if (candidate is null)
				{
					continue;
				}

				using (candidate)
				{
					using var skFont = new SKFont(candidate, size);
					var skiaRun = new SkiaFont(skFont, new SkiaFontFace(skFont.Typeface)).Shape(text, TextDirection.LeftToRight);

					// Only fonts whose GPOS moves the mark vertically exercise the conversion.
					if (skiaRun.Count != 2 || skiaRun.Offsets[1].Y == 0)
					{
						continue;
					}

					Console.WriteLine($"[MarkOffset] using font '{candidate.FamilyName}', skia mark offset={skiaRun.Offsets[1]}");
					Assert.IsTrue(skiaRun.Offsets[1].Y < 0, $"SkiaFont pushed the acute down: {skiaRun.Offsets[1]}");

					var data = ReadFontBytes(candidate, out var ttcIndex);
					if (data is not null && ManagedFont.TryCreate(data, ttcIndex, size, out var managed))
					{
						var managedRun = managed.Shape(text, TextDirection.LeftToRight);
						Assert.AreEqual(2, managedRun.Count);
						Assert.AreEqual(skiaRun.Offsets[1].Y, managedRun.Offsets[1].Y, 0.5, "ManagedFont and SkiaFont disagree on the mark offset");
					}

					return;
				}
			}

			Assert.Inconclusive("No font with vertical GPOS mark positioning for X + U+0301 in this environment.");
		}

		// Text repaints within these bounds, so they hold everything the font draws, colour glyphs included. The mixed font is
		// COLR v1, which ManagedFont draws as plain outlines; made v0, its triangle is drawn from layers that reach out of it.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26418")]
		[DataRow(ItalicFontUri, false, false)]
		[DataRow(ItalicFontUri, false, true)]
		[DataRow(Given_SkiaColrOutlineSource.ColrFontUri, false, false)]
		[DataRow(Given_SkiaColrOutlineSource.ColrFontUri, false, true)]
		[DataRow(Given_SkiaColrOutlineSource.ColrFontUri, true, true)]
		public async Task When_Glyph_Ink_Bounds_Are_Asked_Then_They_Cover_What_Is_Drawn(string uri, bool asColrV0, bool managed)
		{
			const float size = 40f;
			var bytes = await AppPackageAssetHelper.ReadAllBytesAsync(uri);
			if (asColrV0)
			{
				MakeTriangleColrV0(bytes);
			}
			using var data = SKData.CreateCopy(bytes);
			using var typeface = SKTypeface.FromData(data, 0);
			using var skFont = new SKFont(typeface, size) { Subpixel = true, Hinting = SKFontHinting.None };
			IFont font = new SkiaFont(skFont, new SkiaFontFace(typeface));
			if (managed)
			{
				Assert.IsTrue(ManagedFont.TryCreate(bytes, 0, size, out var managedFont));
				font = managedFont;
			}

			var inked = 0;
			for (var glyph = 0; glyph < Math.Min(typeface.GlyphCount, 200); glyph++)
			{
				if (!font.TryGetGlyphInkBounds((ushort)glyph, out var bounds))
				{
					Assert.IsTrue(!managed && (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()), "Only a COLR font on CoreText can't tell.");
					return;
				}

				var ink = GetInk(font, (ushort)glyph);
				if (ink.IsEmpty)
				{
					Assert.IsTrue(bounds.Width <= 0 || bounds.Height <= 0, $"Glyph {glyph} has no ink, but the bounds {bounds}.");
					continue;
				}
				inked++;
				// Skia's box is that of the pixels, which leave out a row that is less than half covered.
				var rounding = managed ? 0.01 : 0.5;
				Assert.IsTrue(
					bounds.Left <= ink.Left + rounding && bounds.Top <= ink.Top + rounding && bounds.Right >= ink.Right - rounding && bounds.Bottom >= ink.Bottom - rounding,
					$"Glyph {glyph} draws {ink}, out of its bounds {bounds}.");
				Assert.IsTrue(
					bounds.Left >= ink.Left - 3 && bounds.Top >= ink.Top - 3 && bounds.Right <= ink.Right + 3 && bounds.Bottom <= ink.Bottom + 3,
					$"Glyph {glyph} draws {ink}, far less than its bounds {bounds}.");
			}
			Assert.IsTrue(inked >= 4, $"Only {inked} glyphs have ink.");
		}

		// The glyph is hinted for the scale it is drawn at, the bounds are those at 100%: text repaints a pixel more for that.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26418")]
		[DataRow(1f)]
		[DataRow(1.25f)]
		[DataRow(1.5f)]
		[DataRow(2f)]
		public async Task When_Drawn_At_Another_Scale_Then_Pixels_Are_Within_A_Pixel_Of_Glyph_Ink_Bounds(float scale)
		{
			using var data = SKData.CreateCopy(await AppPackageAssetHelper.ReadAllBytesAsync(ItalicFontUri));
			using var typeface = SKTypeface.FromData(data, 0);
			using var surface = SKSurface.Create(new SKImageInfo(200, 200, SKColorType.Bgra8888, SKAlphaType.Premul));
			using var bitmap = new SKBitmap(surface.PeekPixels().Info);
			using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
			const int origin = 100;
			foreach (var size in new[] { 14f, 24f })
			{
				using var skFont = SkiaFontProvider.CreateSKFont(typeface, size);
				var font = new SkiaFont(skFont, new SkiaFontFace(typeface));
				for (var character = '!'; character <= '~'; character++)
				{
					Assert.IsTrue(font.TryGetGlyphInkBounds(font.GetGlyphIndex(character), out var bounds));
					surface.Canvas.ResetMatrix();
					surface.Canvas.Clear(SKColors.White);
					surface.Canvas.Translate(origin, origin);
					surface.Canvas.Scale(scale);
					surface.Canvas.DrawText(character.ToString(), 0, 0, SKTextAlign.Left, skFont, paint);
					Assert.IsTrue(surface.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));

					var ink = Rect.Empty;
					for (var y = 0; y < bitmap.Height; y++)
					{
						for (var x = 0; x < bitmap.Width; x++)
						{
							if (bitmap.GetPixel(x, y).Green < 235)
							{
								ink.Union(new Rect(x - origin, y - origin, 1, 1));
							}
						}
					}

					const double slack = 1;
					Assert.IsTrue(
						ink.Left >= Math.Floor((bounds.Left - slack) * scale) && ink.Top >= Math.Floor((bounds.Top - slack) * scale)
							&& ink.Right <= Math.Ceiling((bounds.Right + slack) * scale) && ink.Bottom <= Math.Ceiling((bounds.Bottom + slack) * scale),
						$"'{character}' at {size} px and scale {scale} draws the pixels {ink}, out of its bounds {bounds}.");
				}
			}
		}

		private const string ItalicFontUri = "ms-appx:///Assets/Fonts/OpenSans/OpenSans_Condensed-MediumItalic.ttf";

		// What a glyph drawn at the origin fills: its outline, its colour layers, or the pixels of its image that aren't clear.
		private static Rect GetInk(IFont font, ushort glyph)
		{
			var elements = new System.Collections.Generic.List<GlyphRunElement>();
			font.BuildGlyphRun(new ManagedGeometryFactory(), [glyph], [Vector2.Zero], 0f, elements);
			var ink = Rect.Empty;
			foreach (var element in elements)
			{
				switch (element)
				{
					case GlyphOutlineRef outline:
						ink.Union(outline.Outline.Bounds);
						break;
					case GlyphColorLayers colorLayers:
						foreach (var layer in colorLayers.Layers)
						{
							ink.Union(layer.Geometry.Bounds);
							layer.Geometry.Dispose();
						}
						break;
					case GlyphImage image:
						for (var i = 0; i < image.PixelWidth * image.PixelHeight; i++)
						{
							if (image.Pixels[i * 4 + 3] > 0)
							{
								ink.Union(new Rect(image.X + i % image.PixelWidth, image.Y + i / image.PixelWidth, 1, 1));
							}
						}
						break;
				}
			}

			return ink;
		}

		private static void MakeTriangleColrV0(byte[] font)
		{
			var tables = font.AsSpan(12);
			while (!tables[..4].SequenceEqual("COLR"u8))
			{
				tables = tables[16..];
			}
			var colr = font.AsSpan(BinaryPrimitives.ReadInt32BigEndian(tables[8..]));
			colr[1] = 0;
			// The only v0 colour glyph has the same box as its layers. They go to the smaller triangle, glyph 2, instead.
			BinaryPrimitives.WriteUInt16BigEndian(colr[BinaryPrimitives.ReadInt32BigEndian(colr[4..])..], 2);
		}

		// Extracts the monochrome outline from a run of (here, non-colour) glyphs; disposes any colour-layer geometry.
		// The outline comes back GLYPH-LOCAL and cache-owned (GlyphOutlineRef), which is what these bounds
		// comparisons want: every glyph here is positioned at the origin, so local and placed bounds coincide.
		private static IGeometry BuildOutline(IFont font, ushort[] glyphs, Vector2[] positions)
		{
			var elements = new System.Collections.Generic.List<GlyphRunElement>();
			font.BuildGlyphRun(new global::Uno.UI.Composition.Drawing.ManagedGeometryFactory(), glyphs, positions, 0f, elements);
			IGeometry outline = null!;
			foreach (var element in elements)
			{
				if (element is GlyphOutlineRef r)
				{
					outline = r.Outline;
				}
				else if (element is GlyphOutline o)
				{
					outline = o.Outline;
				}
				else if (element is GlyphColorLayers cl)
				{
					foreach (var layer in cl.Layers)
					{
						layer.Geometry.Dispose();
					}
				}
			}

			return outline;
		}

		private static bool TryFindGlyfFont(float size, out SKTypeface typeface, out ManagedFont managed)
		{
			foreach (var candidate in EnumerateTypefaces())
			{
				if (candidate is null)
				{
					continue;
				}

				var data = ReadFontBytes(candidate, out var ttcIndex);
				if (data is not null && ManagedFont.TryCreate(data, ttcIndex, size, out managed) && !managed.IsCffFont())
				{
					typeface = candidate;
					Console.WriteLine($"[AltFontBackend] using font '{candidate.FamilyName}'");
					return true;
				}

				candidate.Dispose();
			}

			typeface = null!;
			managed = null!;
			return false;
		}

		private static System.Collections.Generic.IEnumerable<SKTypeface> EnumerateTypefaces()
		{
			yield return SKTypeface.Default;
			yield return SKFontManager.Default.MatchCharacter('H');

			var fontManager = SKFontManager.Default;
			for (var i = 0; i < fontManager.FontFamilyCount; i++)
			{
				yield return fontManager.MatchFamily(fontManager.GetFamilyName(i));
			}
		}

		private static byte[]? ReadFontBytes(SKTypeface typeface, out int ttcIndex)
		{
			using var asset = typeface.OpenStream(out ttcIndex);
			if (asset is null)
			{
				return null;
			}

			var bytes = new byte[asset.Length];
			return asset.Read(bytes, bytes.Length) == bytes.Length ? bytes : null;
		}
#endif
	}
}
