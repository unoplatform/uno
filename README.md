<p align="center">
  <a href="https://platform.uno">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="doc/images/uno-logo-dark.svg" />
      <img alt="Uno Platform" width="320" src="doc/images/uno-logo.svg" />
    </picture>
  </a>
</p>

<h3 align="center">One C# and XAML codebase. Every screen your users have.</h3>

<p align="center">
  Uno Platform is the open-source .NET platform for building apps that run on <b>Windows, macOS, Linux, the web, Android, iOS and Apple TV</b>, using the WinUI API and the C# and XAML skills you already have.
</p>

<p align="center">
  <a href="https://www.nuget.org/packages/Uno.Sdk/"><img alt="Uno.Sdk on NuGet" src="https://img.shields.io/nuget/v/uno.sdk.svg?style=flat&color=159bff&label=Uno.Sdk" /></a>
  <a href="https://uno-platform.visualstudio.com/Uno%20Platform/_build?definitionId=5"><img alt="master build status" src="https://img.shields.io/azure-devops/build/uno-platform/1dd81cbd-cb35-41de-a570-b0df3571a196/5/master?label=master%20build" /></a>
  <a href="https://www.nuget.org/packages/Uno.WinUI/"><img alt="NuGet downloads" src="https://img.shields.io/nuget/dt/uno.winui.svg?style=flat&color=7a67f8&label=downloads" /></a>
  <a href="https://github.com/unoplatform/uno"><img alt="GitHub stars" src="https://img.shields.io/github/stars/unoplatform/uno?style=flat&color=7a67f8&label=stars" /></a>
  <a href="https://github.com/unoplatform/uno/graphs/contributors"><img alt="Contributors" src="https://img.shields.io/github/contributors/unoplatform/uno.svg?style=flat&color=7a67f8&label=contributors" /></a>
  <a href="https://platform.uno/discord"><img alt="Discord" src="https://img.shields.io/discord/1182775715242967050?label=discord&color=f85977&logo=discord&logoColor=white" /></a>
  <a href="License.md"><img alt="License: Apache 2.0" src="https://img.shields.io/badge/license-Apache%202.0-67e5ad.svg?style=flat" /></a>
</p>

<p align="center">
  <a href="https://aka.platform.uno/get-started"><b>Get started</b></a> ·
  <a href="https://aka.platform.uno/uno-docs-intro">Documentation</a> ·
  <a href="https://gallery.platform.uno/">Gallery</a> ·
  <a href="https://github.com/unoplatform/uno.samples">Samples</a> ·
  <a href="https://platform.uno/blog/">Blog</a> ·
  <a href="https://platform.uno/discord">Discord</a>
</p>

---

## 💜 Why Uno Platform

