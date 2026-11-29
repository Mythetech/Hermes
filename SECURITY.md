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

### What Hermes Does NOT Do

The framework intentionally excludes:

- **Direct network requests** - All HTTP/WebSocket handled by WebView engine
- **Credential storage** - Applications must implement their own secure storage
- **Process spawning** - No `Process.Start()` or shell execution in the core library
- **File system access** - Beyond window state persistence in standard app data directories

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

### Custom Scheme Handlers

If you register custom scheme handlers:

```csharp
window.RegisterCustomScheme("myscheme", (url) => {
    // IMPORTANT: Validate the URL path
    var uri = new Uri(url);
    var path = uri.AbsolutePath;

    // Prevent path traversal
    if (path.Contains(".."))
        return (null, null);

    // Only serve from allowed directory
    var safePath = Path.GetFullPath(Path.Combine(AllowedRoot, path.TrimStart('/')));
    if (!safePath.StartsWith(AllowedRoot))
        return (null, null);

    // Serve the file
    return (File.OpenRead(safePath), GetContentType(path));
});
```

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

Individual WebMessage size is not limited by the framework. Applications should validate and limit message sizes in their Blazor components to prevent memory exhaustion.

### Static Asset Provider

Static web assets are resolved from a compile-time manifest. The manifest paths are trusted because they're generated at build time, not from user input.

### Window State Persistence

Window position and size are stored in plaintext JSON at platform-specific locations:

- Windows: `%LOCALAPPDATA%\Hermes\WindowState\`
- macOS: `~/Library/Application Support/Hermes/WindowState/`
- Linux: `~/.local/share/Hermes/WindowState/`

This data reveals application usage patterns but contains no credentials or sensitive content.

## Secure Development Practices

### Secrets Management

**Never** store secrets in `appsettings.json` or embed them in source code. Use:

- Environment variables for deployment secrets
- Platform-specific secure storage (Windows Credential Manager, macOS Keychain, etc.)
- User-prompted credentials stored in memory only

### Input Validation

Treat all WebMessage input as untrusted:

```csharp
backend.WebMessageReceived += (message) => {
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
};
```

### Content Security Policy

Add CSP headers to your HTML to restrict script execution:

```html
<meta
  http-equiv="Content-Security-Policy"
  content="default-src 'self'; script-src 'self' 'unsafe-eval'; style-src 'self' 'unsafe-inline';"
/>
```

For Blazor applications, `'unsafe-eval'` is required for WebAssembly.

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
