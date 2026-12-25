# Changelog

All notable changes to this project will be documented in this file.

## [1.5.6] - 2026-12-24

### Fixed

- macOS: in an Open dialog, a filter written as `*.dll` shows the same files as `dll`, and `*`, `*.*` and a filter without extensions show every file, as on Windows and Linux. `*.dll` and `*.*` were ignored, and `*` on its own matched no file. Save dialogs read filters as before
- Linux: writing to the clipboard on a Wayland server that offers no input seat, as some headless ones do, throws an `IOException`. It crashed the app
- Windows: a file dialog filter written as `.dll` or `*.dll` shows the same files as `dll`, and `*.*` shows every file, as on Linux. With `*.dll` the dialog hid `MyPlugin.dll`, and with `*.*` it hid files without an extension
- Linux: changing a menu item's `Accelerator` changes the key that runs it and the text beside it, and clearing it leaves none. The old key kept working and stayed in the menu
- Linux: the shortcut of a disabled menu item does nothing, and the page receives the key. It ran the item
- Linux: items and separators added to a submenu appear in the menu, also in a submenu of a submenu. The submenu was empty
- Linux: `RemoveMenu` removes the menu from the menu bar. Its name stayed there with nothing to open
- Linux: with a custom title bar, the shortcut of a menu item added after the page loaded works without a reload
- Linux: a menu shortcut with the Win key, such as `Win+S`, no longer runs its item when S is pressed on its own
- Windows and Linux: removing a menu, or on Linux an app menu item, ends its shortcuts. They still ran the removed items

## [1.5.5] - 2026-12-24

### Fixed

- Windows: items in a submenu can be disabled, checked, relabelled and removed, given a new shortcut, and added with `InsertItem`. `InsertItem` threw, and the others did nothing. Items in the app menu can be disabled, checked, relabelled and given a new shortcut too
- Windows: a menu item stays disabled or checked when its `Label` or `Accelerator` changes, also in context menus and tray menus. It became enabled and unchecked. In the menu bar, a new label also keeps the shortcut shown beside it
- Windows: removing a menu bar item frees its shortcut for another item

## [1.5.4] - 2026-12-24

### Fixed

- Linux: work sent to the UI thread, such as Blazor renders, `Invoke` and messages to the page, runs while the page sends many messages. It waited until the page fell silent, so an app under a steady stream of them could stop updating

## [1.5.3] - 2026-12-24

### Changed

- macOS: a quit (Cmd+Q, the Dock, a quit Apple event, logout) asks the `OnCloseRequested` handler and raises `Closing`, as the close button does. A handler that returns false keeps the app running. A hidden or minimized window is shown when the app does not quit at once, so a prompt in its page can be seen. A quit used to close the window without either, which lost unsaved work and, with remembered window state, the window's last position and size
- macOS and Linux: `HermesWindow.Close()` asks the `OnCloseRequested` handler and raises `Closing`, as it already did on Windows. An app that calls `Close()` after its own prompt is asked again, so make the prompt the handler's
- Windows: F5 and Ctrl+R no longer reload the page unless `DevToolsEnabled` is on. A reload lost everything the page held. The page still receives the keys
- A close requested while the `OnCloseRequested` handler is still deciding no longer runs the handler a second time

### Fixed

- Windows: the page has the keyboard when the app's window comes back to the front, such as after Alt+Tab or a dialog, and when it first opens. Keys went nowhere until a click in the page
- Windows: the shortcuts of a native menu bar work while the page has the keyboard. They stopped at the first click in the page. The page no longer receives a key that is an enabled menu item's shortcut, so a handler of its own for the same key stops running. It keeps the editing keys, such as Ctrl+C and Ctrl+Z, characters typed with AltGr, and keys without Ctrl or Alt other than the function keys
- Windows: changing a menu item's `Accelerator` changes the key that runs it. Only the text in the menu changed
- Windows: a tray icon configured before `Show()`, the documented order, shows its icon, tooltip and menu. It showed the generic application icon with no tooltip, and a right-click did nothing. Hiding and showing the icon again keeps all three, and `.png` icons work as documented
- Linux: an Open or Save dialog with a file filter shows the files that match it. The filters' patterns never reached GTK, so the dialog showed folders only. Upper and lower case extensions both match, as on Windows and macOS, and `sln`, `.sln` and `*.sln` mean the same
- Linux: the close button in `HermesTitleBar` asks the `OnCloseRequested` handler and raises `Closing`. It destroyed the window without either
- macOS: `Closing` is raised for a close that an `OnCloseRequested` handler allowed
- An app whose WebView process crashed can be closed when it has an `OnCloseRequested` handler. The page that would show the prompt is gone, so the handler is no longer asked until the app registers one again

## [1.5.2] - 2026-12-16

