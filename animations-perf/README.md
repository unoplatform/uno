# Storyboard benchmark and recorder for PR #27862

Temporary files, never to be merged. Compares master (`033459d94e1`) with the PR (`38733dc2da3`).

- `Temp_Perf.cs`: 42 scenarios, uses only public API that both builds have. Each run writes one `scenario / metric / value` file.
- `Temp_Film.cs`: records sections of the `Animations/Storyboard_Showcase` sample from inside the app, so nothing else can be in the picture.
- `ab.py`: starts a fresh app for every sample, alternates between the builds, drops the first pair, and reports medians, ranges and Mann-Whitney p-values.
- `video.py`: puts recordings side by side.
- `base-showcase/`: the sample without its "Points" section, which master can't run.

## Setup

1. Copy `Temp_Perf.cs` and `Temp_Film.cs` to `src/Uno.UI.RuntimeTests/` in both worktrees.
2. In the master worktree, copy `base-showcase/*` to `src/SamplesApp/SamplesApp.Samples/Microsoft/UI/Xaml/Media/Animation/StoryboardShowcase/`.
3. Build both: `dotnet build src/SamplesApp/SamplesApp/SamplesApp.csproj -c Release -f net11.0-desktop -p:UnoFastDevBuild=true -p:UnoTargetFrameworkOverride=net11.0-desktop`

`<master app>` and `<PR app>` below are the `src/SamplesApp/SamplesApp/bin/Release/net11.0-desktop` folders.

## Benchmark

    python3 ab.py <master app> <PR app> results 1      # check that everything runs, about 9 minutes
    python3 ab.py <master app> <PR app> results 10     # the real run, about 45 minutes

Set `PERF_DOTNET` to the dotnet of the .NET 11 SDK if it is not the default one. A fifth argument limits the scenarios, for example `"Run: 100"`.
The names with "(control)" don't use storyboards: they show how much of a difference is noise.

## Recording

    FILM_DIR=<folder> FILM_SECTIONS='Timing|Timing@seek' UITEST_RUNTIME_TESTS_ATTEMPTS=1 \
    UITEST_RUNTIME_TESTS_FILTER=$(printf 'Uno.UI.RuntimeTests.TempProbe.Temp_Film.' | base64) \
    dotnet SamplesApp.dll --runtime-tests=film.xml

Needs ffmpeg (`FFMPEG=<path>` if it is not on the path). `log.txt` in the folder lists the frame rate of each recording.
