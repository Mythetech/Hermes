# Hermes Roadmap

This document tracks planned features and improvements for the Hermes framework.

---

## High Priority

### Native Notifications

**Status:** Shipped (core)
**Platforms:** All

Desktop notifications that integrate with each platform's notification center.

| Platform | API                                                     |
| -------- | ------------------------------------------------------- |
| macOS    | UNUserNotificationCenter (requires an app bundle)       |
| Windows  | WinRT ToastNotificationManager via COM (Windows 10+)    |
| Linux    | org.freedesktop.Notifications over D-Bus (GIO)          |

**Features needed:**

- [x] Show simple notification (title + body)
- [x] Notification with icon
- [x] Notification click handling (with app-supplied tag)
- [ ] Action buttons
- [ ] Notification categories/channels
- [ ] Click delivery after the process has exited

---

## Low Priority

### macOS-Specific

- [ ] **Touch Bar support** - For MacBook Pro
- [ ] **Handoff/Continuity** - Apple ecosystem integration
- [ ] **Native full screen mode** - macOS full screen with separate space

### Windows-Specific

- [ ] **Jump Lists** - Taskbar right-click recent items
- [ ] **Taskbar progress** - Progress indicator in taskbar icon
- [ ] **Window frame customization** - Custom title bar drawing

### Linux-Specific

- [ ] **Wayland support** - Currently X11-focused via GTK
- [ ] **XDG Desktop Entry** - Proper .desktop file integration
- [ ] **D-Bus integration** - For system services

---

## Completed

- [x] Window management (all platforms)
- [x] Chromeless windows / custom titlebar (all platforms, recommended for polished cross-platform UX)
- [x] WebView integration (all platforms)
- [x] Native menus with accelerators
- [x] Context menus
- [x] File/folder dialogs
- [x] Message dialogs
- [x] Custom URL schemes
- [x] JavaScript bridge (window.external)
- [x] Windows accelerator enforcement
- [x] Cross-platform error logging
- [x] OS information (platform, version, architecture, locale)
- [x] Window state persistence (position, size, maximized state)
- [x] Crash reporting callback
- [x] System tray / status bar support (all platforms)
- [x] Key-value store (persistent, type-safe, JSON-backed)
- [x] Blazor hot reload via internal dev server (`dotnet watch` auto-detected, CSS hot reload via SSE)
- [x] Single instance support (all platforms)
- [x] Opener / external app launcher (all platforms)
- [x] Autostart / launch at login (all platforms)
- [x] macOS dock menu customization
- [x] Window transparency (all platforms)
- [x] Rich clipboard: text, HTML, images, file paths, URLs and custom formats, with change monitoring (all platforms)
- [x] Global hotkeys (all platforms; X11 grabs or the GlobalShortcuts portal on Wayland)
- [x] Drag and drop into and out of windows, with files and custom data types (all platforms)
- [x] Hermes.Web: JavaScript and TypeScript frontends on the generic host, with React and Svelte packages on npm
- [x] Every package targets each .NET version in the LTS support window (`net10.0` and `net11.0`)

---

## Contributing

When implementing a feature from this roadmap:

1. Create a new interface in `src/Hermes/Abstractions/` (e.g., `ITrayBackend.cs`)
2. Implement platform backends in `src/Hermes/Platforms/{Windows,Linux,macOS}/`
3. For macOS, add native code in `src/Hermes.Native.macOS/` if needed
4. Add tests in `tests/Hermes.Tests/`
5. Update `PLATFORM-DIFFERENCES.md` with any platform-specific behavior
6. Move the item to "Completed" in this file