- **Write it once, for real.** One single-project app, one set of XAML pages, one set of view models. Uno Platform takes care of each platform's window, input, accessibility and packaging.
- **The WinUI API, everywhere.** You use the same `Microsoft.UI.Xaml` controls, styles, data binding and Composition API as on Windows. Controls are increasingly ported from WinUI's own C++ sources, and the default styles come from WinUI's own `generic.xaml`.
- **One drawn UI, one pipeline.** Uno Platform draws the UI itself through a single rendering pipeline, so your app looks and behaves consistently on a phone, in a browser, on an Apple TV and on the desktop, and a fix lands on every platform at once. You can still embed [native views](https://platform.uno/docs/articles/features/using-skia-hosting-native-controls.html) where you need them, such as a map or a platform SDK control.
- **Your choice of renderer.** Skia is the default, and WebGPU is available as an opt-in preview. Scrolling and animation run on the compositor's frame clock, so content can move on every frame of a 120 Hz screen.
- **A fast inner loop.** Hot Reload updates XAML and C# in your running app, and AI agents can read the docs and drive your live app through the Uno Platform MCPs.
- **Lean and simple.** `Uno.Sdk` single-project apps keep the project format simple and the package list short.
- **Free and open source.** Uno Platform is licensed under Apache 2.0, and developed in the open, right here.

Many more reasons in [Why Uno Platform](https://platform.uno/docs/articles/concepts/overview/why-uno-platform.html).

<p align="center">
  <img alt="The Uno Platform stack: renderers (Skia, WebGPU), the UI framework (single codebase, single project, Uno.Sdk), XAML and C# markup, themes, extensions, toolkit, third-party libraries and tools, and MCP for AI readiness, all on top of .NET and running on mobile, web, desktop and embedded" width="90%" src="doc/images/uno-platform-stack.png" />
</p>

## 🚀 Quick start

Uno Platform fits the way you like to work. Pick a path:

- **Agentic: start in the browser.** Open [Uno Platform Studio](https://studio.platform.uno) and let it set up the environment for you, or [download Studio](https://aka.platform.uno/studio) to work locally.
- **IDE: start where you already live.** Uno Platform has extensions for [**Visual Studio**](https://aka.platform.uno/vs-extension-marketplace), [**Visual Studio Code**](https://aka.platform.uno/vscode-extension-marketplace) and [**JetBrains Rider**](https://aka.platform.uno/rider-extension-marketplace), plus a [live project wizard](https://aka.platform.uno/app-wizard) to choose your platforms and features. The [getting started guide](https://aka.platform.uno/get-started) walks you through each setup.
- **Command line: start with the CLI.** You need the [.NET SDK](https://dotnet.microsoft.com/download). Let [Uno.Check](https://aka.platform.uno/uno-check) install the workloads for the platforms you target, then create an app from the [`dotnet new` templates](https://platform.uno/docs/articles/get-started-dotnet-new.html):

  ```bash
  dotnet tool update -g uno.check
  uno-check

  dotnet new install Uno.Templates
  dotnet new unoapp -o MyApp

  cd MyApp/MyApp
  dotnet run -f net10.0-desktop
  ```

## 🖥️ Where your app runs

| Platform | Target framework | Notes |
|---|---|---|
| **Windows** | `net10.0-desktop` | Rendered by Uno Platform in a Win32 window |
| | `net10.0-windows10.0.19041` | Runs on WinUI itself, through the Windows App SDK |
| **macOS** | `net10.0-desktop` | Metal-accelerated |
| **Linux** | `net10.0-desktop` | X11, or the framebuffer for embedded devices |
| **Web** | `net10.0-browserwasm` | WebAssembly, in desktop and mobile browsers |
| **Android** | `net10.0-android` | Android 7.0 (API 24) and later |
| **iOS and iPadOS** | `net10.0-ios` | iOS 15 and later |
| **Apple TV** | `net10.0-tvos` | tvOS 15 and later |

The examples here use .NET 10, and newer .NET releases are supported too. The [supported platforms page](https://platform.uno/docs/articles/getting-started/requirements.html) has the full details.

Upgrading an existing app? See the [migration guides](https://platform.uno/docs/articles/migrating-from-previous-releases.html).

## 🛠️ How it works

```mermaid
flowchart LR
    A["Your app<br/>C#, XAML<br/>WinUI API"] --> B["Uno Platform<br/>controls, layout,<br/>text, input,<br/>accessibility"]
    B --> C["Rendering<br/>Skia (default)<br/>WebGPU (preview)"]
    C --> D["Windows, macOS,<br/>Linux, Web,<br/>Android, iOS,<br/>Apple TV"]
    A -. "Windows App<br/>SDK head" .-> E["WinUI<br/>on Windows"]
```

Uno Platform implements the WinUI API on top of a single rendering pipeline. Each platform gets a thin host for its window, input and system services, and the UI itself is drawn through a pluggable rendering backend. Skia is the default, and WebGPU is an opt-in preview. On Windows, you can also build the same app against WinUI itself.

## 🧰 Tools for a productive dev loop

- **[Hot Reload](https://aka.platform.uno/hot-reload)**: change XAML and C# while your app runs, without losing its state.
- **[Hot Design®](https://aka.platform.uno/hot-design)**: turns your running app into a visual designer, so you can edit the live UI and keep the XAML in sync. Part of Uno Platform Studio.
- **[Uno Platform Studio](https://aka.platform.uno/studio)**: a separate productivity suite from the Uno Platform team. Next to Hot Design, it includes the [Studio Agent](https://aka.platform.uno/studio-agent) and the [Figma plugin](https://aka.platform.uno/Design-to-Code) for design-to-code. Hot Reload and the MCPs are included in the free Community plan; see [the plans](https://platform.uno/select-subscription/) for the rest.

<p align="center">
  <img alt="Hot Design, the Uno Platform Studio visual designer, editing a running app" width="90%" src="https://github.com/user-attachments/assets/0962dbac-2130-4d2d-b187-71974160ddbe" />
</p>

## 🤖 Working with agents

Uno Platform is friendly to AI coding agents, and gets better with the right context:

- **Two MCP servers.** The remote [docs MCP](https://platform.uno/docs/articles/features/using-the-uno-mcps.html) gives your agent up-to-date Uno Platform documentation and best-practice prompts. The local App MCP lets it see and interact with your running app: take screenshots, click, type and inspect the visual tree. Register them with [`uno-devserver mcp install`](https://platform.uno/docs/articles/dev-server.html), see [the MCPs page](https://aka.platform.uno/mcp), or call the same tools from scripts and CI with [`uno-devserver app`](doc/articles/features/devserver-app-commands.md).
- **Skills and plugins.** The `uno-platform-studio` plugin bundles a catalog of agent skills (MVUX, navigation, Uno Toolkit, theming, UI testing and more) for Claude Code, Codex and GitHub Copilot CLI. Cursor and Google Antigravity don't support the plugin format yet, so you copy the skills in by hand. See [Skills & Plugins](https://platform.uno/docs/articles/external/studio-docs/Agent/uno-platform-studio-skills.html).
- **Step-by-step guides** for [Claude Code](https://platform.uno/docs/articles/get-started-ai-claude.html), [Codex](https://platform.uno/docs/articles/get-started-ai-codex.html), [GitHub Copilot CLI](https://platform.uno/docs/articles/get-started-ai-gh-copilot-cli.html), [Cursor](https://platform.uno/docs/articles/get-started-ai-cursor.html) and [Google Antigravity](https://platform.uno/docs/articles/get-started-ai-google-antigravity.html). Visual Studio and VS Code with Copilot work too, see the [getting started guide](https://aka.platform.uno/get-started).
- **Contributing with an agent?** The repository's [AGENTS.md](AGENTS.md) and [`.claude`](.claude) folder describe the build rules, platform targeting, runtime tests and samples, so your agent follows the same conventions we do.

## 🌱 Ecosystem

| Project | What it gives you |
|---|---|
| [Uno.Extensions](https://github.com/unoplatform/uno.extensions) | Hosting, navigation, configuration, HTTP, authentication, localization and logging |
| [Uno.Toolkit](https://github.com/unoplatform/uno.toolkit.ui) | Extra controls and helpers, such as `AutoLayout`, `TabBar` and `DrawerFlyout` |
| [Uno.Themes](https://github.com/unoplatform/uno.themes) | Material, Cupertino and Simple themes, on top of the built-in Fluent styles |
| [Uno.Samples](https://github.com/unoplatform/uno.samples) | Sample apps and tutorials for specific features |
| [Uno Gallery](https://gallery.platform.uno/) | Every control and theme, live in your browser ([source](https://github.com/unoplatform/uno.gallery)) |
| [Uno Chefs](https://github.com/unoplatform/uno.chefs) | A complete reference app, built with the recommended practices |

Uno Platform apps also work with the [Windows Community Toolkit](https://aka.platform.uno/install-uno-community-toolkit), CommunityToolkit.Mvvm, SkiaSharp and [many other libraries](https://aka.platform.uno/supported-libraries).

## 🤝 Contributing

Uno Platform is built in the open, and contributions of every size are welcome: bug reports, docs fixes, samples, new controls.

There has never been a better time to start. With one rendering pipeline, a control has one implementation, so a fix lands on every platform at once. A single `Uno.Sdk` SamplesApp targets every platform, and doubles as the runtime-test runner. Many controls are ported from WinUI's C++ sources into C# files that mirror the original headers (`.h.mux.cs`, `.mux.cs`), so if you know where something lives in WinUI, you can usually find it here.

1. Read the [contribution guide](CONTRIBUTING.md) and [Contributing to Uno Platform](https://platform.uno/docs/articles/uno-development/contributing-intro.html).
2. Build the repository with [Building Uno.UI](https://platform.uno/docs/articles/uno-development/building-uno-ui.html), and try your change in the [SamplesApp](https://platform.uno/docs/articles/uno-development/working-with-the-samples-apps.html).
3. Pick a [good first issue](https://github.com/unoplatform/uno/issues?q=is%3Aissue%20is%3Aopen%20label%3A%22good%20first%20issue%22), or tell us what you'd like to work on.

## 💬 Community and support

- Chat with the team and the community on [Discord](https://platform.uno/discord).
- Ask questions and share ideas in [GitHub Discussions](https://github.com/unoplatform/uno/discussions).
- Report bugs and request features in [GitHub Issues](https://github.com/unoplatform/uno/issues/new/choose).
- Follow the [blog](https://platform.uno/blog/), [X](https://x.com/unoplatform) and [YouTube](https://www.youtube.com/@unoplatform) for news and deep dives.
- Learn at your own pace: Tim Corey's third-party course, [Uno Platform from start to finish](https://www.devforge.com/courses/uno-from-start-to-finish/), takes you through building an app, and there are more tutorials in the [docs](https://aka.platform.uno/uno-docs-intro) and [Uno.Samples](https://github.com/unoplatform/uno.samples).
- Need help shipping? See [professional support](https://platform.uno/support/) and [case studies](https://platform.uno/case-studies/).

## 💐 Thanks to our contributors

[![Uno Platform contributors](https://contrib.rocks/image?repo=unoplatform/uno&max=500&columns=15)](https://github.com/unoplatform/uno/graphs/contributors)

Made with [contrib.rocks](https://contrib.rocks).

## 📄 License

Uno Platform is licensed under the [Apache 2.0 License](License.md). Please read our [Code of Conduct](CODE_OF_CONDUCT.md) before participating, and report security issues as described in [SECURITY.md](SECURITY.md).
