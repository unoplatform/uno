namespace Uno.Sdk;

public enum UnoFeature
{
	Invalid = -1,

	// NOTE: We are removing this from the public API but keeping it as a supported feature for now
	[UnoArea(UnoArea.Core)]
	Maps,

	[UnoArea(UnoArea.Core)]
	GooglePlay,

	[UnoArea(UnoArea.Core)]
	Foldable,

	// NOTE: Deprecated in favor of MediaPlayerElement, but kept for compatibility
	[UnoArea(UnoArea.Core)]
	MediaElement,

	[UnoArea(UnoArea.Core)]
	MediaPlayerElement,

	[UnoArea(UnoArea.Core)]
	WebView,

	[UnoArea(UnoArea.CSharpMarkup)]
	CSharpMarkup,

	[UnoArea(UnoArea.Extensions)]
	Extensions,

	[UnoArea(UnoArea.Extensions)]
	Authentication,

	[UnoArea(UnoArea.Extensions)]
	AuthenticationMsal,

	[UnoArea(UnoArea.Extensions)]
	AuthenticationOidc,

	[UnoArea(UnoArea.Extensions)]
	Configuration,

	[UnoArea(UnoArea.Extensions)]
	ExtensionsCore,

	[UnoArea(UnoArea.Extensions)]
	ThemeService,

	[UnoArea(UnoArea.Extensions)]
	Hosting,

	[UnoArea(UnoArea.Extensions)]
	Http,

	[UnoArea(UnoArea.Extensions)]
	HttpKiota,

	[UnoArea(UnoArea.Extensions)]
	HttpRefit,

	[UnoArea(UnoArea.Extensions)]
	Aspire,

	[UnoArea(UnoArea.Extensions)]
	Localization,

	[UnoArea(UnoArea.Extensions)]
	Logging,

	[UnoArea(UnoArea.Extensions)]
	MauiNativeEmbedding,

	[UnoArea(UnoArea.Core)]
	MauiEmbedding,

	[UnoArea(UnoArea.Core)]
	Retarget,

	[UnoArea(UnoArea.Extensions)]
	MVUX,

	[UnoArea(UnoArea.Extensions)]
	Navigation,

	[UnoArea(UnoArea.Extensions)]
	LoggingSerilog,

	[UnoArea(UnoArea.Extensions)]
	Storage,

	[UnoArea(UnoArea.Extensions)]
	Serialization,

	[UnoArea(UnoArea.Toolkit)]
	Toolkit,

	[UnoArea(UnoArea.Theme)]
	Material,

	[UnoArea(UnoArea.Theme)]
	Cupertino,

	[UnoArea(UnoArea.Theme)]
	SimpleTheme,

	[UnoArea(UnoArea.Theme)]
	FluentTheme,

	Dsp,

	Mvvm,

	Reactor,

	[UnoArea(UnoArea.Core)]
	Skia,

	[UnoArea(UnoArea.Core)]
	WebGpu,

	[UnoArea(UnoArea.Core)]
	Svg,

	[UnoArea(UnoArea.Core)]
	GLCanvas,

	[UnoArea(UnoArea.Core)]
	SpellChecking,

	[UnoArea(UnoArea.Core)]
	AndroidTV,

	[UnoArea(UnoArea.Core)]
	AndroidAuto,

	[UnoArea(UnoArea.Core)]
	AndroidWear,

	HotTesting,

	[UnoArea(UnoArea.Core)]
	WasmMultithreading,
}
