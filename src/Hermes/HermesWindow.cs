// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Hermes.Abstractions;
using Hermes.Contracts.DataTransfer;
using Hermes.DataTransfer;
using Hermes.Diagnostics;
using Hermes.Diagnostics.Smoke;
using Hermes.Menu;
using Hermes.Storage;

namespace Hermes;

/// <summary>
/// A cross-platform native window with an embedded WebView.
/// Use fluent methods to configure, then call WaitForClose() to show and run.
/// </summary>
public sealed class HermesWindow : IDisposable
{
    private readonly IHermesWindowBackend _backend;
    private readonly HermesWindowOptions _options = new();
    private NativeMenuBar? _nativeMenuBar;
    private IDialogBackend? _dialogBackend;
    private SmokeSession? _smokeSession;
    private string? _windowStateKey;
    private bool _initialized;
    private bool _disposed;
    private Func<Task<bool>>? _closeRequestedHandler;
    private bool _closeRequestBypassed;
    private bool _closeRequestPending;
    private Task? _closeRequest;
    private DropCoordinator? _dropCoordinator;
    private readonly Lock _dragLock = new();
    private TaskCompletionSource<Task<HermesDragResult>>? _dragStart;
    private bool _closedForDragDrop;

    // The OS runs one drag at a time for the whole process.
    private static int s_dragActive;

    private const int MinPersistableSize = 10;

    // Track last known normal (non-maximized) window state for persistence
    private int _lastNormalX;
    private int _lastNormalY;
    private int _lastNormalWidth;
    private int _lastNormalHeight;

    /// <summary>
    /// Pre-warm platform resources for faster first-window creation.
    /// Call this early in application startup (e.g., at the start of Main()).
    /// On Windows, this begins WebView2 environment creation on a background thread.
    /// </summary>
    public static void Prewarm() => Prewarm([]);

    /// <summary>
    /// Pre-warm platform resources for faster first-window creation, naming the custom schemes the app's windows will register.
    /// Call this early in application startup (e.g., at the start of Main()).
    /// </summary>
    /// <remarks>
    /// WebView2 fixes an environment's custom schemes when it creates it, so on Windows a window can register a scheme
    /// other than http and https only if it is named here. Other platforms ignore the names.
    /// </remarks>
    /// <param name="customSchemes">The custom schemes, such as <c>"media"</c>, that windows will pass to <see cref="RegisterCustomScheme"/>.</param>
    public static void Prewarm(params string[] customSchemes)
    {
        ArgumentNullException.ThrowIfNull(customSchemes);
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            Platforms.Windows.WebView2EnvironmentPool.Instance.BeginPrewarm(customSchemes);
        }
#endif
        // Linux and macOS: no pre-warming needed (GTK init is fast, macOS uses native WebKit)
    }

    /// <summary>
    /// Activate the main window of another process, bringing it to the foreground.
    /// Fails silently if the process has no visible window or no longer exists.
    /// On Linux/Wayland, this is a no-op.
    /// </summary>
    /// <param name="processId">The OS process ID of the target application.</param>
    public static void ActivateProcessWindow(int processId)
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            Platforms.Windows.WindowActivation.ActivateProcessWindow(processId);
            return;
        }
#endif
#if MACOS
        if (OperatingSystem.IsMacOS())
        {
            Platforms.macOS.MacNative.AppActivateProcessWindow(processId);
            return;
        }
#endif
#if LINUX
        if (OperatingSystem.IsLinux())
        {
            Platforms.Linux.LinuxNative.AppActivateProcessWindow(processId);
            return;
        }
