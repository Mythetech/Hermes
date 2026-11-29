# Hermes

A modern, AOT-compatible native desktop framework for .NET 10.

[![NuGet](https://img.shields.io/nuget/v/Mythetech.Hermes)](https://www.nuget.org/packages/Mythetech.Hermes)
[![License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![Build and Publish NuGet](https://github.com/Mythetech/Hermes/actions/workflows/nuget-publish.yml/badge.svg)](https://github.com/Mythetech/Hermes/actions/workflows/nuget-publish.yml)
[![Integration Tests](https://github.com/Mythetech/Hermes/actions/workflows/integration-test.yml/badge.svg)](https://github.com/Mythetech/Hermes/actions/workflows/integration-test.yml)
[![On-Demand Smoke Test](https://github.com/Mythetech/Hermes/actions/workflows/smoke-test.yml/badge.svg)](https://github.com/Mythetech/Hermes/actions/workflows/smoke-test.yml)

## Overview

Hermes is a cross-platform desktop framework that enables .NET developers to create native desktop applications with web-based UIs. It provides native windows, menus, dialogs, and WebView integration across Windows, macOS, and Linux.

Designed for .NET 10 and modern development workflows, Hermes prioritizes AOT compatibility, minimal native code, and runtime performance. Unlike frameworks that rely on large C++ codebases, Hermes uses pure C# on Windows (via CsWin32 source generators) and thin native shims on macOS and Linux, totaling approximately 4,900 lines of native code.

## Features

- **Native Windows and WebView** Platform-native windows with embedded WebView2 (Windows), WebKitGTK (Linux), and WKWebView (macOS)
- **Native Menus** Full menu bar support with keyboard accelerators and runtime modification for plugin systems
- **Context Menus** Native right-click menus with screen coordinate positioning
- **File Dialogs** Native open, save, and folder selection dialogs with file filters
- **Native Notifications** Notification-center integration on every platform with click-to-navigate payloads
- **AOT Compatible**,Designed for Native AOT from day one using `LibraryImport` instead of `DllImport`
- **Blazor Integration** First-class support for Blazor applications via `Hermes.Blazor`
- **Blazor Hot Reload** Zero-config CSS and component hot reload via `dotnet watch`, no setup required
- **JavaScript and TypeScript Frontends** React, Svelte or plain TypeScript apps via `Hermes.Web`, with a typed bridge to .NET and Vite dev server support
- **Global Hotkeys, Drag and Drop, Rich Clipboard** System-wide shortcuts, drops in and drags out with real file paths, and clipboard formats beyond text
- **Cross-Platform** Single codebase targeting Windows, macOS, and Linux
- **Minimal Dependencies** Pure C# on Windows; thin native layers only where required

## Platform Support

| Platform      | Runtime | WebView       | Status    |
| ------------- | ------- | ------------- | --------- |
| Windows 10/11 | .NET 10 | WebView2      | Supported |
| macOS 12+     | .NET 10 | WKWebView     | Supported |
| Linux (x64)   | .NET 10 | WebKitGTK 4.x | Supported |
| Linux (arm64) | .NET 10 | WebKitGTK 4.x | Supported |

## Getting Started

### Installation

```shell
dotnet add package Mythetech.Hermes
```

For Blazor applications:

```shell
dotnet add package Mythetech.Hermes.Blazor
```

### Basic Example

```csharp
using Hermes;

var window = new HermesWindow()
    .SetTitle("My Application")
    .SetSize(1024, 768)
    .Center()
    .Load("https://example.com");

window.WaitForClose();
```

### Blazor Example

```csharp
using Hermes;
using Hermes.Blazor;

HermesWindow.Prewarm();

var builder = HermesBlazorAppBuilder.CreateDefault(args);

builder.ConfigureWindow(options =>
{
    options.Title = "My Blazor App";
    options.Width = 1024;
    options.Height = 768;
    options.CenterOnScreen = true;
});

builder.RootComponents.Add<App>("#app");

var app = builder.Build();
app.Run();
```

## Native Menus

Hermes provides a fluent API for building native menus with full support for runtime modification, enabling dynamic plugin loading scenarios.

```csharp
// Build menus with fluent API
window.MenuBar
    .AddMenu("File", file =>
    {
        file.AddItem("New", "file.new", item => item.WithAccelerator("Ctrl+N"))
            .AddItem("Open...", "file.open", item => item.WithAccelerator("Ctrl+O"))
            .AddSeparator()
            .AddItem("Save", "file.save", item => item.WithAccelerator("Ctrl+S"))
            .AddItem("Exit", "file.exit");
    })
    .AddMenu("Edit", edit =>
    {
        edit.AddItem("Undo", "edit.undo", item => item.WithAccelerator("Ctrl+Z"))
            .AddItem("Redo", "edit.redo", item => item.WithAccelerator("Ctrl+Y"))
            .AddSeparator()
            .AddItem("Cut", "edit.cut", item => item.WithAccelerator("Ctrl+X"))
            .AddItem("Copy", "edit.copy", item => item.WithAccelerator("Ctrl+C"))
            .AddItem("Paste", "edit.paste", item => item.WithAccelerator("Ctrl+V"));
    });

// Handle menu clicks
window.MenuBar.ItemClicked += itemId =>
{
    if (itemId == "file.exit")
        window.Close();
};

// Runtime modification for plugins
window.MenuBar.AddMenu("Plugins", plugins =>
{
    plugins.AddItem("My Plugin", "plugins.myplugin");
});
```

Accelerators automatically translate between platforms, `Ctrl+S` on Windows/Linux becomes `Cmd+S` on macOS.

## Serving App Content

Map a path under the app's own origin to a handler, and the page can load content the app produces, such as images from disk, by URL:

```csharp
builder.MapRequestHandler("/media", url =>
{
    var file = Path.Combine(mediaFolder, Path.GetFileName(new Uri(url).AbsolutePath));
    return File.Exists(file) ? (File.OpenRead(file), null) : (null, null);
});
```

```html
<img src="/media/cover.png" />
```

A handler can also come from the app's services with `builder.MapRequestHandler<CoverImages>("/covers")`, where `CoverImages` implements `IHermesRequestHandler`. Handlers run synchronously on the thread serving the WebView, so they should return content that is already at hand. A null stream answers 404, and a null content type is inferred from the extension.

## Architecture

Hermes minimizes native code by leveraging platform-specific .NET capabilities:

| Platform | Approach                                   |
| -------- | ------------------------------------------ |
| Windows  | CsWin32 source generators + WebView2 NuGet |
| macOS    | Thin Objective-C shim with `LibraryImport` |
| Linux    | Thin C shim with `LibraryImport`           |

This architecture provides:

- **Easier maintenance**, Most logic lives in C#, not platform-specific native code
- **AOT compatibility**, `LibraryImport` generates marshalling code at compile time
- **Reduced build complexity**, No C++ toolchain required on Windows

For detailed technical information, see [ARCHITECTURE.md](ARCHITECTURE.md).

## Packages

| Package                                                                                 | Description                                   |
| --------------------------------------------------------------------------------------- | --------------------------------------------- |
| [Mythetech.Hermes](https://www.nuget.org/packages/Mythetech.Hermes)                     | Core framework                                |
| [Mythetech.Hermes.Blazor](https://www.nuget.org/packages/Mythetech.Hermes.Blazor)       | Blazor integration                            |
| [Mythetech.Hermes.Web](https://www.nuget.org/packages/Mythetech.Hermes.Web)             | JavaScript and TypeScript frontends           |
| [Mythetech.Hermes.Hosting](https://www.nuget.org/packages/Mythetech.Hermes.Hosting)     | Generic host and smoke mode, shared by both   |
| [Mythetech.Hermes.Testing](https://www.nuget.org/packages/Mythetech.Hermes.Testing)     | Test backends and assertions                  |
| [@mythetech/hermes-bridge](https://www.npmjs.com/package/@mythetech/hermes-bridge)      | TypeScript bridge for `Hermes.Web` apps       |
| [@mythetech/hermes-react](https://www.npmjs.com/package/@mythetech/hermes-react)        | React hook for the bridge                     |
| [@mythetech/hermes-svelte](https://www.npmjs.com/package/@mythetech/hermes-svelte)      | Svelte stores for the bridge                  |

## Documentation

- [Architecture Overview](ARCHITECTURE.md): Technical design and platform strategy
- [Platform Differences](PLATFORM-DIFFERENCES.md): Cross-platform behavior notes
- [Roadmap](ROADMAP.md): Planned features and enhancements

## License

Hermes is open source under the [MIT License](LICENSE).