### Added

- `HermesWindow.Prewarm(params string[] customSchemes)` names the custom schemes the app's windows will register, such as `HermesWindow.Prewarm("art")`. WebView2 fixes an environment's custom schemes when it creates it, so on Windows an app that calls `Prewarm()` must name there every scheme other than http and https that it registers. Other platforms ignore the names

### Changed

- Windows: each app keeps its WebView2 data in a folder of its own, `%LOCALAPPDATA%\Hermes\WebView2\{entry assembly name}`. Every Hermes app used to share `%LOCALAPPDATA%\Hermes\WebView2`, and with it the local storage, IndexedDB and cookies of the one `http://localhost` origin they are all served from. Nothing is moved over, so an app's web storage on Windows starts empty once after the update
- Windows: `RegisterCustomScheme` with a scheme other than http and https throws `InvalidOperationException` once the WebView2 environment was created without it, as happens when the app calls `Prewarm()` without naming it. The message names the `Prewarm` call to add. Such a scheme never reached its handler on Windows before (see Fixed)
- macOS and Linux: a custom scheme response is copied once on its way to the WebView, from the handler's stream straight into native memory, which macOS hands to WebKit without another copy. It used to be copied four times on macOS and three on Linux

### Fixed

- Windows: a custom scheme other than http and https, such as `art://`, reaches its handler. WebView2 only routes a scheme registered when its environment is created, and Hermes never registered one, so every request for it failed. Name it in `Prewarm`, or, in an app that doesn't call `Prewarm`, register it before the first window is shown
- macOS: Hermes no longer sets WebKit's `domPasteAllowed` preference, which never applied (WebKit's key is `DOMPasteAllowed`) and logged `Failed to enable domPasteAllowed` each time a window was created. Paste in the page works as before
- macOS and Linux: registering a custom scheme after the window's WebView was created throws a message that names the scheme and says to register it before `Show()`, `WaitForClose()` or a Hermes.Web app's `Run()`. It named only `Show()` and `WaitForClose()`, which a Hermes.Web app never calls

## [1.5.1] - 2026-12-05

### Fixed

- Blazor hot reload: under `dotnet watch`, the dev server serves every asset in the app's static web assets manifest, read by ASP.NET Core's own loader. The scoped CSS bundle (`{App}.styles.css`) and referenced libraries' `_content` used to answer 404 on every SDK, a net11 app stayed at "Loading..." because `_framework/blazor.webview.js` answered 404, and an app whose bundle's name sorted before its other top-level assets, such as one keeping its stylesheet in `wwwroot/css`, got a blank window because `/` answered 404
- Blazor hot reload: editing a `.razor.css` file, in the app or in a referenced library, updates the page's styles once its bundle is rebuilt, and so does editing a stylesheet in a library's `wwwroot`. Only the first content root in the manifest, usually the app's wwwroot, was watched. A library's scoped CSS reaches the page through an `@import` in the app's bundle whose URL never changes, so the page imports it again under a new URL. Only stylesheets the dev server serves are reloaded, so a font stylesheet from another site is no longer fetched again on every save
- Blazor hot reload: the several file events one rebuilt bundle raises refresh the page's stylesheets once, after they stop, and a change made while a reload was being sent to the page is no longer lost
- Blazor hot reload: the dev server answers only requests addressed to `127.0.0.1`, `localhost` or `[::1]`. A web page that rebound its own name to 127.0.0.1 could read the app's assets and `MapRequestHandler` responses
- Blazor hot reload: the dev server always listens on its own port on 127.0.0.1. `Kestrel` endpoints in the app's `appsettings.json` or in environment variables used to move it to another port or address, and `AllowedHosts` could make it refuse the WebView's requests
- Blazor hot reload: the dev server no longer prints its own "Now listening on", "Application started", "Hosting environment" and "Content root path" lines, which read as the app's
- Blazor hot reload: Ctrl+C ends an app running the dev server at once. The dev server's console lifetime took the signal, so the app kept running until it was killed
- Blazor hot reload: the dev server no longer serves the working directory's `wwwroot`, so the app's own stylesheets are found when `dotnet watch` is started from another folder, such as with `--project`. They used to answer 404 there

## [1.5.0] - 2026-11-29

### Added

