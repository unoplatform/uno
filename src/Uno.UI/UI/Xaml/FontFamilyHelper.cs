using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.UI.Xaml.Media;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Windows.Storage;
using Windows.Storage.Helpers;
using Windows.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Xaml.Media;
using Uno.Foundation.Logging;

namespace Microsoft.UI.Xaml;

internal static partial class FontFamilyHelper
{

	/// <summary>
	/// Pre-loads a font to minimize loading time and prevent potential text re-layouts. In the browser, a fallback family named
	/// here, such as Noto Color Emoji, is downloaded now rather than when text first needs it. For a list, every listed family is
	/// loaded, since text may draw with any of them.
	/// </summary>
	/// <returns>True if the font asked for loaded (for a list, each of its families), false if another font stands in for it.</returns>
	public static async Task<bool> PreloadAsync(
		FontFamily family,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style)
	{
		if (!global::Uno.UI.Composition.Drawing.FontProvider.IsRegistered)
		{
			typeof(FontFamilyHelper).LogWarn()?.Warn($"Can't preload {family.Source}: no font provider is registered yet. Preload fonts once the host is built, for example in Application.OnLaunched.");
			return false;
		}

		// size doesn't matter here, we're just preloading the typeface
		// Default value of the font is of type double and boxed in object
		var fontSize = (float)(double)TextBlock.FontSizeProperty.Metadata.DefaultValue;
		if (family.ListedFamilies is { } families)
		{
			var loaded = await Task.WhenAll(families.Select(listed => PreloadListedAsync(listed, fontSize, weight, stretch, style)));
			return loaded.All(static each => each);
		}

		if (await global::Uno.UI.Composition.Drawing.FontFallback.PreloadFamilyAsync(global::Uno.UI.Composition.Drawing.FontProvider.Current, family.Source, weight, stretch, style, fontSize) is false)
		{
			return false;
		}

		return await FontDetailsCache.LoadRequestedFontAsync(family.Source, fontSize, weight, stretch, style);
	}

	// The fallback download first, so that the family is there when the cache looks it up.
	private static async Task<bool> PreloadListedAsync(string family, float fontSize, FontWeight weight, FontStretch stretch, FontStyle style)
		=> await global::Uno.UI.Composition.Drawing.FontFallback.PreloadFamilyAsync(global::Uno.UI.Composition.Drawing.FontProvider.Current, family, weight, stretch, style, fontSize) is not false
			&& await FontDetailsCache.GetListedFont(family, fontSize, weight, stretch, style) is not null;

	/// <summary>
	/// Pre-loads a font to minimize loading time and prevent potential text re-layouts.
	/// </summary>
	/// <returns>True if the font asked for loaded, false if another font stands in for it.</returns>
	public static Task<bool> PreloadAsync(
		string familyName,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style)
		=> PreloadAsync(new FontFamily(familyName), weight, stretch, style);

#nullable enable
	// Only a font file can have a manifest beside it: a family name such as "Segoe UI" parses as a relative URI, whose
	// ".manifest" sibling can't be built into a Uri.
	internal static bool TryGetFontFileUri(string fontFamily, [global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri)
		=> Uri.TryCreate(fontFamily, UriKind.Absolute, out uri);
#nullable restore

	/// <param name="uri">The URI of the font (ending with.ttf without .manifest)</param>
	public static async Task<bool> PreloadAllFontsInManifest(Uri uri)
	{
		var manifestUri = new Uri(uri.OriginalString + ".manifest");
		var path = Uri.UnescapeDataString(manifestUri.PathAndQuery).TrimStart('/');
		if (!await StorageFileHelper.ExistsInPackage(path))
		{
			return false;
		}

		var manifestFile = await StorageFile.GetFileFromApplicationUriAsync(manifestUri);
		FontManifest manifest = null;
		using (var manifestStream = await manifestFile.OpenStreamForReadAsync())
		{
			manifest = FontManifestHelpers.DeserializeManifest(manifestStream);
		}

		if (manifest is null)
		{
			return false;
		}

		var tasks = manifest.Fonts
			.Select(fontInfo => PreloadAsync(fontInfo.FamilyName, new FontWeight(fontInfo.FontWeight), fontInfo.FontStretch, fontInfo.FontStyle));

		return await Task.WhenAll(tasks).ContinueWith(combinedTask => combinedTask.Result.All(t => t));
	}
}