#endif
    }

    /// <summary>
    /// Create a new Hermes window for the current platform.
    /// </summary>
    public HermesWindow()
    {
        HermesApplication.MarkWindowCreated();
        _backend = CreatePlatformBackend();
    }

    /// <summary>
    /// Create a Hermes window with a custom backend.
    /// Used by Hermes.Testing for mock/recording backends.
    /// </summary>
    internal HermesWindow(IHermesWindowBackend backend)
    {
        _backend = backend;
    }

    #region Fluent Configuration (before initialization)

    /// <summary>
    /// Set the window title.
    /// </summary>
    public HermesWindow SetTitle(string title)
    {
        ThrowIfInitialized();
        _options.Title = title;
        return this;
    }

    /// <summary>
    /// Set the initial window size.
    /// </summary>
    public HermesWindow SetSize(int width, int height)
    {
        ThrowIfInitialized();
        _options.Width = width;
        _options.Height = height;
        return this;
    }

    /// <summary>
    /// Set the initial window position.
    /// </summary>
    public HermesWindow SetPosition(int x, int y)
    {
        ThrowIfInitialized();
        _options.X = x;
        _options.Y = y;
        _options.CenterOnScreen = false;
        return this;
    }

    /// <summary>
    /// Center the window on screen when shown.
    /// </summary>
    public HermesWindow Center()
    {
        ThrowIfInitialized();
        _options.CenterOnScreen = true;
        return this;
    }

    /// <summary>
    /// Set whether the window is resizable.
    /// </summary>
    public HermesWindow SetResizable(bool resizable)
    {
        ThrowIfInitialized();
        _options.Resizable = resizable;
        return this;
    }

    /// <summary>
    /// Set whether the window is chromeless (no title bar or borders).
    /// </summary>
    public HermesWindow SetChromeless(bool chromeless)
    {
        ThrowIfInitialized();
        _options.Chromeless = chromeless;
        return this;
    }

    /// <summary>
    /// Set the window icon.
    /// </summary>
    public HermesWindow SetIcon(string iconPath)
    {
        ThrowIfInitialized();
        _options.IconPath = iconPath;
        return this;
    }

    /// <summary>
    /// Start the window maximized.
    /// </summary>
    public HermesWindow Maximize()
    {
        ThrowIfInitialized();
        _options.Maximized = true;
        _options.Minimized = false;
        return this;
    }

    /// <summary>
    /// Start the window minimized.
    /// </summary>
    public HermesWindow Minimize()
    {
        ThrowIfInitialized();
        _options.Minimized = true;
        _options.Maximized = false;
        return this;
    }

    /// <summary>
    /// Keep the window always on top.
    /// </summary>
    public HermesWindow SetTopMost(bool topMost)
    {
        ThrowIfInitialized();
        _options.TopMost = topMost;
        return this;
    }

    /// <summary>
    /// Set minimum window size constraints.
    /// </summary>
    public HermesWindow SetMinSize(int width, int height)
    {
        ThrowIfInitialized();
        _options.MinWidth = width;
        _options.MinHeight = height;
        return this;
    }

    /// <summary>
    /// Set maximum window size constraints.
    /// </summary>
    public HermesWindow SetMaxSize(int width, int height)
    {
        ThrowIfInitialized();
        _options.MaxWidth = width;
        _options.MaxHeight = height;
        return this;
    }

    /// <summary>
    /// Enable or disable developer tools.
    /// </summary>
    public HermesWindow SetDevToolsEnabled(bool enabled)
    {
        ThrowIfInitialized();
        _options.DevToolsEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Enable or disable the WebView context menu.
    /// </summary>
    public HermesWindow SetContextMenuEnabled(bool enabled)
    {
        ThrowIfInitialized();
        _options.ContextMenuEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Enable custom title bar mode.
    /// On macOS: Uses transparent title bar with native traffic light buttons.
    /// On Windows/Linux: Enables chromeless mode for fully custom window chrome.
    /// </summary>
    public HermesWindow SetCustomTitleBar(bool enabled)
    {
        ThrowIfInitialized();
        _options.CustomTitleBar = enabled;
        return this;
    }

    /// <summary>
    /// Enable transparent window background. The window and WebView backgrounds
    /// become transparent, allowing content behind the window to show through
    /// wherever the web content does not paint an opaque background.
    /// </summary>
    public HermesWindow SetTransparent(bool transparent)
    {
        ThrowIfInitialized();
        _options.Transparent = transparent;
        return this;
    }

    /// <summary>
    /// Set the initial light or dark appearance for the native window chrome and WebView.
    /// Use <see cref="Theme"/> to change it after the window is shown.
    /// </summary>
    public HermesWindow SetTheme(HermesWindowTheme theme)
    {
        ThrowIfInitialized();
        _options.Theme = theme;
        return this;
    }

    /// <summary>
    /// Enable window state persistence. Window position, size, and maximized state
    /// will be saved on close and restored on next launch.
    /// </summary>
    /// <param name="key">Optional key identifying this window. Defaults to the window title if not specified.</param>
    public HermesWindow RememberWindowState(string? key = null)
    {
        ThrowIfInitialized();
        // Use empty string as sentinel to indicate "use title as key"
        _options.WindowStateKey = key ?? string.Empty;
        return this;
    }

    /// <summary>
    /// Enable native drag and drop: drops from other apps raise <see cref="Dropped"/>, and <see cref="StartDragAsync"/> works.
    /// </summary>
    /// <param name="enabled">Whether drag and drop is enabled.</param>
    /// <param name="customTypes">Custom MIME types to read from drops; the drag data is only readable during the drop.</param>
    public HermesWindow SetDragDrop(bool enabled, IReadOnlyList<string>? customTypes = null)
    {
        ThrowIfInitialized();
        string[] copy = [.. customTypes ?? []];
        foreach (var type in copy)
            DataPackageValidator.ThrowIfInvalidCustomType(type, nameof(customTypes));

        _options.DragDrop = enabled;
        _options.DropCustomTypes = copy;
        return this;
    }

    #endregion

    #region Content

    /// <summary>
    /// Load a URL in the WebView.
    /// </summary>
    public HermesWindow Load(string url)
    {
        if (_initialized)
        {
            _backend.NavigateToUrl(url);
        }
        else
        {
            _options.StartUrl = url;
            _options.StartHtml = null;
        }
        return this;
    }

    /// <summary>
    /// Load HTML content directly in the WebView.
    /// </summary>
    public HermesWindow LoadHtml(string html)
    {
        if (_initialized)
        {
            _backend.NavigateToString(html);
        }
        else
        {
            _options.StartHtml = html;
            _options.StartUrl = null;
        }
        return this;
    }

    /// <summary>
    /// Register a custom URL scheme handler.
    /// </summary>
    /// <remarks>
    /// On macOS and Linux, register it before the window is shown. On Windows, an app that calls <see cref="Prewarm(string[])"/>
    /// must name there every scheme other than http and https that it registers.
    /// </remarks>
    public HermesWindow RegisterCustomScheme(string scheme, Func<string, (Stream? Content, string? ContentType)> handler)
    {
        _backend.RegisterCustomScheme(scheme, handler);
        return this;
    }

    #endregion

    #region Events

    /// <summary>
    /// Register a handler for when the window is closing.
    /// </summary>
    public HermesWindow OnClosing(Action handler)
    {
        _backend.Closing += handler;
        return this;
    }

    /// <summary>
    /// Register an async handler that is called before the window closes.
    /// Return true to allow close, false to cancel.
    /// Asked however the close was requested: the close button, <see cref="Close"/>, or on macOS a quit
    /// (Cmd+Q, the Dock, logout). It is not asked again while it is still deciding.
    /// Only one handler at a time; calling again replaces the previous one.
    /// Register from MainLayout or a root component with the same lifetime as the window.
    /// </summary>
    public HermesWindow OnCloseRequested(Func<Task<bool>> handler)
    {
        _closeRequestedHandler = handler;
        _closeRequestPending = false;
        _backend.CloseRequestedHandler = HandleCloseRequested;
        return this;
    }

    /// <summary>
    /// Register a handler for when the window is resized.
    /// </summary>
    public HermesWindow OnResized(Action<int, int> handler)
    {
        _backend.Resized += handler;
        return this;
    }

    /// <summary>
    /// Register a handler for when the window is moved.
    /// </summary>
    public HermesWindow OnMoved(Action<int, int> handler)
    {
        _backend.Moved += handler;
        return this;
    }

    /// <summary>
    /// Register a handler for when the window gains focus.
    /// </summary>
    public HermesWindow OnFocusIn(Action handler)
    {
        _backend.FocusIn += handler;
        return this;
    }

    /// <summary>
    /// Register a handler for when the window loses focus.
    /// </summary>
    public HermesWindow OnFocusOut(Action handler)
    {
        _backend.FocusOut += handler;
        return this;
    }

    /// <summary>
    /// Register a handler for messages from JavaScript.
    /// </summary>
    public HermesWindow OnWebMessage(Action<string> handler)
    {
        _backend.WebMessageReceived += handler;
        return this;
    }

    /// <summary>
    /// Register a handler for when the window is maximized.
    /// </summary>
    public HermesWindow OnMaximized(Action handler)
    {
        _backend.Maximized += handler;
        return this;
    }

    /// <summary>
    /// Register a handler for when the window is restored from maximized state.
    /// </summary>
    public HermesWindow OnRestored(Action handler)
    {
        _backend.Restored += handler;
        return this;
    }

    #endregion

    #region Menu and Dialogs

    /// <summary>
    /// Access the native menu bar for this window.
    /// Provides a fluent API for building menus with runtime modification support.
    /// </summary>
    public NativeMenuBar MenuBar
    {
        get
        {
            if (_nativeMenuBar is null)
            {
                var backend = CreatePlatformMenuBackend();
                _nativeMenuBar = new NativeMenuBar(backend);
            }
            return _nativeMenuBar;
        }
    }

    /// <summary>
    /// Access native dialogs (file open/save, message boxes).
    /// </summary>
    public IDialogBackend Dialogs
    {
        get
        {
            // In smoke mode a native dialog would block a headless run forever, so it fails the run instead.
            _dialogBackend ??= _smokeSession is not null
                ? new SmokeDialogBackend(_smokeSession)
                : CreatePlatformDialogBackend();
            return _dialogBackend;
        }
    }

    /// <summary>
    /// Create a new context menu for this window.
    /// Context menus can be shown at any screen position using Show(x, y).
    /// </summary>
    /// <returns>A new NativeContextMenu instance.</returns>
    public NativeContextMenu CreateContextMenu()
    {
        var backend = CreatePlatformContextMenuBackend();
        return new NativeContextMenu(backend);
    }

    #endregion

    #region Lifecycle

    private const string DefaultLoadingHtml = """
        <!DOCTYPE html>
        <html>
        <head>
            <style>
                body {
                    margin: 0;
                    display: flex;
                    justify-content: center;
                    align-items: center;
                    height: 100vh;
                    font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif;
                    background: #f5f5f5;
                    color: #333;
                }
                @media (prefers-color-scheme: dark) {
                    body { background: #1a1a1a; color: #e0e0e0; }
                }
                .loader {
                    width: 24px;
                    height: 24px;
                    border: 3px solid #ddd;
                    border-top-color: #3498db;
                    border-radius: 50%;
                    animation: spin 1s linear infinite;
                }
                @keyframes spin { to { transform: rotate(360deg); } }
            </style>
        </head>
        <body><div class="loader"></div></body>
        </html>
        """;

    private const string TransparentLoadingHtml = """
        <!DOCTYPE html>
        <html>
        <head>
            <style>
                body {
                    margin: 0;
                    display: flex;
                    justify-content: center;
                    align-items: center;
                    height: 100vh;
                    font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif;
                    background: transparent;
                    color: #333;
                }
                @media (prefers-color-scheme: dark) {
                    body { background: transparent; color: #e0e0e0; }
                }
                .loader {
                    width: 24px;
                    height: 24px;
                    border: 3px solid #ddd;
                    border-top-color: #3498db;
                    border-radius: 50%;
                    animation: spin 1s linear infinite;
                }
                @keyframes spin { to { transform: rotate(360deg); } }
            </style>
        </head>
        <body><div class="loader"></div></body>
        </html>
        """;

    /// <summary>
    /// Raised after the window is shown via <see cref="Show"/> or <see cref="ShowWithLoadingState"/>.
    /// Fires synchronously on the thread that called the show method.
    /// </summary>
    public event Action? Shown;

    /// <summary>
    /// Show the window immediately with loading content, then return.
    /// Use this for faster perceived startup when Blazor initialization can happen after the window is visible.
    /// </summary>
    /// <param name="loadingHtml">Optional custom HTML to display while loading. Defaults to a simple spinner.</param>
    public void ShowWithLoadingState(string? loadingHtml = null)
    {
        _options.StartHtml = loadingHtml ?? (_options.Transparent ? TransparentLoadingHtml : DefaultLoadingHtml);
        _options.StartUrl = null;

        EnsureInitialized();
        _backend.Show();
        Shown?.Invoke();
    }

    /// <summary>
    /// Show the window and return immediately.
    /// </summary>
    public void Show()
    {
        _closeRequestBypassed = false;
        EnsureInitialized();
        _backend.Show();
        Shown?.Invoke();
    }

    /// <summary>
    /// Hide the window without closing it.
    /// The window can be shown again by calling Show().
    /// </summary>
    public void Hide()
    {
        if (_initialized)
        {
            _backend.Hide();
        }
    }

    /// <summary>
    /// Show the window and block until it is closed.
    /// </summary>
    public void WaitForClose()
    {
        EnsureInitialized();
        _backend.WaitForClose();
    }

    /// <summary>
    /// Close the window, asking the <see cref="OnCloseRequested"/> handler first.
    /// </summary>
    public void Close()
    {
        if (_initialized)
        {
            _backend.Close();
        }
    }

    #endregion

    #region Post-Initialization Operations

    /// <summary>
    /// Get or set the window title.
    /// </summary>
    public string Title
    {
        get => _initialized ? _backend.Title : _options.Title;
        set
        {
            if (_initialized)
                _backend.Title = value;
            else
                _options.Title = value;
        }
    }

    /// <summary>
    /// Get or set the window size.
    /// </summary>
    public (int Width, int Height) Size
    {
        get => _initialized ? _backend.Size : (_options.Width, _options.Height);
        set
        {
            if (_initialized)
                _backend.Size = value;
            else
            {
                _options.Width = value.Width;
                _options.Height = value.Height;
            }
        }
    }

    /// <summary>
    /// Get or set the window position.
    /// </summary>
    public (int X, int Y) Position
    {
        get => _initialized ? _backend.Position : (_options.X ?? 0, _options.Y ?? 0);
        set
        {
            if (_initialized)
                _backend.Position = value;
            else
            {
                _options.X = value.X;
                _options.Y = value.Y;
            }
        }
    }

    /// <summary>
    /// Get or set the light or dark appearance for the native window chrome and WebView.
    /// Can be changed at runtime to follow the app's theme. Safe to set from any thread;
    /// the change is applied on the UI thread.
    /// </summary>
    public HermesWindowTheme Theme
    {
        get => _options.Theme;
        set
        {
            _options.Theme = value;
            if (!_initialized)
                return;

            // Theme changes typically come from settings handlers off the UI thread, and
            // native window appearance can only be touched on the UI thread.
            if (_backend.CheckAccess())
                _backend.SetTheme(value);
            else
                _backend.BeginInvoke(() => _backend.SetTheme(value));
        }
    }

    /// <summary>
    /// Send a message to JavaScript in the WebView.
    /// </summary>
    public void SendMessage(string message)
    {
        EnsureInitialized();
        _backend.SendWebMessage(message);
    }

    /// <summary>
    /// Execute an action on the UI thread.
    /// </summary>
    public void Invoke(Action action)
    {
        if (_initialized)
            _backend.Invoke(action);
        else
            action();
    }

    /// <summary>
    /// Gets whether the window is currently maximized.
    /// </summary>
    public bool IsMaximized => _initialized && _backend.IsMaximized;

    /// <summary>
    /// Gets the current platform.
    /// </summary>
    public HermesPlatform Platform => _backend.Platform;

    /// <summary>
    /// Gets whether custom title bar mode is active on this platform.
    /// </summary>
    public bool IsCustomTitleBarActive => _backend.IsCustomTitleBarActive;

    /// <summary>
    /// Minimize the window at runtime.
    /// </summary>
    public void MinimizeWindow()
    {
        EnsureInitialized();
        _backend.IsMinimized = true;
    }

    /// <summary>
    /// Restore the window from minimized state.
    /// </summary>
    public void RestoreWindow()
    {
        EnsureInitialized();
        _backend.IsMinimized = false;
    }

    /// <summary>
    /// Maximize the window at runtime.
    /// </summary>
    public void MaximizeWindow()
    {
        EnsureInitialized();
        _backend.IsMaximized = true;
    }

    /// <summary>
    /// Toggle between maximized and normal window state.
    /// </summary>
    public void ToggleMaximize()
    {
        EnsureInitialized();
        _backend.IsMaximized = !_backend.IsMaximized;
    }

    #endregion

    #region Drag and drop

    /// <summary>
    /// Raised on the UI thread when another app's data is dropped on the window.
    /// Requires <see cref="SetDragDrop"/>.
    /// </summary>
    public event Action<HermesDrop>? Dropped;

    /// <summary>
    /// Resolves a drop ID the page received in a hermesdrop event. Only IDs dropped on this window resolve.
    /// </summary>
    public bool TryGetDrop(string dropId, [NotNullWhen(true)] out HermesDrop? drop) =>
        DropRegistry.Shared.TryGet(dropId, this, out drop);

    /// <summary>
    /// Starts a native drag of the package, offering Copy. Call while the primary mouse button is held over the window,
    /// typically from a dragstart the page cancels. Completes when the drag ends.
    /// </summary>
    /// <exception cref="ArgumentException">The package is empty or invalid.</exception>
    /// <exception cref="InvalidOperationException">Drag and drop is not enabled, the window is not shown, or another drag is active.</exception>
    public async Task<HermesDragResult> StartDragAsync(HermesDataPackage package)
    {
        DataPackageValidator.ValidateForWrite(package);

        if (!_options.DragDrop)
            throw new InvalidOperationException("Drag and drop is not enabled for this window. Call SetDragDrop(true) before showing it.");

        if (!_initialized)
            throw new InvalidOperationException("The window must be shown before a drag can start.");

        if (Interlocked.CompareExchange(ref s_dragActive, 1, 0) != 0)
            throw new InvalidOperationException("Another drag is already in progress.");

        var started = new TaskCompletionSource<Task<HermesDragResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            lock (_dragLock)
            {
                if (_closedForDragDrop)
                    return HermesDragResult.Canceled;

                _dragStart = started;
            }

            _backend.BeginInvoke(() =>
            {
                lock (_dragLock)
                {
                    // Some platforms still run queued work after the window closes.
                    if (_closedForDragDrop)
                    {
                        started.TrySetResult(Task.FromResult(HermesDragResult.Canceled));
                        return;
                    }
                }

                try
                {
                    started.TrySetResult(_backend.StartDragAsync(package));
                }
                catch (Exception ex)
                {
                    started.TrySetException(ex);
                }
            });

            var drag = await started.Task;
            return await drag;
        }
        finally
        {
            lock (_dragLock)
                _dragStart = null;

            Volatile.Write(ref s_dragActive, 0);
        }
    }

    /// <summary>
    /// Queues data as if the platform captured it, then asks the drop script to report a drop at the point.
    /// </summary>
    internal Task<HermesDrop> SimulateDropForTesting(HermesDataPackage package, double x, double y)
    {
        if (_dropCoordinator is null)
            throw new InvalidOperationException("Drag and drop is not enabled for this window, or it has not been shown.");

        var drop = _dropCoordinator.QueueTestCapture(package);
        var message = string.Create(CultureInfo.InvariantCulture, $$"""{"type":"hermes-drop-simulate","x":{{x}},"y":{{y}}}""");
        _backend.BeginInvoke(() => _backend.SendWebMessage(message));
        return drop;
    }

    // Windows drops queued UI work once a window closes, so a drag still waiting to start is completed here.
    private void OnClosingForDragDrop()
    {
        TaskCompletionSource<Task<HermesDragResult>>? pending;
        lock (_dragLock)
        {
            _closedForDragDrop = true;
            pending = _dragStart;
        }

        pending?.TrySetResult(Task.FromResult(HermesDragResult.Canceled));
    }

    private void RaiseDropped(HermesDrop drop)
    {
        if (Dropped is not { } handlers)
            return;

        foreach (var handler in handlers.GetInvocationList().Cast<Action<HermesDrop>>())
        {
            try
            {
                handler(drop);
            }
            catch (Exception ex)
            {
                HermesApplication.RaiseDispatcherUnhandledException(ex);
            }
        }
    }

    #endregion

    #region IDisposable

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // Some close paths never raise Closing, so drag and drop state is released here too.
        OnClosingForDragDrop();
        DropRegistry.Shared.Release(this);
        _backend.Dispose();
    }

    #endregion

    #region Internal

    /// <summary>
    /// Gets the underlying platform backend. Used by Hermes.Blazor for threading.
    /// </summary>
    internal IHermesWindowBackend Backend => _backend;

    /// <summary>
    /// Puts this window under a smoke session. Set by Hermes.Blazor before the window is shown.
    /// </summary>
    internal void AttachSmokeSession(SmokeSession session) => _smokeSession = session;

    #endregion

    #region Private Helpers

    internal void EnsureInitialized()
    {
        if (_initialized) return;

        // Restore saved window state before backend initialization
        if (_options.WindowStateKey is not null)
        {
            // Resolve key: use title if empty string sentinel
            _windowStateKey = string.IsNullOrEmpty(_options.WindowStateKey)
                ? _options.Title
                : _options.WindowStateKey;

            RestoreWindowState();
        }

        if (_options.DragDrop)
        {
            _dropCoordinator = new DropCoordinator(this, _backend, DropRegistry.Shared, RaiseDropped);
            _dropCoordinator.Attach();
            _backend.Closing += OnClosingForDragDrop;
        }

        _backend.Initialize(_options);

        // Subscribe to events for state persistence
        if (_windowStateKey is not null)
        {
            _backend.Closing += SaveWindowState;
            _backend.Resized += OnResizedForPersistence;
            _backend.Moved += OnMovedForPersistence;
            _backend.Maximized += OnMaximizedForPersistence;
            _backend.Restored += OnRestoredForPersistence;

            // Seed normal state from options (not backend, which may report 0x0 before Show())
            _lastNormalX = _options.X ?? 0;
            _lastNormalY = _options.Y ?? 0;
            _lastNormalWidth = _options.Width;
            _lastNormalHeight = _options.Height;
        }

        _initialized = true;
    }

    private void RestoreWindowState()
    {
        if (_windowStateKey is null)
            return;

        if (WindowStateStore.Instance.TryGetState(_windowStateKey, out var state) && state is not null)
        {
            if (state.Width < MinPersistableSize || state.Height < MinPersistableSize)
            {
                HermesLogger.Warning($"Ignoring corrupted window state for '{_windowStateKey}': size {state.Width}x{state.Height}");
                return;
            }

            _options.Width = state.Width;
            _options.Height = state.Height;
            _options.Maximized = state.IsMaximized;

            if (state.IsMaximized)
            {
                // When maximized, let the OS place the window, saved position may be from
                // a different monitor configuration and could launch off-screen
                HermesLogger.Info($"Restoring maximized state for '{_windowStateKey}', skipping saved position");
            }
            else
            {
                // Clamp negative positions as a safety net for existing bad state files
                _options.X = Math.Max(0, state.X);
                _options.Y = Math.Max(0, state.Y);
                _options.CenterOnScreen = false; // Use saved position instead of centering
            }

            HermesLogger.Info($"Restored window state for '{_windowStateKey}'");
        }
    }

    private void SaveWindowState()
    {
        if (_windowStateKey is null || !_initialized)
            return;

        try
        {
            // When maximized, save the cached normal dimensions (captured before maximize)
            // Otherwise, save the current backend dimensions
            var isMaximized = _backend.IsMaximized;
            var x = isMaximized ? _lastNormalX : _backend.Position.X;
            var y = isMaximized ? _lastNormalY : _backend.Position.Y;

            // Clamp negative positions, these are typically bogus values from maximize transitions
            if (x < 0 || y < 0)
            {
                HermesLogger.Warning($"Clamping negative position for '{_windowStateKey}': ({x}, {y})");
                x = Math.Max(0, x);
                y = Math.Max(0, y);
            }

            var state = new WindowState
            {
                X = x,
                Y = y,
                Width = isMaximized ? _lastNormalWidth : _backend.Size.Width,
                Height = isMaximized ? _lastNormalHeight : _backend.Size.Height,
                IsMaximized = isMaximized
            };

            if (state.Width < MinPersistableSize || state.Height < MinPersistableSize)
            {
                HermesLogger.Warning($"Skipping window state save for '{_windowStateKey}': degenerate size {state.Width}x{state.Height}");
                return;
            }

            WindowStateStore.Instance.SaveState(_windowStateKey, state);
            HermesLogger.Info($"Saved window state for '{_windowStateKey}'");
        }
        catch (Exception ex)
        {
            HermesLogger.Error($"Failed to save window state for '{_windowStateKey}': {ex.Message}");
        }
    }

    private void SaveWindowStateWithDimensions(int x, int y, int width, int height, bool isMaximized)
    {
        if (_windowStateKey is null || !_initialized)
            return;

        try
        {
            if (width < MinPersistableSize || height < MinPersistableSize)
            {
                HermesLogger.Warning($"Skipping window state save for '{_windowStateKey}': degenerate size {width}x{height}");
                return;
            }

            // Clamp negative positions, these are typically bogus values from maximize transitions
            if (x < 0 || y < 0)
            {
                HermesLogger.Warning($"Clamping negative position for '{_windowStateKey}': ({x}, {y})");
                x = Math.Max(0, x);
                y = Math.Max(0, y);
            }

            var state = new WindowState
            {
                X = x,
                Y = y,
                Width = width,
                Height = height,
                IsMaximized = isMaximized
            };

            WindowStateStore.Instance.SaveState(_windowStateKey, state);
            HermesLogger.Info($"Saved window state for '{_windowStateKey}'");
        }
        catch (Exception ex)
        {
            HermesLogger.Error($"Failed to save window state for '{_windowStateKey}': {ex.Message}");
        }
    }

    private void OnResizedForPersistence(int width, int height)
    {
        if (!_backend.IsMaximized)
        {
            _lastNormalWidth = width;
            _lastNormalHeight = height;
        }
    }

    private void OnMovedForPersistence(int x, int y)
    {
        if (!_backend.IsMaximized)
        {
            _lastNormalX = x;
            _lastNormalY = y;
        }
    }

    private void OnMaximizedForPersistence()
    {
        // Save the cached normal state (captured before maximize)
        SaveWindowStateWithDimensions(_lastNormalX, _lastNormalY,
            _lastNormalWidth, _lastNormalHeight, isMaximized: true);
    }

    private void OnRestoredForPersistence()
    {
        // After restore, save current (now normal) state
        SaveWindowState();
    }

    private bool HandleCloseRequested()
    {
        if (_closeRequestBypassed) return true;
        if (_closeRequestPending) return false;

        _closeRequestPending = true;
        _closeRequest = RunCloseRequestedAsync(_closeRequestedHandler!);
        return false;
    }

    private async Task RunCloseRequestedAsync(Func<Task<bool>> handler)
    {
        try
        {
            var allowed = await handler();
            if (allowed)
            {
                _closeRequestBypassed = true;
                Close();
            }
        }
        catch (Exception ex)
        {
            HermesLogger.Error("CloseRequested handler threw, allowing close", ex);
            _closeRequestBypassed = true;
            Close();
        }
        finally
        {
            // A replaced handler that answers late says nothing about the one asked since.
            if (handler == _closeRequestedHandler)
                _closeRequestPending = false;
        }
    }

    private void ThrowIfInitialized()
    {
        if (_initialized)
            throw new InvalidOperationException("Cannot modify window options after initialization. Call configuration methods before Show() or WaitForClose().");
    }

    private static IHermesWindowBackend CreatePlatformBackend()
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
            return new Platforms.Windows.WindowsWindowBackend();
