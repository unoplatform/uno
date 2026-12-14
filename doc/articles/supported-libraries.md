---
uid: Uno.Development.SupportedLibraries
---

# Supported 3rd-party libraries

This article lists some of the 3rd-party libraries supported by Uno Platform.

> [!IMPORTANT]
> Libraries built for Uno Platform 6.x or earlier are binary-incompatible with Uno Platform 7.0 and must be recompiled against it. Before you add a library to a 7.0 app, check that its version was built for 7.0. See [Migrating to Uno Platform 7.0](xref:Uno.Development.MigratingToUno7) for the details. The libraries whose 7.0 support is still in progress are listed in [Third-party libraries: Uno Platform 7.0 support status](https://github.com/unoplatform/uno/issues/26337).

## Control libraries

* [Windows Community Toolkit](uno-community-toolkit.md)
* [Lightning Chart](https://platform.uno/blog/lightningchart-introduces-uno-platform-support/)
* [Live Charts](https://platform.uno/blog/livecharts-announces-support-for-uno-platform/)
* [ScottPlot](https://scottplot.net/quickstart/unoplatform/)
* [OxyPlot](https://github.com/HavenDV/H.OxyPlot)

## Presentation frameworks

* [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/)
* [ReactiveUI](https://www.reactiveui.net/)

## Dependency injection

* [Pure.DI](https://github.com/DevTeam/Pure.DI/blob/master/readme/UnoApp.md) - Compile-time dependency injection with generated object graphs and no runtime container required

## Design and theming

* [Uno.Material](external/uno.themes/doc/material-getting-started.md)
* [Uno.Cupertino](external/uno.themes/doc/cupertino-getting-started.md)
* [Uno.Simple](external/uno.themes/doc/simple-getting-started.md)

## HTTP and API clients

* [Refit](xref:Uno.Extensions.Http.Overview#refit) - Strongly-typed REST API client
* [Kiota](xref:Uno.Extensions.Http.Overview#kiota) - OpenAPI/Swagger client generator

## Data and storage

* [SQLite](https://www.sqlite.org/) - Local database for all platforms including WebAssembly
* [LiteDB](https://www.litedb.org/) - Embedded .NET NoSQL database
* [Json.NET (Newtonsoft.Json)](https://www.newtonsoft.com/json) - Popular JSON framework for .NET

## Logging

* [Serilog](https://serilog.net/) - Flexible logging library

## Other libraries

* [SkiaSharp](https://www.nuget.org/packages/SkiaSharp.Views.Uno.WinUI) - Use `SkiaSharp.Views.Uno.WinUI` 4.156.0 or later on Uno Platform 7.0. For new drawing code, prefer [`SKCanvasElement`](xref:Uno.Controls.SKCanvasElement), which is referenced implicitly. See [`SkiaSharp.Views.Uno.WinUI` no longer referenced implicitly](xref:Uno.Development.MigratingToUno7.Packages#skiasharpviewsunowinui-no-longer-referenced-implicitly).
* [Shiny .NET](https://shinylib.net/mediator/extensions/unoplatform/)

## Not yet available for Uno Platform 7.0

These libraries supported earlier versions of Uno Platform, but no build for 7.0 is available yet:

* [Prism](https://prismlibrary.com/) - The published packages (`Prism.Uno.WinUI` 9.0.537 and earlier) were built for Uno Platform 5 and don't build with 7.0. See [`Prism` Uno Feature removed](xref:Uno.Development.MigratingToUno7.Packages#prism-uno-feature-removed).
* [Syncfusion](https://github.com/syncfusion/Uno.SfChart) - `Uno.SfChart` has not been updated since 2021.
* [MVVMCross](https://www.mvvmcross.com/) - No Uno Platform 7.0 package or guide is available.

If we're missing a library here, [drop us a line](https://github.com/unoplatform/uno/issues/new/choose) or [create a Pull Request](https://github.com/unoplatform/uno/blob/master/doc/articles/supported-libraries.md)!
