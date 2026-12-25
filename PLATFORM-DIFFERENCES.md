# Platform Differences

This document describes behavioral differences across macOS, Windows, and Linux when using the Hermes framework. Understanding these differences helps you write cross-platform code that behaves predictably.

---

## App Menu

The "app menu" is the menu associated with your application's name.

| Platform | Behavior |
|----------|----------|
| **macOS** | Native system menu (first menu in menu bar). Automatically includes system items like About, Services, Hide, and Quit. Items you add appear alongside these. |
| **Windows** | Regular top-level menu styled as an app menu. Created with the application name as the label. No system integration. |
| **Linux** | Same as Windows (GTK menu bar item). |

### macOS-Specific Notes

On macOS, the app menu is owned by the system and includes:
- **About [AppName]** - Shows app info (system-provided)
- **Preferences...** - Standard Cmd+, shortcut
- **Services** - macOS Services submenu
- **Hide [AppName]** - Cmd+H
- **Hide Others** - Cmd+Option+H
- **Quit [AppName]** - Cmd+Q

When you call `AddAppMenuItem()`, your items are inserted relative to these system items. Use the `position` parameter to control placement:
- `"top"` - After the About item
- `"after-about"` - Same as top
- `"before-quit"` - Before the Quit item (most common)

```csharp
// Add a Preferences item before Quit
menuBackend.AddAppMenuItem("preferences", "Preferences...", "Cmd+,", "before-quit");
```

### Windows/Linux Notes

On Windows and Linux, the "app menu" is just a regular menu with the app name. You have full control over its contents. System items like Quit must be added manually.

---

## Keyboard Shortcuts (Accelerators)

| Modifier | macOS | Windows | Linux |
|----------|-------|---------|-------|
| Primary | Cmd (Command) | Ctrl | Ctrl |
| Secondary | Ctrl | Alt | Alt |
| Option | Option | - | - |

### Cross-Platform Accelerator Strings

Use platform-agnostic strings in your code. The framework translates them appropriately:

| You Write | macOS Shows | Windows/Linux Shows |
|-----------|-------------|---------------------|
| `"Cmd+S"` | Cmd+S | Ctrl+S |
| `"Ctrl+S"` | Ctrl+S | Ctrl+S |
| `"Alt+F4"` | Option+F4 | Alt+F4 |
| `"Shift+Cmd+N"` | Shift+Cmd+N | Ctrl+Shift+N |

**Best Practice:** Use `"Cmd+..."` for primary shortcuts. They'll appear as Cmd on macOS and Ctrl on Windows/Linux.

### Accelerator Enforcement

| Platform | Behavior |
|----------|----------|
| **macOS** | Accelerators are enforced by the OS. Pressing the shortcut triggers the menu item automatically. |
| **Windows** | Hermes keeps an accelerator table for the menu bar. While the page has the keyboard, a key goes to the native menu bar when an enabled item has it as its shortcut and it uses Ctrl or Alt or is a function key. The page keeps Ctrl+A, C, V, X, Y and Z, Ctrl+Shift+V and Z, Ctrl with Backspace, Delete, Insert, Home, End or an arrow, and everything typed with AltGr (right Alt). Ctrl+Alt with the left Alt key still runs a menu item. With a custom title bar the page gets every key, so bind shortcuts there. |
| **Linux** | An enabled item takes its key from the page, even an editing one such as Ctrl+C, and the page receives the key of a disabled item. This also holds with a custom title bar, where the native menu bar is hidden. Shortcuts with the arrow keys or the Win key do not run. |

### Unhandled Key Presses (macOS)

AppKit beeps when a key press reaches the end of the responder chain, and WKWebView sends it every key the page did not call `preventDefault` on, whether or not a handler acted on it. Hermes windows swallow that beep, so Escape with nothing to cancel, or a shortcut nothing is mapped to, is silent. Native alerts and file dialogs still beep.

---

## CheckMenuItem (Toggleable Items)

| Platform | Dynamic Conversion |
|----------|-------------------|
| **macOS** | Full support. Any item can be toggled. |
| **Windows** | Full support. Uses MF_CHECKED flag. |
| **Linux** | Limited. GTK requires items to be created as CheckMenuItem. Calling `SetItemChecked` on a regular MenuItem may not work. |

**Workaround for Linux:** If you need a checkable item, consider creating it as a CheckMenuItem from the start, or removing and re-adding it as a CheckMenuItem when checked state is first needed.

---

## WebView Message Serialization

Messages sent between C# and JavaScript use JSON serialization on all platforms for consistency:

