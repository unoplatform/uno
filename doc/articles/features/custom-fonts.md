---
uid: Uno.Features.CustomFonts
---

# Custom Fonts

The `FontFamily` of many controls (e.g. `TextBox` or `Control`) property allows you to customize the font used in your application's UI. Please note that in the following examples, `yourfont.ttf` is a placeholder for the font file name, and `Your Font Name` is a placeholder for its actual name. Use a font management app to make figuring out the correct format easier. The free application, [Character Map](https://www.microsoft.com/store/productId/9WZDNCRDXF41), can be used to extract the full string for your selected font:

![Character Map UWP providing font information](../Assets/features/customfonts/charactermapuwp.png)

## Default text font

The default text font on WinUI is [Segoe UI](https://learn.microsoft.com/en-us/typography/font-list/segoe-ui). However, Segoe UI isn't available on macOS, Linux, or Browsers running on macOS or Linux.

In order to get a consistent experience across targets, Uno Platform 5.3 or later automatically sets the default text font to OpenSans by using the [Uno.Fonts.OpenSans](https://nuget.org/packages/Uno.Fonts.OpenSans) NuGet package. This font is used on all targets except Windows App SDK, where Segoe UI continues to be used.

### Disabling Open Sans

If you are upgrading to 5.3 or later and your project uses the Uno.Sdk, but want to keep the legacy behavior (Segoe UI), add `<UnoDefaultFont>None</UnoDefaultFont>` to a `PropertyGroup` in `Directory.Build.props` or your `.csproj`.

### Using Open Sans in non-Uno.Sdk projects

If you are not using Uno.Sdk (Uno Platform 5.1 or earlier project templates), Segoe UI remains the default font even when using Uno Platform 5.3 and later. To switch to OpenSans, add a `PackageReference` to `Uno.Fonts.OpenSans` and also set `DefaultTextFontFamily` in the `App.xaml.cs` file:

```csharp
global::Uno.UI.FeatureConfiguration.Font.DefaultTextFontFamily = "ms-appx:///Uno.Fonts.OpenSans/Fonts/OpenSans.ttf";
```

## Adding a custom font in the App assets folder

In order to use a custom font in your application:

1. Add font file in a folder named `Assets/Fonts` in your application's **App Code Library** project. It should be using the `Content` build action (as seen in the properties for that file).
2. Reference it using the `ms-appx:///` scheme:

   ```xml
   <Setter Property="FontFamily" Value="ms-appx:///Assets/Fonts/yourfont.ttf#Your Font Name" />
   ```

   > [!TIP]
   > If your font is located in a **Class Library**, you'll need to use a path like `ms-appx:///MyClassLibrary1/Assets/Fonts/yourfont.ttf#Your Font Name`. You will need to replace `MyClassLibrary1` by the name class library project, or its `AssemblyName` if it was changed manually.

## Variable fonts and font manifest

Variable fonts are font files that can store multiple variants. They contain axes that define an aspect of design that can be varied. Common axes are width (`wdth`), weight (`wght`), italic (`ital`), and slant (`slnt`).

The width axis corresponds to `FontStretch` property in Uno Platform and WinAppSDK, the weight axis corresponds to the `FontWeight` property, and italic and slant axes correspond to the `FontStyle` property.

Variable fonts are currently properly supported on Android and Wasm, have partial support on iOS\*, and not supported on Skia due to [SkiaSharp issue](https://github.com/mono/SkiaSharp/issues/2318).

\* on Android and Wasm, if you set an aspect of a font that the variable font file doesn't have an axis for, the platform fakes it. For example, a variable font may have width and weight axes but not italic or slant. If you try to use italic, the platform will make "faux" italic. However, iOS doesn't have this behavior, which makes using variable fonts problematic in some cases.

To overcome the issues on Skia and iOS, we introduced the font manifest in Uno Platform 5.3. A font manifest is a JSON file that maps weight, stretch, and style to a static font. Note that the font manifest is only supported on Skia and iOS because other platforms don't need it.

### High level overview of how font manifest work

When you specify `FontFamily="ms-appx:///path/to/myfont.ttf`:

- On iOS and Skia, we check if `ms-appx:///path/to/myfont.ttf.manifest` exists. From there, we find the correct static font file to use.
- On other platforms, `ms-appx:///path/to/myfont.ttf` will be used right away. When this file is a variable font, it will work as expected.

### Example manifest file

You can see an example manifest file from `Uno.Fonts.OpenSans` NuGet package on [uno.fonts GitHub repository](https://github.com/unoplatform/uno.fonts/blob/cbb838712a299f9da4b424b9b5152cacccb15466/nuget/OpenSans/Uno.Fonts.OpenSans/Fonts/OpenSans.ttf.manifest).

## Preloading fonts

A font that a `FontFamily` names is loaded the first time text uses it, and that text is laid out again once it has loaded. To have it ready for the first page instead, preload it once the host is built, for example at the start of `OnLaunched`:

```csharp
using Microsoft.UI.Text;
using Windows.UI.Text;

protected override async void OnLaunched(LaunchActivatedEventArgs args)
{
    // The string must be exactly the one used as FontFamily in the app, including casing.
    await Uno.UI.Xaml.Media.FontFamilyHelper.PreloadAsync(
        "ms-appx:///Assets/Fonts/yourfont01.ttf#ApplicationFont01",
        FontWeights.Normal,
        FontStretch.Normal,
        FontStyle.Normal);

    // ... create and activate the main window
}
```

Called before the host is built (in `Program.cs`, before `Build()`), `PreloadAsync` returns `false` and logs a warning, because no font provider is registered yet. Preload only the fonts the first page needs: an awaited preload delays that page until the font has loaded.

### Preloading the emoji font on WebAssembly

In the browser, emoji and the scripts the app's fonts lack are drawn with Noto fonts that are downloaded when text first needs them (see [Font fallback for unsupported codepoints](#font-fallback-for-unsupported-codepoints)). Until a font arrives, the text that needs it is drawn without it. To download the emoji font before the first emoji appears, preload it by its family name:

```csharp
using Microsoft.UI.Text;
using Windows.UI.Text;

// Downloads Noto Color Emoji (about 5 MB). Completes with false if it can't be loaded. A file that answers with an error,
// or isn't a font, isn't requested again in that session; after a download that didn't complete, another preload tries again.
_ = Uno.UI.Xaml.Media.FontFamilyHelper.PreloadAsync("Noto Color Emoji", FontWeights.Normal, FontStretch.Normal, FontStyle.Normal);
```

Call it in `OnLaunched` without awaiting it to start the download as early as possible, or await it, for example behind a splash screen, to have the font before the first page; a fallback font's download gives up after 30 seconds without data, however long it takes while data arrives. One preload covers every weight and style: emoji look the same in bold or italic.

Any fallback family can be preloaded the same way, for example `Noto Sans Arabic`; `Noto Sans CJK` is about 16 MB. Spell the name exactly as the fallback does, including casing. Only a preload downloads a family by name: a `FontFamily` in XAML that names a fallback family doesn't download it. A `FontFamily` resolved after the font has been downloaded uses it; one resolved before keeps the default font, so preload a family that you name in XAML. On other platforms the fallback fonts are the system's, and `PreloadAsync` behaves as for any other family.

Uno Platform for WebAssembly also supports remote fonts directly from the XAML, but it is exclusively supported on WebAssembly:

```xml
<!-- This is exclusive to Wasm platform -->
<Setter Property="FontFamily" Value="https://fonts.cdnfonts.com/s/71084/antikythera.woff#Antikythera" />
```

> [!NOTE]
> The `#` part is optional and is there for cross-platform compatibility. It is completely ignored on Uno WASM and can be omitted.

## Custom Fonts Notes

Please note that some custom fonts need the `FontFamily` and `FontWeight` properties to be set at the same time in order to work properly on `TextBlock`, `Runs`, and for styles Setters.
If that's your case, here are some examples of code:

```xml
<FontFamily x:Key="FontFamilyLight">ms-appx:///[MyApp]/Assets/Fonts/PierSans-Light.otf#Pier Sans Light</FontFamily>
<FontFamily x:Key="FontFamilyBold">ms-appx:///[MyApp]/Assets/Fonts/PierSans-Bold.otf#Pier Sans Bold</FontFamily>

<Style x:Key="LightTextBlockStyle"
      TargetType="TextBlock">
   <Setter Property="FontFamily"
         Value="{StaticResource FontFamilyLight}" />
   <Setter Property="FontWeight"
         Value="Light" />
   <Setter Property="FontSize"
         Value="16" />
</Style>

<Style x:Key="BoldTextBlockStyle"
      TargetType="TextBlock">
   <Setter Property="FontFamily"
         Value="{StaticResource FontFamilyBold}" />
   <Setter Property="FontWeight"
         Value="Bold" />
   <Setter Property="FontSize"
         Value="24" />
</Style>

<TextBlock Text="TextBlock with Light FontFamily and FontWeight."
         FontFamily="{StaticResource FontFamilyLight}"
         FontWeight="Light" />

<TextBlock Style="{StaticResource BoldTextBlockStyle}">
   <Run Text="TextBlock with Runs" />
   <Run Text="and  Light FontFamily and FontWeight for the second Run."
       FontWeight="Light"
       FontFamily="{StaticResource FontFamilyLight}" />
</TextBlock>
```

## Custom fonts in Uno Platform 4.6 or below

Uno Platform 4.7 introduces a unified way to include fonts in applications, but if you are still using a previous version of Uno Platform, you can use these directions.

### Custom Fonts on Android

Fonts must be placed in the `Assets` folder of the head project, matching the path of the fonts in Windows, and marked as `AndroidAsset`.
The format is the same as Windows:

```xml
<Setter Property="FontFamily" Value="/Assets/Fonts/yourfont.ttf#Your Font Name" />
```

   or

```xml
<Setter Property="FontFamily" Value="ms-appx:///Assets/Fonts/yourfont.ttf#Your Font Name" />
```

### Custom Fonts on iOS

Fonts must be placed in the `Resources/Fonts` folder of the head project, and be marked as
`BundleResource` for the build type.

Each custom font **must** then be specified in the `info.plist` file as follows:

```xml
<key>UIAppFonts</key>
<array>
    <string>Fonts/yourfont.ttf</string>
    <string>Fonts/yourfont02.ttf</string>
    <string>Fonts/yourfont03.ttf</string>
</array>
```

The format is the same as Windows, as follows:

```xml
<Setter Property="FontFamily" Value="/Assets/Fonts/yourfont.ttf#Your Font Name" />
```

or

```xml
<Setter Property="FontFamily" Value="ms-appx:///Assets/Fonts/yourfont.ttf#Your Font Name" />
```

## Custom Fonts on macOS

Fonts must be placed in the `Resources/Fonts` folder of the head project, and be marked as
`BundleResource` for the build type.

The fonts location path **must** then be specified in the `info.plist` file as follows:

```xml
<key>ATSApplicationFontsPath</key>
<string>Fonts</string>
```

> [!IMPORTANT]
> Please note that unlike iOS, for macOS only the path is specified. There is no need to list each font independently.

The format is the same as Windows, as follows:

```xml
<Setter Property="FontFamily" Value="/Assets/Fonts/yourfont.ttf#Your Font Name" />
```

or

```xml
<Setter Property="FontFamily" Value="ms-appx:///Assets/Fonts/yourfont.ttf#Your Font Name" />
```

### Custom fonts on WebAssembly

There are 3 ways to use fonts on the WebAssembly platform:

1. Referencing a **font defined in CSS**: Use a font defined using a `@font-face` CSS clause.

   > [!NOTE]
   > This was the only available way to define and use a custom font before Uno.UI v4.4. This is useful if the application is using externally referenced CSS as those commonly available on a CDN.

2. Referencing a **font file in application assets**: Use a font file (any web-compatible file format, such as `.ttf`, `.woff`, etc...). This can also be used to reference a font hosted elsewhere using an HTTP address.

#### Adding a custom font defined in CSS

First, the font needs to be defined in CSS.

```css
/* First way: defined locally using data uri */
@font-face {
  font-family: "RobotoAsBase64"; /* XAML: <FontFamily>RobotoAsBase64</FontFamily> */
  src: url(data:application/x-font-woff;charset=utf-8;base64,d09GMgABAAA...) format('woff');
}

/* Second way: defined locally using external uri targetting the font file */
@font-face {
  font-family: "Roboto"; /* XAML: <FontFamily>CssRoboto</FontFamily> */
  src: url(/Roboto.woff) format('woff');
}

/* Third way: Use an external font definition, optionally hosted on a CDN. */
@import url('http://fonts.cdnfonts.com/css/antikythera'); /* XAML: <FontFamily>Antikythera</FontFamily> + others available */
```

Second, you can use it in XAML in this way:

```xml
<!-- XAML usage of CSS defined font -->

<TextBlock FontFamily="MyCustomFontAsBase64">This text should be rendered using the font defined as base64 in CSS.</TextBlock>

<TextBlock FontFamily="CssRoboto">This text should be rendered using the roboto.woff font referenced in CSS.</TextBlock>

<TextBlock FontFamily="Antikythera">This text should be rendered using the Antikythera font hosted on a CDN.</TextBlock>
```

> [!NOTE]
> This approach is nice and pretty flexible, but not friendly for multi-targeting. Until Uno.UI v4.4, this was the only way to define custom fonts on this platform.

## Font fallback for unsupported codepoints

When the Skia rendering pipeline is asked to render a codepoint that the active font family cannot draw (for example, a CJK ideograph in a Latin-only font, or an emoji in `Segoe UI`), Uno Platform falls back to a font that does cover that codepoint. This is part of the font provider, exposed by `IFontProvider.MatchCharacterAsync`.

A `FontFamily` that names a font the platform doesn't have installed goes through the provider too, via `IFontProvider.MatchFamilyAsync`. On WebAssembly, the built-in provider resolves a named fallback family (for example `FontFamily="Noto Sans Arabic"`) once it has been downloaded, by a preload or by text that needed it.

### Built-in fallback

The default font provider handles fallback automatically, per platform, with no configuration required:

- **Desktop** (Windows, macOS, Linux) resolves the codepoint against the operating system's installed fonts.
- **WebAssembly** downloads the matching Noto font on demand — the browser has no broadly-covering installed fonts, so the font bytes are fetched the first time a codepoint needs them and cached afterwards.
- **Android** resolves against the bundled system fonts under `/system/fonts`.

The method is asynchronous because acquiring a fallback font can require I/O (the WebAssembly Noto fetch). An already-available font resolves synchronously; only an on-demand fetch defers, and the text is re-rendered once it arrives.

#### Emoji on WebAssembly

On WebAssembly, emoji are drawn in color with Noto Color Emoji. The first emoji in the app session downloads it (about 5 MB, the `Noto-COLRv1.ttf` file of [googlefonts/noto-emoji](https://github.com/googlefonts/noto-emoji) at a pinned commit) from `raw.githubusercontent.com`, and uses it as it arrives, as it does the other fallback fonts. That host lets the browser cache the file for 5 minutes and then revalidate it by its `ETag`, so a later start usually costs a conditional request rather than a new download, as long as the browser kept it. Until it arrives, emoji aren't drawn ([preload it](#preloading-the-emoji-font-on-webassembly) to have it before the first emoji); if it can't be downloaded (offline, or a content security policy that blocks that host), they are left out of the drawing (an empty space, no box). The other fallback fonts come from the same host, so the text that needs them is missing too. Symbols that default to text presentation, such as U+2764 HEAVY BLACK HEART or U+26A0 WARNING SIGN, stay monochrome unless U+FE0F follows them, and U+FE0E asks for the monochrome form of an emoji where a text font has one.

When the host can't be reached, fallback downloads pause, with a warning in the log:

- **What pauses them:** a request that doesn't get its file back: no response, or a body that stops or sends nothing for 30 seconds. An error status, such as a 404, is an answer about that one file instead: that family isn't requested again in the app session, and the next family is tried.
- **How long:** 30 seconds, then 1, 2 and 4 minutes after further failures in a row, then 5 minutes each time. Requests that fail together count once. During a pause, text that needs a fallback font is drawn without it, and nothing is requested except a preload.
- **What brings the fonts back:** when a pause ends, the text drawn without its font during it is laid out again, and its request either gets the font, without a reload, or starts the next pause. Any answer from the host, a preload that succeeds, or the browser's `online` event ends a pause at once.
- **A content security policy that blocks the host** (an enforced one, not a report-only one) stops fallback downloads for the page, with a warning that names the host and the policy's directive. Only a preload still tries, and only a preload that succeeds lifts the stop. This relies on the browser's `securitypolicyviolation` event, confirmed in Chrome on the page's main thread, and in other browsers by their documentation. With WebAssembly threads, neither this stop nor the `online` event applies: the page's thread can't call into .NET synchronously, so only the pauses bound the requests there. To draw these characters, allow the host in the policy's `connect-src`, or ship the fonts with the app, as below.

To serve the fallback fonts from your app's own origin instead (an app that must work offline, or whose content security policy doesn't allow `raw.githubusercontent.com`), add the font files, unchanged, to the app project's `Assets/Fonts/` folder, each with the file name its URL ends with. The fallback downloads one file per family, its Regular weight, so those are the files to ship: for emoji, [`Noto-COLRv1.ttf` at googlefonts/noto-emoji commit `8998f5d`](https://raw.githubusercontent.com/googlefonts/noto-emoji/8998f5dd683424a73e2314a8c1f1e359c19e8742/fonts/Noto-COLRv1.ttf); for the text fonts, the Regular files of [notofonts](https://github.com/notofonts/notofonts.github.io) and [noto-cjk](https://github.com/notofonts/noto-cjk) that the app's text needs. In an Uno.Sdk project the `Assets` folder is already included as `Content`. Files in a class library are served under the library's name and aren't found, and a file the app already ships at one of these names (its own `NotoSans-Regular.ttf`, say) is used for fallback too.

- **Which files:** run the app once with the network on and look at the font requests in the browser's developer tools, or read the log: when a download fails, the warning names the file, and when the next one fails too, a warning names the other files that weren't fetched in the meantime.
- **Which font is used:** a packaged family that has a character is chosen before any family that would be downloaded, online too, so a page looks the same with and without the network. A packaged file that lacks a character the tables give its family (a subset, say, or a skin tone or flag missing from a trimmed emoji file) is replaced by the download the first time such a character is needed. A packaged emoji file is judged by the emoji the text draws, except for a sequence whose emoji all default to text presentation (U+2764 U+FE0F ❤️): that one is looked up through U+1F600 😀, so an emoji subset used for such sequences should contain U+1F600, or the first of them downloads the full file. The file keeps drawing what it has until the download has arrived and loaded as a font. While downloads are paused or blocked, or if the download fails or isn't a font, the missing characters are drawn without their font, as for any font that can't be fetched, and no other family is tried for them. For letters and marks, ship their script's font: a symbol font (Noto Sans Math, Noto Sans Symbols, Noto Music) is used for them only once no script font is left to try, so while downloads are paused a letter whose only shipped font is a symbol font is drawn without it.
- **Trust:** a packaged file is read first, whatever the network, and used as it is until a character the tables promise turns out to be missing from it, as it may be when it is another version than the one this version of Uno's tables were made from (the commit above for emoji, the current files of the Noto repositories for the text fonts). It is then replaced by the download, as a subset is.
- **Under a content security policy that blocks the host, ship complete, current files.** The browser reports a blocked request only after it is made, so a file that lacks a character makes that one request in each app session (with a console error, and a violation report if the policy has a reporting endpoint) before downloads stop.
- **Cost:** whether a file is packaged is looked up in the app's asset list (`uno-assets.txt`), once per file, so an app that ships none makes no request for them. A file whose lookup can't read the list within 30 seconds counts as not packaged for the session and is downloaded.

### Disabling fallback

To render text only from the fonts your app asks for, register the built-in provider with fallback turned off:

```csharp
var host = UnoPlatformHostBuilder.Create()
    .App(() => new App())
    .FontProvider(SkiaBackend.CreateFontProvider(enableFallback: false)) // using Uno.UI.Composition.Skia;
    .UseX11()
    .UseWin32()
    .Build();
```

With the WebGPU backend, use `ManagedBackend.CreateFontProvider(enableFallback: false)` (namespace `Uno.UI.Composition.Managed`) instead.

A glyph that the requested font doesn't have then stays missing: it isn't taken from an installed font, and on WebAssembly no Noto font is downloaded, either for a missing glyph or for a `FontFamily` naming a Noto family. Families your app bundles and installed families named in `FontFamily` still resolve.

### Customizing fallback

Fallback is not a separate extension point — it is part of the font provider. To customize it, supply your own `IFontProvider` through the host builder and implement `MatchCharacterAsync` (per codepoint) and `MatchFamilyAsync` (families named by `FontFamily`). The built-in provider is available from `SkiaBackend.CreateFontProvider()` (or `ManagedBackend.CreateFontProvider()` with the WebGPU backend), so a custom provider can wrap it:

```csharp
using System.Threading.Tasks;
using Windows.UI.Text;
using Uno.UI.Composition.Drawing;
using Uno.UI.Composition.Skia;

public sealed class MyFontProvider : IFontProvider
{
    private readonly IFontProvider _inner; // the built-in provider, to delegate the non-fallback methods to

    public MyFontProvider(IFontProvider inner) => _inner = inner;

    public IFont? CreateFont(byte[] data, string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
        => _inner.CreateFont(data, familyNameHint, weight, stretch, style, fontSize);

    public IFont? MatchFamily(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
        => _inner.MatchFamily(familyName, weight, stretch, style, fontSize);

    // Delegate to keep the built-in by-name download on WebAssembly, or return MatchFamily(...) to resolve installed families only.
    public ValueTask<IFont?> MatchFamilyAsync(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
        => _inner.MatchFamilyAsync(familyName, weight, stretch, style, fontSize);

    public IFont GetDefaultFont(FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
        => _inner.GetDefaultFont(weight, stretch, style, fontSize);

    public async ValueTask<IFont?> MatchCharacterAsync(int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
    {
        // Try your own source first, then fall back to the default behaviour.
        byte[]? bytes = await LoadMyFallbackFontBytesAsync(codepoint /*, style … */);
        if (bytes is not null)
        {
            return CreateFont(bytes, null, weight, stretch, style, fontSize);
        }

        // Reuse the built-in per-platform fallback (browser Noto / Android system fonts) if you want to keep it.
        return await FontFallback.MatchCharacterAsync(this, codepoint, weight, stretch, style, fontSize);
    }
}
```

Register it on the host builder before `Build()`:

```csharp
var host = UnoPlatformHostBuilder.Create()
    .App(() => new App())
    .FontProvider(new MyFontProvider(SkiaBackend.CreateFontProvider()))
    .UseX11()
    .UseWin32()
    .Build();
```

A custom provider that should never fall back returns `null` from `MatchCharacterAsync` (without calling `FontFallback`), and returns the result of `MatchFamily` from `MatchFamilyAsync`.