#endif
#if LINUX
        if (OperatingSystem.IsLinux())
            return new Platforms.Linux.LinuxWindowBackend();
#endif
#if MACOS
        if (OperatingSystem.IsMacOS())
            return new Platforms.macOS.MacWindowBackend();
#endif
        throw new PlatformNotSupportedException($"Hermes is not supported on this platform. Current OS: {Environment.OSVersion}");
    }

    private IMenuBackend CreatePlatformMenuBackend()
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            EnsureInitialized();
            var winBackend = (Platforms.Windows.WindowsWindowBackend)_backend;
            return winBackend.CreateMenuBackend();
        }
#endif
#if LINUX
        if (OperatingSystem.IsLinux())
        {
            EnsureInitialized();
            var linuxBackend = (Platforms.Linux.LinuxWindowBackend)_backend;
            return linuxBackend.CreateMenuBackend();
        }
#endif
#if MACOS
        if (OperatingSystem.IsMacOS())
        {
            EnsureInitialized();
            var macBackend = (Platforms.macOS.MacWindowBackend)_backend;
            return macBackend.CreateMenuBackend();
        }
#endif
        throw new PlatformNotSupportedException($"Menu backend not supported on this platform. Current OS: {Environment.OSVersion}");
    }

    private IDialogBackend CreatePlatformDialogBackend()
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            EnsureInitialized();
            var winBackend = (Platforms.Windows.WindowsWindowBackend)_backend;
            return winBackend.CreateDialogBackend();
        }