| Platform | Serialization Method |
|----------|---------------------|
| **macOS** | NSJSONSerialization |
| **Windows** | System.Text.Json with PostWebMessageAsJson |
| **Linux** | System.Text.Json in evaluated JavaScript |

**JavaScript Side:** All platforms receive messages as the deserialized value, not a raw string. Special characters are properly escaped.

```javascript
window.external.receiveMessage(function(message) {
    // message is already the deserialized value
    console.log(message); // Works correctly with special chars: "Hello \"World\""
});
```

---

## File Dialogs

| Feature | macOS | Windows | Linux |
|---------|-------|---------|-------|
| Open File | NSOpenPanel | IFileOpenDialog (COM) | GtkFileChooserDialog |
| Save File | NSSavePanel | IFileSaveDialog (COM) | GtkFileChooserDialog |
| Open Folder | NSOpenPanel with folder flag | IFileOpenDialog with folder flag | GtkFileChooserDialog |
| Multiple Selection | Supported | Supported | Supported |
| File Filters | UTType (modern) | Extension patterns | Extension patterns |

### File Filter Format

```csharp
// Cross-platform filter format
var filters = new[] {
    new DialogFilter("Text Files", ["txt", "md"]),
    new DialogFilter("All Files", ["*.*"])
};
```

- `txt`, `.txt` and `*.txt` mean the same in an Open dialog on every platform, and `*` and `*.*` mean every file.
- The macOS dialogs have no list of filters to pick from, so all of them apply together. An Open dialog with an "All Files" filter shows every file. macOS goes by the last extension and has no wildcards, so `tar.gz` shows every `.gz` file, and `xls*` every file.
- A Save dialog on macOS reads only `txt` and `.txt`. It ignores `*.txt` and `*.*`, and with nothing else in the filters it accepts a name with any extension. Use `*.*` there, not a lone `*`.

---

## Window Behavior

| Feature | macOS | Windows | Linux |
|---------|-------|---------|-------|
| Coordinate Origin | Bottom-left | Top-left | Top-left |
| Maximize | Zoom (may not fill screen) | True maximize | True maximize |
| Full Screen | Native full screen mode | Borderless maximized | Borderless maximized |
| TopMost | NSFloatingWindowLevel | WS_EX_TOPMOST | KeepAbove |

### Coordinate System

macOS uses a bottom-left origin for window coordinates, while Windows and Linux use top-left. The framework automatically converts coordinates so that:
- `Position.Y = 0` means top of screen on all platforms
- Positive Y moves down on all platforms

You don't need to handle coordinate conversion manually.

---

## Threading

All platforms require UI operations on the main/UI thread:

| Platform | Main Thread Detection | Invoke Method |
|----------|----------------------|---------------|
| **macOS** | pthread_mach_thread_np | dispatch_sync/async |
| **Windows** | Environment.CurrentManagedThreadId | PostMessage + WM_USER |
| **Linux** | Environment.CurrentManagedThreadId | GLib.Idle.Add |

Use `CheckAccess()` to verify you're on the UI thread, and `Invoke()` or `BeginInvoke()` to marshal calls:

```csharp
if (!window.CheckAccess())
{
    window.Invoke(() => UpdateUI());
}
else
{
    UpdateUI();
}
```

---

## Key-Value Store File Locations

The key-value store persists data as JSON files in the platform's standard user data directory. Each named store is a separate file (`{name}.json`).

| Platform | Directory |
|----------|-----------|
| **macOS** | `~/Library/Application Support/Hermes/KvStore/` |
| **Windows** | `%LOCALAPPDATA%\Hermes\KvStore\` |
| **Linux** | `$XDG_DATA_HOME/Hermes/KvStore/` (defaults to `~/.local/share/Hermes/KvStore/`) |

These paths are resolved by `AppDataDirectories.GetUserDataPath("KvStore")`. The default store is written to `default.json`.

---

## Clipboard

| Feature | macOS | Windows | Linux |
|---------|-------|---------|-------|
| API | `NSPasteboard` | Win32 Clipboard API (`CF_HTML`, PNG with `CF_DIB`, `CF_HDROP`) | GTK clipboard |
| External dependency | None (ships with macOS) | None (built-in) | None (uses the GTK that Hermes already needs) |

### Notes

- macOS and Linux run clipboard calls on the UI thread, so a call from a background thread hangs while the UI thread waits on that thread.
- On Linux, clipboard calls need a Hermes window to exist first, since the window initializes GTK; before one, they throw `InvalidOperationException`.
- On Wayland, `Clipboard.Changed` is raised only while the app has keyboard focus, and contents the app writes do not outlive it. On X11, GTK hands them to a running clipboard manager when the app exits.
- Windows runs clipboard calls on the calling thread, so a background-thread call does not hang. A call that finds another app holding the clipboard retries for about 100 ms, then throws `IOException`.
- On Windows, `Clipboard.Changed` comes from a listener on its own background thread, so monitoring works in tray-only apps without a Hermes window.
- On Windows, a custom MIME type is a registered clipboard format name, so it only matches apps that register the same string. macOS maps it through UTType, and Linux uses it as the target name.

---

## Autostart (Launch at Login)

Registers the application to launch automatically at system startup/login.

| Platform    | Mechanism         | Location                                               |
|-------------|-------------------|--------------------------------------------------------|
| **macOS**   | LaunchAgent plist | `~/Library/LaunchAgents/{appId}.plist`                 |
| **Windows** | Registry          | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`   |
| **Linux**   | XDG Desktop Entry | `~/.config/autostart/{appId}.desktop`                  |

