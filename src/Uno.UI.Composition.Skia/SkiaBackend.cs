#nullable enable

using SkiaSharp;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.Composition.Skia;

/// <summary>
/// Entry point to the SkiaSharp backend. Each factory returns the neutral seam, for an app to register on the host
/// builder (e.g. <c>builder.FontProvider(SkiaBackend.CreateFontProvider())</c>, as a trimmed or AOT head must); the
/// host builder's own defaults are created through the same methods, by name. The implementations stay internal.
/// All but the graphics providers throw when SkiaSharp's native library can't be loaded.
/// </summary>
public static class SkiaBackend
{
	public static IFontProvider CreateFontProvider() => CreateFontProvider(enableFallback: true);

	/// <param name="enableFallback">
	/// <c>false</c> renders only from the requested fonts: a missing glyph stays missing instead of coming from an
	/// installed font or, in the browser, a downloaded Noto font.
	/// </param>
	public static IFontProvider CreateFontProvider(bool enableFallback)
	{
		EnsureNativeLibrary();
		return new SkiaFontProvider(enableFallback);
	}

	public static IImageEncoderDecoder CreateImageDecoder()
	{
		EnsureNativeLibrary();
		return new SkiaImageDecoderBackend();
	}

	public static IGeometryFactory CreateGeometryFactory()
	{
		EnsureNativeLibrary();
		return new SkiaGeometryFactory();
	}

	/// <summary>The Skottie <see cref="ILottieRenderer"/>.</summary>
	public static ILottieRenderer CreateLottieRenderer()
	{
		EnsureNativeLibrary();
		return new SkottieLottieRenderer();
	}

	/// <summary>The Skia graphics provider (the backend negotiation picks a context and builds its drawing factory).</summary>
	public static IGraphicsProvider CreateGraphicsProvider() => new SkiaGraphicsProvider();

	/// <summary>The Skia graphics provider, negotiating the given context kinds in this order (e.g.
	/// <see cref="GraphicsContextKind.Software"/> alone forces software rendering).</summary>
	public static IGraphicsProvider CreateGraphicsProvider(params GraphicsContextKind[] preferred) => new SkiaGraphicsProvider(preferred);

	/// <summary>The neutral default renderer for heads that don't install their own (e.g. the native Skia path).</summary>
	internal static IDrawingFactory CreateDefaultRenderer() => new SkiaDrawingFactory();

	// A package can bring this assembly into an app that doesn't ship libSkiaSharp. Failing here, on a cheap native
	// call, lets the host builder default to the managed engine; most implementations would only fail when used.
	private static void EnsureNativeLibrary() => _ = SkiaSharpVersion.Native;
}