- **Hermes.Web**: desktop apps with a JavaScript or TypeScript frontend, such as React or Svelte, instead of Blazor. `Mythetech.Hermes.Web` leaves preview and shares the other packages' version (it was `0.2.0-preview.1`), and `@mythetech/hermes-bridge`, `@mythetech/hermes-react` and `@mythetech/hermes-svelte` are published to npm for the first time, at the same version
  - `HermesWebAppBuilder` is a generic host builder like `HermesBlazorAppBuilder`, with `Services`, `Configuration`, `Logging`, `Metrics` and `Environment`. `CreateDefault(args)` adds `appsettings.json`, the environment's file, environment variables and the command line, and `CreateSlimBuilder(args)` adds none of them. Hosted services start once the window shows and stop in `DisposeAsync()`, and the window, the bridge, `IClipboard`, `IDragDrop`, `IGlobalHotkeys` and `INativeNotifications` resolve from the app's services
  - `UseFrontend(devServer: "http://localhost:5173")` opens the dev server when the app runs in the Development environment and the dev server accepts a connection within `HermesFrontendOptions.DevServerProbeTimeout` (500 ms by default). Otherwise it serves the built frontend from `wwwroot` (`StaticFilesPath`), with SPA fallback on by default, and when there is neither, the window shows a page saying what to start or build. See [Dev Server](SECURITY.md#dev-server-hermesweb) for what that means for a published app
  - Bridge handlers are registered on the built app with `app.Bridge.Handle` and `HandleAsync`, and run on the thread pool, so a slow handler never freezes the window. They take up to four arguments and an optional last `CancellationToken`, which is cancelled when the window closes
  - Results, arguments and event data can be any JSON-serializable type, such as records, arrays and dictionaries, written with web defaults (camelCase). Trimmed and native AOT apps add a `JsonSerializerContext` for their types to `app.Bridge.SerializerOptions`
  - A call with the wrong number of arguments is rejected with a message naming the method and both counts. A handler that throws rejects the call with its message and logs a warning
  - `app.Bridge.On` returns a subscription to dispose, and events are handled one at a time in arrival order without holding up calls from the page. `Send` can be called from any thread and does nothing once the app has shut down
  - The package ships MSBuild targets that put the frontend's build output in `wwwroot` next to the app. Every build and publish copies `frontend/dist` there when it exists; `dotnet publish` and Release builds run `npm ci` and `npm run build` first, each only when its inputs changed, and Debug builds never run them. `HermesFrontendRoot`, `HermesFrontendDist`, `HermesFrontendInstallCommand` and `HermesFrontendBuildCommand` change the folders and commands, and `HermesFrontendBuild` set to `false` or `true` skips or forces the commands
  - A failing frontend command fails the build with `HERMESWEB001`, which names the command, carries its output and says how to skip it. The commands run once per project, not once per configuration, framework or runtime
  - Smoke mode (`HERMES_SMOKE_TEST=1`) runs the same contract as in Blazor apps: first render is the page's ready signal, the checks and gates registered in `app.Services` run, and uncaught errors and unhandled rejections in the page fail the run. `@mythetech/hermes-bridge` sends both when its module loads, so import it from the app's entry module. Errors the page marks handled with `preventDefault` are left out, and outside smoke mode page errors are logged
  - `bridge.invokeWithOptions(method, { timeout }, ...args)` sets a call's timeout, and `bridge.invoke` sends every argument it is given
  - The vanilla TypeScript, React and Svelte samples pick their frontend from the environment, and CI boots each one in smoke mode on Windows, macOS and Linux
- **Global hotkeys** (in the packages since 1.4.6, recorded here): `GlobalHotkeys.RegisterAsync(id, accelerator)` registers a system-wide shortcut such as `"Ctrl+Shift+K"`, and `GlobalHotkeys.Activated` reports its id when it is pressed, including in apps with no window. `UnregisterAsync` releases it, and Blazor apps inject `IGlobalHotkeys`
  - Accelerators use the menu syntax, where Ctrl means Command on macOS and Meta means Control there. One key and at least one modifier; an invalid or reserved accelerator throws `ArgumentException`
  - The returned `HermesHotkeyResult` reports a conflict with another app, the limit of `GlobalHotkeys.MaxRegistrations` (128), a refusal or an unsupported desktop, with a `Reason`. Both calls take a `CancellationToken`. Await them rather than blocking on them, since they can need the message loop
  - macOS: Carbon `RegisterEventHotKey`. A shortcut another app holds, such as Spotlight's Cmd+Space, comes back as a conflict
  - Windows: `RegisterHotKey`, on a message-only window with a thread of its own
  - Linux: X11 grabs the keys on the root window. Wayland binds them through the desktop's GlobalShortcuts portal (GNOME 48 or later, recent KDE), which asks the user to approve them and needs `HermesApplication.AppId`
- `HermesApplication.AppId` (in the packages since 1.4.6) sets the app's reverse-DNS id, such as `com.mythetech.Horizon`, which Linux desktop portals use to identify the app. Notifications use it as their default app id
- **Drag and drop** (in the packages since 1.4.6, recorded here): windows opt in with `HermesWindowOptions.DragDrop` or `SetDragDrop(true)`
  - Data dropped from another app raises `HermesWindow.Dropped` with real file paths, and the page gets a `hermesdrop` event carrying a drop ID that `TryGetDrop` resolves. Blazor apps use `@onhermesdrop`, whose `HermesDropEventArgs` carry the data, and inject `IDragDrop`
  - Paths never reach the page: it sees names, sizes and types, and only the app can resolve a drop ID. File inputs keep the browser's own drop handling, text dropped on a text field is inserted as usual, and drags within the page are left alone
  - `StartDragAsync` drags a `HermesDataPackage` out of the window to other apps, offering Copy, and returns whether a target accepted it. Call it from a `dragstart` the page cancels
  - `HermesDataPackage` gains `Url`, carried on the clipboard and in drags on every platform
  - Windows: drops carry files, text, HTML and URLs. Images offered only as PNG and custom types are not available in drops there
- `Mythetech.Hermes.Hosting`: the generic host and smoke mode plumbing shared by Hermes apps. `Hermes.Blazor` and `Hermes.Web` depend on it
- `Mythetech.Hermes.Testing` is published to NuGet for the first time: recording and mock backends and assertions for testing Hermes apps without a native window

### Changed

- Breaking: the smoke mode types moved from `Hermes.Blazor.Diagnostics` to `Hermes.Diagnostics` in `Mythetech.Hermes.Hosting`: `IHermesSmokeCheck`, `IHermesSmokeCheckSource`, `IHermesSmokeSession`, `AddHermesSmokeCheck`, `AddHermesSmokeCheckSource` and `AddHermesSmokeGate`. Replace `using Hermes.Blazor.Diagnostics;` with `using Hermes.Diagnostics;`
- Breaking (`Hermes.Web` preview): `HermesWebAppBuilder.Create()`, `UseStaticFiles()`, `UseSpaFallback()`, `UseDevServer()` and `UseInteropBridge` are gone, and `HermesWebApp` is `IAsyncDisposable` instead of `IDisposable`. Build with `HermesWebAppBuilder.CreateDefault(args)`, call `UseFrontend(devServer: ...)` in place of the `#if DEBUG` switch between the dev server and static files, register handlers on `app.Bridge` after `Build()`, and call `app.DisposeAsync()` after `Run()`
- Breaking (`@mythetech/hermes-bridge` preview): `invoke(method, { timeout }, ...args)` sends the object as an argument now. Call `invokeWithOptions(method, { timeout }, ...args)` instead
- Hermes apps read their environment from `--environment` on the command line, then `DOTNET_ENVIRONMENT`. They always ran as Production before, so a Blazor app started with `DOTNET_ENVIRONMENT` set, as launch profiles usually do, now loads `appsettings.Development.json` and reports `IsDevelopment()`
- `ConfigureWindow` calls add up in order in `HermesBlazorAppBuilder` and `HermesWebAppBuilder`, so a later call overrides only the options it sets. Each call used to replace the one before it, so a second call dropped the first
- `UseProductionDefaults()` turns off dev tools and the context menu after all window configuration, wherever it is called. A `ConfigureWindow` after it used to turn both back on
- The rich clipboard API added in 1.4.6 (`HermesDataPackage`, `Clipboard.Read`, `Write`, `GetFormats`, `HasCustom`, `Clear` and `Changed`) is no longer a preview
- The npm packages moved to the `@mythetech` scope: `@mythetech/hermes-bridge`, `@mythetech/hermes-react` and `@mythetech/hermes-svelte`. Nothing was published under `@hermes`
- CI builds the npm packages and the web samples on every PR, fails when a build writes into the sources, and dry-runs the npm publish. The npm packages publish through npm trusted publishing after the NuGet packages, with provenance, and the "Publish npm Packages" workflow reruns that step on its own

### Fixed

- `Hermes.Web`: static files whose names need URL escaping, such as a space or a non-ASCII character, are served. They used to answer 404
- `Hermes.Web`: a request can no longer reach a sibling directory whose name starts with the static root's name, such as `dist-private` next to `dist`
- Linux: a custom scheme or request handler that returns a null stream answers 404, as on macOS and Windows. It used to answer an empty 200, and so did a handler that threw. An empty stream is an empty 200 on macOS and Linux, and a handler that throws is logged
- Windows: in smoke mode, a custom scheme or request handler that returns a stream that cannot seek gets its response. Logging the request read the stream's length, which threw and left the request unanswered
- `@mythetech/hermes-react`: `useInvoke` sets `error` when its call on mount fails; it used to leave it null. `useInvoke(method, { immediate: false })` skips that call, for methods that take arguments
- `Mythetech.Hermes.Testing`: `WindowBackendRecording` records calls from several threads at once without losing them or leaving null entries

## [1.4.8] - 2026-11-22

### Changed

- Windows: a handler registered for `http` or `https` only sees requests for `localhost` on the default port. It used to see every `http` request the WebView made, so an iframe on a loopback server got a 404 for its own page
- Windows: responses the app serves, `MapRequestHandler` routes included, carry `Access-Control-Allow-Origin` with the app's own origin (`http://localhost`) instead of `*`, so a page from another origin cannot read them
- Linux and Windows: a second instance built on 1.4.8 cannot forward its arguments to a running first instance built on an earlier version, because the pipe names differ. `NotifyFirstInstance` returns false after its 5 second timeout; the lock itself still holds

### Fixed

- Only the top frame of a window can reach the host. A cross-origin iframe could post messages into Blazor and zoom or drag the window; it can no longer send web messages, start a window drag or report a drop. See [Frames](SECURITY.md#frames)
  - macOS: script messages from every frame but the main frame are ignored
  - Linux: the bridge is injected into the top frame only and prefixes each message with a random token created per window. Messages without it are dropped
  - Windows: a message whose sender does not have the top-level document's origin is dropped, and the bridge script runs in the top frame only
- macOS: `Invoke` and `BeginInvoke` from another thread could use the native window while it was being released on the UI thread
- macOS and Linux: an `Invoke` from another thread after the message loop had ended waited forever. It now throws `ObjectDisposedException` once the window is disposed
- Work that keeps queueing more work, such as a `Task.Yield` loop, no longer keeps the window from painting or handling input until it ends
- Linux: `Load` and `LoadHtml` called before the window exists, and the `ShowWithLoadingState` page, are shown. The window used to stay blank
- Linux and Windows: two users running the same single-instance app no longer collide on the pipe that forwards arguments, and another user cannot connect to it
- Windows: a later instance's arguments are no longer dropped while the first instance's thread pool is busy

## [1.4.7] - 2026-11-12

### Changed

- The packages carry the new Hermes icon on NuGet

### Fixed

- macOS: a drag region (`data-hermes-drag` or the `hermes-title-bar` class) drags the window wherever it sits, as on Windows and Linux. Only the top 38 points of the window used to drag
- Saved window state is no longer lost or corrupted when two copies of an app save it at the same moment. Every save now writes its own temp file before the atomic rename; they used to share one
- Windows: saving window state retries for a moment while another process holds the file, instead of logging the save as failed

## [1.4.6] - 2026-11-10

### Added

- **Rich clipboard API (preview, documented with 1.5)**: `HermesDataPackage` in `Hermes.Contracts.DataTransfer` carries text, HTML, PNG, file paths and custom MIME formats; `Clipboard.Read`, `Write`, `GetFormats`, `HasCustom`, `Clear` and the `Changed` event use it, and `IClipboard` gains matching members with text-only default implementations
- macOS: the clipboard reads and writes HTML (rich text that Cocoa apps copy as RTF reads back as HTML), images (as PNG, with TIFF added for older apps), file paths and custom MIME formats through `NSPasteboard`, and raises `Clipboard.Changed` by polling the pasteboard's change count every 500 ms while subscribed. `pbcopy` and `pbpaste` are no longer used, and clipboard calls now run on the main thread like native dialogs, so calling one from a background thread while the UI thread waits on that thread will hang
- Linux: the clipboard reads and writes HTML (including the UTF-16 HTML some apps offer), images (as PNG), file paths (`text/uri-list` and GNOME's copied-files format) and custom MIME formats through GTK, and raises `Clipboard.Changed` from GTK's owner-change signal. `xclip` is no longer needed
- Windows: the clipboard reads and writes HTML (CF_HTML), images (the registered PNG format, with a DIB added for older apps, and bitmap-only screenshots read back as PNG), file paths (CF_HDROP) and custom MIME formats, and raises `Clipboard.Changed` from a clipboard listener on its own background thread, so monitoring works in tray-only apps. Opening the clipboard retries for about 100 ms when another app holds it, then throws `IOException`

### Changed

- Every package targets `net10.0` and `net11.0`, so apps on .NET 10 (LTS) can use Hermes again. `Hermes.Blazor` references the `Microsoft.AspNetCore.Components.WebView` build from each framework's .NET major, `10.0.12` and `11.0.0`
  - On .NET 10, a component or service that calls JavaScript while its page disposes after the window has closed holds up `DisposeAsync()` until `HostOptions.ShutdownTimeout` (5 seconds by default), which then logs an error and carries on. .NET 10's WebView never fails that call; .NET 11's fails it with `JSDisconnectedException`. Lower the timeout through `HostOptions` to shorten the wait
- .NET 11 GA: the SDK is `11.0.100`, and `Microsoft.AspNetCore.Components.WebView` and the WebAssembly packages are `11.0.0`. `Hermes.Blazor` no longer depends on a prerelease package, so `NU5104` is no longer suppressed
- Linux: the clipboard goes through GTK instead of `xclip`, which changes how existing `SetText` and `GetText` calls behave
  - Clipboard calls need a Hermes window to exist first. Before one, they throw `InvalidOperationException`; `xclip` worked without one
  - Clipboard calls run on the GTK thread like native dialogs, so calling one from a background thread hangs while the GTK thread waits on that thread, or once the app's loop has ended
  - On Wayland, `Clipboard.Changed` is raised only while the app has keyboard focus, because GTK delivers owner-change to the focused window. Contents the app writes do not outlive it, because GTK keeps clipboard contents past exit only on X11
  - On X11, GTK hands the app's clipboard contents to a running clipboard manager when the app exits; without one, they go away with the app. `xclip` used to keep a background process alive to serve them
- Windows: `SetText` used to silently do nothing, and `GetText` returned null, when another app held the clipboard. Both now retry for about 100 ms, then throw `IOException`

### Fixed

- macOS and Linux: single-instance mode let a second copy run when it was launched from a different Unix session, such as another terminal tab, or a terminal and the Dock. The lock was scoped to the session that launched the app and is now scoped to the user, across all of their sessions. Windows already scoped it to the user's login and is unchanged

## [1.4.5] - 2026-10-17

### Added

- `HermesBlazorAppBuilder.MapRequestHandler` serves a path under the app's own origin, and the paths below it, from app code, so the page can load content the app produces, such as images from disk, by URL instead of receiving it through Blazor as data URIs. It takes a delegate, or an `IHermesRequestHandler` resolved from the app's services, and works the same on Windows, macOS and Linux, and under hot reload through the dev server
  - The longest mapped path wins and matching ignores case. The root, `/_framework`, `/_content` and `/_hermes` cannot be mapped
  - A handler runs synchronously on the thread serving the WebView, which is the UI thread on macOS. A null stream answers 404, a null content type is inferred from the extension, and a handler that throws is logged and answered with 404

### Fixed

- macOS and Linux: the stream a custom scheme handler returns is disposed once it has been read. A handler that returned a `FileStream` kept the file open until the stream was finalized

### Changed

- `IntegrationTestApp` maps `/hermes-test`, and its page loads an image from it, so CI checks request handlers on Windows, macOS and Linux

## [1.4.4] - 2026-10-12

### Fixed

- `HermesBlazorApp.DisposeAsync()` no longer hangs after `Run()` when a page service or component finishes disposing on another thread. An app that ends `Main` with `app.Run(); app.DisposeAsync().AsTask().GetAwaiter().GetResult();` stayed alive with no window. MudBlazor apps did, because its popover service awaits thread-pool work as it disposes. On macOS this appeared with 1.4.2, when `Run()` started returning; before that the process ended before it reached the dispose
  - Work posted to the Hermes synchronization context after the message loop has ended now runs on the thread pool. It used to be queued for a UI thread that would never run it
  - `DisposeAsync()` stays on the calling thread until the window is destroyed. Resuming on the thread pool destroyed the native window there, which on macOS waits for the main thread
- A page that never finishes disposing no longer blocks exit. `DisposeAsync()` logs an error after the host's `ShutdownTimeout` (5 seconds by default) and carries on with the window and the services

### Changed

- `IntegrationTestApp` has a page service that finishes disposing on another thread, and `HERMES_TEARDOWN: PASSED` requires it, so CI catches this on Windows, macOS and Linux

## [1.4.3] - 2026-10-12

### Added

- `HermesTitleBar` publishes its height as the CSS variable `--hermes-titlebar-height` on `:root`. The bar is fixed and drawn above page content, dialogs included, so layout that has to start below it can read the height instead of repeating the number. The variable is only defined while the bar is rendered, so `var(--hermes-titlebar-height, 0px)` is 0 in a window without one

### Fixed

- macOS: a key press the page leaves unhandled no longer beeps. WKWebView hands such a key back to AppKit, which beeped when it ran off the end of the responder chain: Escape with nothing to cancel, a shortcut nothing is mapped to, a letter typed with no field focused, and any key a handler acted on without calling `preventDefault`. Native alerts and file dialogs beep as before

### Changed

- `IntegrationTestApp` and `BlazorHelloWorld` size their layout from `--hermes-titlebar-height` instead of repeating the bar's height

## [1.4.2] - 2026-10-11

### Fixed

- macOS: closing the window, or quitting with Cmd+Q, the Dock or a quit Apple event, no longer ends the process from inside the run loop. AppKit's `terminate:` called `exit(0)` there, so `Run()` and `WaitForClose()` never returned: hosted services were not stopped, `DisposeAsync` and any code after `Run()` did not run, and the exit code was always 0. The window that `WaitForClose()` is running for now ends the loop when it closes, and a quit request closes that window, so shutdown runs the same way as on Windows and Linux and `Environment.ExitCode` is honored. As before, a quit request does not raise `Closing` or ask `CloseRequestedHandler`
- macOS: accessory mode (tray) apps end when their window is closed with `Close()`. Nothing stopped the run loop before, so the process kept running with no window
- macOS: a closed window is no longer released while the managed side still owns it. Using or disposing a window after it had closed could touch freed memory
- Linux: closing a window from the title bar now ends `WaitForClose()`. Only `Close()` ended the loop, so the process kept running with no window
- Linux: calls on a closed window or its menu bar no longer touch freed GTK widgets, and the WebView's script message handler is released with the window
- Linux: `Close()` no longer schedules `gtk_main_quit` as an idle callback, where its missing return value decided whether it ran again

### Changed

- The message loop ends when the window passed to `WaitForClose()` closes, on every platform. On macOS an app with several windows used to keep running until the last one closed; on Linux `Close()` on any window ended the loop
- Linux: the native library no longer prints every navigation, custom scheme registration and custom scheme request to stdout
- `IntegrationTestApp` prints `HERMES_TEARDOWN: PASSED` after `Run()` returns and the app is disposed, and CI requires it on Windows, macOS and Linux

## [1.4.1] - 2026-09-27

### Added

- **Window theme** via `HermesWindowTheme` (`System`, `Light`, `Dark`) for the light or dark appearance of the native window chrome and the WebView. Set it before the window is shown with `HermesWindow.SetTheme` or `HermesWindowOptions.Theme`, or change it at runtime through `HermesWindow.Theme`, which is safe to set from any thread. macOS applies it to the window appearance, so the traffic lights stay visible on light app themes and the WebView's `prefers-color-scheme` follows. Windows applies it to the title bar and the WebView2 preferred color scheme. Linux ignores it for now
- **Smoke mode**: with `HERMES_SMOKE_TEST=1`, a Hermes Blazor app smoke tests itself and reports a verdict. Hermes records the `window-shown` and `first-render` milestones, captures unhandled Blazor exceptions, error logs, unhandled and unobserved task exceptions and attempts to open native dialogs, runs the app's registered checks, prints `HERMES_SMOKE_RESULT: PASSED` or `FAILED` with the reason, and exits with 0 or 1. Without the variable nothing is created or run
  - `AddHermesSmokeCheck<T>()` registers an `IHermesSmokeCheck`, resolved from the page's service scope after the first render; `AddHermesSmokeCheckSource<T>()` lets a layer such as an app framework supply checks through its own interface
  - `AddHermesSmokeGate(name)` makes the checks wait until the app calls `IHermesSmokeSession.CompleteGate(name)` or `FailGate`, for example after asynchronous initialization
  - `HERMES_SMOKE_TEST_TIMEOUT` (seconds, default 60), `HERMES_SMOKE_TEST_RESULT` (path for a JSON result file) and `HERMES_SMOKE_TEST_EXIT=0` (keep running after the verdict) tune a run; `HermesSmokeTest` in `Hermes.Contracts` exposes the parsed settings
  - `SmokeTestApp` sample showing checks and a gate, with `SMOKE_SAMPLE_FAULT` to inject each kind of failure

### Changed

- `HERMES_SMOKE_TEST=1` now ends the app after the verdict. Before, it printed `HERMES_READY` and kept running unless `HERMES_SMOKE_TEST_EXIT=1` was set; set `HERMES_SMOKE_TEST_EXIT=0` for the old behaviour. `HERMES_READY` is still printed
- `SmokeTestReporter` is obsolete; smoke mode reports the first render and the verdict itself, so remove calls to it
- In smoke mode, native dialogs are not shown (each attempt fails the run and returns the answer that commits to nothing) and notification permission prompts are suppressed, so neither can block an unattended run
- CI runs `SmokeTestApp` once per failure kind on Windows, macOS and Linux, and the NuGet publish workflow smoke tests it on all four runtimes before packing. Integration test runs no longer enable smoke mode

### Fixed

- Linux: closing a window destroyed the native GTK window twice, once on close and again on dispose. Most closes printed `Gtk-CRITICAL: gtk_widget_destroy: assertion 'GTK_IS_WIDGET (widget)' failed`; some crashed the process with a segmentation fault after the app had finished (seen on arm64)
- WebView content process crashes are logged through the Hermes logger on every platform, even when crash interception is off. On Windows only browser and renderer process failures are errors; GPU, utility and other WebView2 process failures, which WebView2 recovers from, are warnings

## [1.4.0] - 2026-09-18

### Added

- **Native notifications** on all platforms via `HermesApplication.Notifications` and the `INativeNotifications` DI contract in `Hermes.Blazor`. Title, body, icon, silent flag, and a `Clicked` event carrying an app-supplied `Tag` for navigation. macOS uses UNUserNotificationCenter (bundle required), Windows uses WinRT toasts through hand-rolled COM with no new packages, Linux uses `org.freedesktop.Notifications` over GDBus with no new native dependencies. Unsupported hosts are a logged no-op, never an exception
- `HermesApplication.ConfigureNotifications` for the app id, display name and icon used by the platform notification center
- `NotificationsDemo` sample with a macOS bundling script for manual verification

## [1.3.1] - 2026-09-11

### Fixed

- `Hermes.Blazor` now depends on `Microsoft.AspNetCore.Components.WebView` `11.0.0-rc.1.26425.128`. Its `FrameworkReference` to `Microsoft.AspNetCore.App` puts consuming apps on the .NET 11 shared framework, so the `Components.Web` runtime was already the RC1 build while the 10.0.12 WebView package embedded the 10.x `blazor.webview.js`. Any new JavaScript interop entry point failed at first render; `Virtualize` crashed every app that rendered one with `Blazor._internal.Virtualize.setAnchorMode is not a function`. The 1.3.0 changelog entry described this alignment, but the published package still shipped the 10.0.12 dependency
- `NU5104` is suppressed for `Hermes.Blazor` until the 11.0.0 GA package replaces the RC build

## [1.3.0] - 2026-09-09

### Changed

- Retargeted all projects to `net11.0` on the .NET 11 RC1 SDK, pinned via `global.json`
- CI resolves the SDK from `global.json` instead of a hardcoded `dotnet-version`
- `Microsoft.AspNetCore.Components.WebView` and the WebAssembly packages moved to `11.0.0-rc.1.26425.128`
- Removed the explicit `Microsoft.SourceLink.GitHub` references; the .NET SDK supplies SourceLink implicitly, and the floating `8.*` range pulled in a `Microsoft.Build.Tasks.Git` version with a published advisory (NU1902)

### Fixed

- `SingleInstanceGuard.Dispose()` no longer throws when the mutex is released from a thread that does not own it. .NET 11 raises `InvalidOperationException` where earlier runtimes raised `ApplicationException`, and only the latter was handled

## [1.0.0] - 2026-04-28

### Added
- Cross-platform native desktop framework for .NET 10
- **Window management** with native window creation, sizing, positioning, and state persistence
- **WebView integration** across WebView2 (Windows), WebKit (macOS), and WebKitGTK (Linux)
- **Blazor integration** via `Hermes.Blazor` package with full component support and dependency injection
- **SPA framework support** via `Hermes.Web` (preview) with React, Svelte, and vanilla JS integration
- **Blazor hot reload** with zero-config dev server for `dotnet watch`, CSS hot reload via SSE, and automatic environment detection
- **Native menus** including menu bars, context menus, app menus, and dock menus (macOS)
- **Keyboard accelerators** with cross-platform key translation (Cmd/Ctrl, Alt/Option, Meta/Win)
- **Native dialogs** for open file, save file, and message dialogs on all platforms
- **System tray / status icon** support on all platforms with context menus and click handling
- **Custom URL scheme handlers** for intercepting WebView navigation
- **Custom titlebar support** with chromeless window mode and Blazor titlebar component
- **Window state persistence** that remembers size, position, and maximized state across sessions
- **JavaScript interop bridge** for bidirectional communication between native and web layers
- **Clipboard API** with both static and DI-based access patterns
- **Key-value store** for persistent JSON-backed application storage
- **Single instance** enforcement with argument forwarding to existing instance
- **Autostart** registration on Windows (Registry), macOS (LaunchAgent), and Linux (XDG Desktop Entry)
- **External opener** for launching URLs, files, and folders in the OS default handler
- **Crash reporting hooks** with exception context, platform info, and session tracking
- **Session management** with unique session IDs and metadata
- **Window close cancellation** with async confirmation support
- **AOT compilation** support from day one
- **Native Linux library** (C/GTK) for menus, dialogs, and window management
- **Native macOS library** (Objective-C) for menus, dialogs, dock menus, and window management
- **Integration testing infrastructure** with `Hermes.Testing` package providing mock backends, recording, and assertions
- CI/CD with multi-platform builds, smoke tests, and NuGet publishing

### Fixed
- Window state saved at 1x1 pixel no longer used on restore, falls back to defaults
- GC handle crash on macOS and Linux when windows are collected
- Copy/paste support on macOS
- Blazor static asset content type handling and cache-busted asset resolution
- Windows DPI awareness and titlebar drag behavior
- Linux WebKitGTK 4.1 migration for broader distro support