#endif
#if LINUX
        if (OperatingSystem.IsLinux())
        {
            EnsureInitialized();
            var linuxBackend = (Platforms.Linux.LinuxWindowBackend)_backend;
            return linuxBackend.CreateDialogBackend();
        }
#endif
#if MACOS
        if (OperatingSystem.IsMacOS())
        {
            EnsureInitialized();
            var macBackend = (Platforms.macOS.MacWindowBackend)_backend;
            return macBackend.CreateDialogBackend();
        }
#endif
        throw new PlatformNotSupportedException($"Dialog backend not supported on this platform. Current OS: {Environment.OSVersion}");
    }

    private IContextMenuBackend CreatePlatformContextMenuBackend()
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            EnsureInitialized();
            var winBackend = (Platforms.Windows.WindowsWindowBackend)_backend;
            return winBackend.CreateContextMenuBackend();
        }
#endif
#if LINUX
        if (OperatingSystem.IsLinux())
        {
            EnsureInitialized();
            var linuxBackend = (Platforms.Linux.LinuxWindowBackend)_backend;
            return linuxBackend.CreateContextMenuBackend();
        }
#endif
#if MACOS
        if (OperatingSystem.IsMacOS())
        {
            EnsureInitialized();
            var macBackend = (Platforms.macOS.MacWindowBackend)_backend;
            return macBackend.CreateContextMenuBackend();
        }
#endif
        throw new PlatformNotSupportedException($"Context menu backend not supported on this platform. Current OS: {Environment.OSVersion}");
    }

    #endregion
}