### macOS Notes

Uses a LaunchAgent plist with `RunAtLoad = true`. The plist is a plain XML file written to the user's LaunchAgents directory. No native code or entitlements required. A future enhancement could use `SMAppService` (macOS 13+) for signed `.app` bundles, which provides tighter integration with System Settings > Login Items.

### Windows Notes

Writes a string value to the `Run` registry key under `HKEY_CURRENT_USER`. The value name is the app ID, and the value data is the quoted executable path with any launch arguments appended. No elevation required.

### Linux Notes

Writes an XDG-compliant `.desktop` file to `~/.config/autostart/`. Respects the `XDG_CONFIG_HOME` environment variable if set. The directory is created if it doesn't exist. Arguments containing spaces are individually quoted in the `Exec` line.

---

## Notifications

`HermesApplication.Notifications` posts native notifications and raises `Clicked` with the app-supplied tag.

| Feature | macOS | Windows | Linux |
|---------|-------|---------|-------|
| API | UNUserNotificationCenter | WinRT toasts via COM | `org.freedesktop.Notifications` (GDBus) |
| Requirement | Running from a `.app` with a bundle identifier | Windows 10+; AppUserModelID registered under HKCU | A notification daemon on the session bus |
| Permission prompt | Yes, first `ShowAsync` or explicit `RequestPermissionAsync` | No | No |
| Icon | Attachment (copied to a temp file) | `appLogoOverride` image | `image-path` hint, daemon dependent |
| Click while process alive | Yes | Yes | Yes, if the daemon supports actions |
| Click after process exit | No | No | No |

### macOS Notes

Unbundled processes (`dotnet run`, CI) report `IsSupported == false` with the reason "process is not running from an app bundle"; `ShowAsync` logs once and returns. The framework crashes on unbundled processes otherwise, so this guard is load-bearing. Notifications are presented even when the app is frontmost.

### Windows Notes

First use writes `HKCU\Software\Classes\AppUserModelId\<AppId>` with `DisplayName` and `IconUri`, which is what allows an unpackaged exe to toast. Set `AppId` and `DisplayName` via `HermesApplication.ConfigureNotifications` before first use; the default is the entry assembly name. Clicks are delivered through a message-only window on the UI thread. Background activation (clicks after exit) needs a COM server and is not implemented.

### Linux Notes

`IsSupported` is false when the session bus or the daemon cannot be reached (the `GetCapabilities` probe has a 2 second timeout). GNOME and KDE deliver clicks through the `default` action; minimal daemons with actions disabled never report clicks.

---

## Known Limitations

### macOS
- DevTools requires macOS 13.3+ for `inspectable` property
- Some WKPreferences are private API and may fail silently on older versions
- Notifications require an app bundle; unbundled processes cannot notify

### Windows
- WebView2 must be installed on the target machine
- First window creation has cold-start latency (use Prewarm to mitigate)
- Notification clicks are only delivered while the process is running

### Linux
- Requires GTK 3.x and WebKit2GTK 4.x runtime libraries
- Some desktop environments may not support all GTK features
- AppIndicator support varies by desktop environment
- Notification click delivery depends on the daemon supporting actions

---

## Testing Cross-Platform Code

When testing your application across platforms:

1. **Test accelerators** - Verify Cmd maps to Ctrl correctly
2. **Test checkbox items** - Especially on Linux
3. **Test file dialogs** - Filter syntax may vary
4. **Test window positioning** - Coordinate conversion should be transparent
5. **Test WebView messages** - Especially with special characters
