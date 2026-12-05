# Hermes Security

This document describes the security architecture of Hermes and provides guidance for building secure applications with the framework.

## Security Architecture

### WebView Sandbox Delegation

Hermes delegates all web content rendering and JavaScript execution to platform-native WebView engines:

| Platform | WebView Engine           | Sandbox                        |
| -------- | ------------------------ | ------------------------------ |
| Windows  | WebView2 (Chromium/Edge) | Chromium multi-process sandbox |
| macOS    | WKWebView                | WebKit process isolation       |
| Linux    | WebKit2GTK               | WebKit process isolation       |

The framework does not implement custom JavaScript engines, parsers, or network stacks. Security updates to WebView engines are delivered through OS updates.

### Trust Boundaries

```
┌─────────────────────────────────────────────────────────┐
│  .NET Application (Hermes + Blazor)                     │
│  ┌─────────────────────────────────────────────────┐    │
│  │ Application Code / Blazor Components            │    │
│  └───────────────────┬─────────────────────────────┘    │
└──────────────────────┼──────────────────────────────────┘
                       │
            ┌──────────┴──────────┐
            ↓                     ↓
   [WebMessage Channel]    [Custom Scheme Handler]
            │                     │
┌───────────▼─────────────────────▼───────────────────────┐
│  WebView Process (OS-level sandbox)                      │
│  ┌─────────────────────────────────────────────────┐    │
│  │ JavaScript / Web Content                         │    │
│  └─────────────────────────────────────────────────┘    │
└─────────────────────────────────────────────────────────┘
```

**Key boundaries:**

- JavaScript ↔ .NET: Messages passed as strings via `window.external.sendMessage()` / `WebMessageReceived`, from the top frame only (see [Frames](#frames))
- Custom Schemes: HTTP-like requests intercepted by .NET handler, responses returned as streams
- Native P/Invoke: Platform backends communicate with native libraries for window management

### Network, Processes and Files

- **Network:** the page's HTTP and WebSocket traffic is the WebView's own. Hermes itself connects only to development servers: `Hermes.Web` probes the dev server passed to `UseFrontend` in the Development environment, and Blazor hot reload listens on a loopback port under `dotnet watch`.
- **Credentials:** Hermes stores none. Applications must implement their own secure storage.
- **Processes:** Hermes starts one only when the app calls `Opener`. `OpenUrl` accepts only `http` and `https` URLs, but `OpenFile` and `RevealInFileManager` take any path, so never pass them a path the page supplied without checking it.
- **Files:** Hermes writes window state and the key-value store under its app data directory, WebView2's user data under `%LOCALAPPDATA%\Hermes\WebView2` on Windows, a launch-at-login entry when the app enables autostart, and a smoke verdict file when `HERMES_SMOKE_TEST_RESULT` names one.

## Configuration for Production

### DevTools

Developer tools are **disabled by default** (`DevToolsEnabled = false`). This prevents end users from inspecting application internals, modifying DOM, or executing arbitrary JavaScript.

If you explicitly enable DevTools for debugging:

```csharp
window.SetDevToolsEnabled(true); // Only for development
```

Ensure this is disabled in release builds.

### Context Menu

The browser context menu is enabled by default. For kiosk-mode or locked-down applications, disable it:

```csharp
window.SetContextMenuEnabled(false);
```

This prevents users from accessing "Inspect Element" or other browser-provided menu items.

### Custom Scheme and Request Handlers

A handler registered with `RegisterCustomScheme` or `MapRequestHandler` answers any URL the page asks for under its scheme or path, so validate the path before it reaches the file system:

```csharp
var root = Path.GetFullPath(allowedRoot) + Path.DirectorySeparatorChar;
var scheme = OperatingSystem.IsWindows() ? "http" : "app";

window.RegisterCustomScheme(scheme, url =>
{
    // AbsolutePath leaves %2F and %2E escaped, so unescape it before checking it
    var path = Uri.UnescapeDataString(new Uri(url).AbsolutePath).TrimStart('/');
    var fullPath = Path.GetFullPath(Path.Combine(root, path));

    // The trailing separator on root keeps a sibling such as "media-private" from passing for "media"
    if (!fullPath.StartsWith(root, StringComparison.Ordinal) || !File.Exists(fullPath))
        return (null, null);

    return (File.OpenRead(fullPath), null);
});
```

A null stream answers 404, and a null content type is inferred from the file extension. On Windows, WebView2 cannot navigate the top-level page to a custom scheme, so Hermes serves the app from `http://localhost` there and an `http` handler sees only requests for that origin.

## Known Considerations

### Frames

Only the top frame of a Hermes window can reach the host, on every platform. A cross-origin iframe can't send web messages, start a window drag, or report a drop:

- **macOS:** the WebKit message handlers ignore messages from every frame but the main frame.
- **Linux:** the bridge is injected into the top frame only, and it prefixes every message with a random token created for each window. The host drops any message without that token, so only script holding it can reach the host.
- **Windows:** WebView2 delivers web messages from the top-level document only, and Hermes also drops any message whose sender doesn't have the top-level document's origin. The bridge script runs in the top frame only.

A same-origin iframe can script its parent, including the parent's bridge, so treat one as part of your app.

On Windows, Hermes intercepts requests for the app's origin, `http://localhost/`, and nothing else. A request for any other origin, such as an iframe at `http://127.0.0.1:5123/`, goes to the network as it would in a browser, with its own scripts, fetches and WebSockets. App responses carry `Access-Control-Allow-Origin: http://localhost`, so pages from other origins can't read them. On macOS app responses carry no CORS header, and on Linux they allow `app://localhost` only.

That makes a cross-origin iframe a safe place for untrusted content, such as a preview of a project's own pages. The top frame is different: whatever page holds it holds the bridge.

**Guidance:** keep the top frame on your app's origin. Hermes doesn't yet stop the top frame navigating to another site, for example when someone clicks an external link, so open external links with `Opener.OpenUrl` instead of navigating the window.

### Dev Server (Hermes.Web)

`UseFrontend(devServer: "http://localhost:5173")` loads the dev server only when the app runs in the Development environment and something answers at that address. Otherwise the window serves the built frontend from `wwwroot`.

The environment is read when the app starts, from `--environment` and then `DOTNET_ENVIRONMENT`, so it is not fixed by the build. A published app runs as Development on a machine where `DOTNET_ENVIRONMENT=Development` is set for every process. It then loads whatever answers on the dev server's port, such as another project's dev server or a process another user started, and that page holds the bridge to the app's handlers.

**Guidance:** set `DOTNET_ENVIRONMENT=Development` in a launch profile or in the shell you develop in, not machine-wide on machines that run published apps. A launcher that must never load a dev server can pass `--environment Production`, which wins over the variable when the app passes its arguments to `HermesWebAppBuilder.CreateDefault(args)`.

### WebMessage Size

Individual WebMessage size is not limited by the framework. Applications should validate and limit what their handlers accept, in Blazor components, `Hermes.Web` bridge handlers and `OnWebMessage` handlers alike, to prevent memory exhaustion.

### Static Asset Provider

Static web assets are resolved from a compile-time manifest. The manifest paths are trusted because they're generated at build time, not from user input.

Under `dotnet watch`, the Blazor hot reload server serves the same assets over HTTP on 127.0.0.1 only, on a port of its own that the app's configuration and environment variables cannot change: what the manifest maps (the app's and referenced libraries' `wwwroot`, NuGet packages' `staticwebassets` folders under `_content/{Package}`, scoped CSS bundles and `_framework`), files added under a project's `wwwroot` after the build, the build output's `wwwroot`, and the paths given to `MapRequestHandler`. Only dot-prefixed, hidden and system files are refused, not files inside a dot folder such as `.well-known`. Any process on the machine can request them while the app runs. Requests whose Host is not `127.0.0.1`, `localhost` or `[::1]` are refused, so a web page that rebinds its own name to 127.0.0.1 cannot read them.

### Window State Persistence

Window position and size are stored in plaintext JSON at platform-specific locations:

- Windows: `%LOCALAPPDATA%\Hermes\WindowState\`
- macOS: `~/Library/Application Support/Hermes/WindowState/`
- Linux: `$XDG_DATA_HOME/Hermes/WindowState/` (`~/.local/share/Hermes/WindowState/` when it is unset)

This data reveals application usage patterns but contains no credentials or sensitive content. The key-value store writes plaintext JSON the same way, under `KvStore`, so keep secrets out of it.

## Secure Development Practices

### Secrets Management

**Never** store secrets in `appsettings.json` or embed them in source code. Use:

- Environment variables for deployment secrets
- Platform-specific secure storage (Windows Credential Manager, macOS Keychain, etc.)
- User-prompted credentials stored in memory only

### Input Validation

Treat all WebMessage input as untrusted:

```csharp
window.OnWebMessage(message =>
{
    // Validate JSON structure
    if (!TryParseMessage(message, out var command))
        return;

    // Validate command type
    if (!AllowedCommands.Contains(command.Type))
        return;

    // Validate parameters
    if (!ValidateParameters(command))
        return;

    // Process
    HandleCommand(command);
});
```

`Hermes.Web` bridge handlers get typed arguments, but still check ranges and sizes, and keep exception messages free of internals: a handler that throws rejects the call with its message, so the page sees it.

### Content Security Policy

Add a CSP meta tag to your host page to limit what injected markup can do:

```html
<meta
  http-equiv="Content-Security-Policy"
  content="default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:"
/>
```

Hermes inlines `blazor.webview.js` into a Blazor app's host page, so a `script-src` without `'unsafe-inline'` stops Blazor from starting. The app's origin differs per platform and under hot reload, so test a policy on Windows, macOS and Linux before shipping it.

### Keep WebView Updated

On Windows, ensure the WebView2 Runtime is updated. Hermes uses the Evergreen distribution which auto-updates, but enterprise deployments may use Fixed Version which requires manual updates.

## Supported Versions

| Version | Supported |
| ------- | --------- |
| 1.x     | Yes       |

## Reporting a Vulnerability

If you discover a security vulnerability in Hermes, please report it responsibly:

1. **Email:** security@mythetech.com
2. **Include:** Description, reproduction steps, potential impact
3. **Response:** We will acknowledge within 48 hours
4. **Timeline:** We aim to release fixes within 30 days of confirmed vulnerabilities

Please do not open public issues for security vulnerabilities.

## Third-Party Dependencies

Hermes relies on these security-relevant dependencies:

| Dependency         | Purpose        | Updates                |
| ------------------ | -------------- | ---------------------- |
| WebView2 (Windows) | Browser engine | Microsoft auto-updates |
| WKWebView (macOS)  | Browser engine | Apple OS updates       |
| WebKit2GTK (Linux) | Browser engine | Distribution packages  |
| System.Text.Json   | JSON parsing   | .NET runtime updates   |
