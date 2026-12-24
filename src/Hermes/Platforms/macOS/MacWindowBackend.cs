// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Hermes.Abstractions;
using Hermes.Contracts.DataTransfer;
using Hermes.DataTransfer;
using Hermes.Infrastructure;

namespace Hermes.Platforms.macOS;

/// <summary>
/// macOS implementation of IHermesWindowBackend using native Objective-C library.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MacWindowBackend : IHermesWindowBackend
{
    private IntPtr _windowHandle;
    private readonly object _handleLock = new();
    private readonly UiInvokeQueue _invokeQueue = new(HermesApplication.RaiseDispatcherUnhandledException);
    private int _uiThreadId;
    private bool _initialized;
    private bool _isClosing;
    private bool _disposed;
    private bool _dragDrop;
    private TaskCompletionSource<HermesDragResult>? _drag;

    // Keep strong references to delegates to prevent GC during window lifetime
    private readonly List<Delegate> _pinnedDelegates = new();

    // Custom scheme handlers registered before Initialize()
    private readonly Dictionary<string, Func<string, (Stream? Content, string? ContentType)>> _customSchemeHandlers = new();
    private MacNativeDelegates.CustomSchemeCallback? _customSchemeCallback;

    // Cached options for deferred initialization
    private string _pendingTitle = "Hermes Window";
    private int _pendingWidth = 800;
    private int _pendingHeight = 600;

    private static bool _applicationInitialized;
    private static readonly object _applicationInitLock = new();

    #region Lifecycle

    /// <summary>
    /// Registers NSApplication ([NSApplication sharedApplication] plus activation policy).
    /// This is the single most expensive native startup call (about 100ms cold), so hosts
    /// invoke it deliberately while managed composition proceeds on a worker thread.
    /// Accessory-mode apps call HermesApplication.SetAccessoryMode() before any window
    /// exists, which registers the app with the Accessory policy first; the guard here
    /// makes the later call from Build() a no-op in that case at the native level
    /// because AppRegister is itself idempotent.
    /// </summary>
    public void InitializeApplication()
    {
        lock (_applicationInitLock)
        {
            if (_applicationInitialized)
                return;
            MacNative.AppRegister();
            _applicationInitialized = true;
        }
    }

    public void Initialize(HermesWindowOptions options)
    {
        if (_initialized)
            throw new InvalidOperationException("Window has already been initialized.");

        _uiThreadId = Environment.CurrentManagedThreadId;
        IsCustomTitleBarActive = options.CustomTitleBar;
        _dragDrop = options.DragDrop;

        // Create native parameter struct
        var parameters = new HermesWindowParams
        {
            Width = options.Width,
            Height = options.Height,
            MinWidth = options.MinWidth ?? 0,
            MinHeight = options.MinHeight ?? 0,
            MaxWidth = options.MaxWidth ?? 0,
            MaxHeight = options.MaxHeight ?? 0,
            UsePosition = options.X.HasValue && options.Y.HasValue,
            X = options.X ?? 0,
            Y = options.Y ?? 0,
            CenterOnScreen = options.CenterOnScreen,
            Chromeless = options.Chromeless,
            Resizable = options.Resizable,
            TopMost = options.TopMost,
            Maximized = options.Maximized,
            Minimized = options.Minimized,
            DevToolsEnabled = options.DevToolsEnabled,
            ContextMenuEnabled = options.ContextMenuEnabled,
            CustomTitleBar = options.CustomTitleBar,
            Transparent = options.Transparent,
            DragDrop = options.DragDrop
        };

        // Marshal strings
        parameters.Title = MarshalString(options.Title);
        parameters.StartUrl = MarshalString(options.StartUrl);
        parameters.StartHtml = MarshalString(options.StartHtml);
        parameters.IconPath = MarshalString(options.IconPath);

        if (options.DragDrop)
        {
            parameters.DragDropScript = MarshalString(DragDropScript.Source);
            parameters.DropCustomTypes = MarshalString(string.Join('\n', options.DropCustomTypes));
        }

        // Initialize custom scheme names array (must be done before WindowCreate on macOS)
        parameters.CustomSchemeNames = new IntPtr[16];
        var schemeNames = _customSchemeHandlers.Keys.ToArray();
        for (int i = 0; i < Math.Min(schemeNames.Length, 16); i++)
        {
            parameters.CustomSchemeNames[i] = MarshalString(schemeNames[i]);
        }

        try
        {
            // Set up callbacks
            SetupCallbacks(ref parameters);

            // Create the window (schemes are registered from CustomSchemeNames during creation)
            var windowHandle = MacNative.WindowCreate(ref parameters);
            if (windowHandle == IntPtr.Zero)
                throw new InvalidOperationException("Failed to create native window.");

            lock (_handleLock)
                _windowHandle = windowHandle;

            if (options.Theme != HermesWindowTheme.System)
                MacNative.WindowSetTheme(_windowHandle, (int)options.Theme);

            _initialized = true;

            // Runs work queued before the window existed, whose wakeup had nowhere to go.
            PostDrain();
        }
        finally
        {
            // Free marshaled strings
            FreeString(parameters.Title);
            FreeString(parameters.StartUrl);
            FreeString(parameters.StartHtml);
            FreeString(parameters.IconPath);
            FreeString(parameters.DragDropScript);
            FreeString(parameters.DropCustomTypes);

            // Free scheme name strings
            foreach (var ptr in parameters.CustomSchemeNames)
            {
                FreeString(ptr);
            }
        }
    }

    public void Show()
    {
        _isClosing = false;
        EnsureInitialized();
        MacNative.WindowShow(_windowHandle);
    }

    public void Hide()
    {
        EnsureInitialized();
        MacNative.WindowHide(_windowHandle);
    }

    public void Close()
    {
        if (!_isClosing && _initialized && _windowHandle != IntPtr.Zero)
        {
            MacNative.WindowClose(_windowHandle);
        }
    }

    public void WaitForClose()
    {
        EnsureInitialized();
        MacNative.WindowWaitForClose(_windowHandle);
    }

    #endregion

    #region Window Properties

    public string Title
    {
        get
        {
            if (!_initialized) return _pendingTitle;

            var buffer = Marshal.AllocHGlobal(1024);
            try
            {
                MacNative.WindowGetTitle(_windowHandle, buffer, 1024);
                return Marshal.PtrToStringUTF8(buffer) ?? "";
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        set
        {
            if (!_initialized)
            {
                _pendingTitle = value;
                return;
            }
            MacNative.WindowSetTitle(_windowHandle, value);
        }
    }

    public (int Width, int Height) Size
    {
        get
        {
            if (!_initialized) return (_pendingWidth, _pendingHeight);

            MacNative.WindowGetSize(_windowHandle, out int width, out int height);
            return (width, height);
        }
        set
        {
            if (!_initialized)
            {
                _pendingWidth = value.Width;
                _pendingHeight = value.Height;
                return;
            }
            MacNative.WindowSetSize(_windowHandle, value.Width, value.Height);
        }
    }

    public (int X, int Y) Position
    {
        get
        {
            EnsureInitialized();
            MacNative.WindowGetPosition(_windowHandle, out int x, out int y);
            return (x, y);
        }
        set
        {
            EnsureInitialized();
            MacNative.WindowSetPosition(_windowHandle, value.X, value.Y);
        }
    }

    public bool IsMaximized
    {
        get
        {
            if (!_initialized) return false;
            return MacNative.WindowGetIsMaximized(_windowHandle);
        }
        set
        {
            EnsureInitialized();
            var wasMaximized = MacNative.WindowGetIsMaximized(_windowHandle);
            MacNative.WindowSetIsMaximized(_windowHandle, value);

            // Fire events if state changed
            if (value && !wasMaximized)
                Maximized?.Invoke();
            else if (!value && wasMaximized)
                Restored?.Invoke();
        }
    }

    public bool IsMinimized
    {
        get
        {
            if (!_initialized) return false;
            return MacNative.WindowGetIsMinimized(_windowHandle);
        }
        set
        {
            EnsureInitialized();
            MacNative.WindowSetIsMinimized(_windowHandle, value);
        }
    }

    public HermesPlatform Platform => HermesPlatform.macOS;

    public bool IsCustomTitleBarActive { get; private set; }

    public void SetTheme(HermesWindowTheme theme)
    {
        EnsureInitialized();
        MacNative.WindowSetTheme(_windowHandle, (int)theme);
    }

    #endregion

    #region WebView

    public void NavigateToUrl(string url)
    {
        EnsureInitialized();
        MacNative.WindowNavigateToUrl(_windowHandle, url);
    }

    public void NavigateToString(string html)
    {
        EnsureInitialized();
        MacNative.WindowNavigateToString(_windowHandle, html);
    }

    public void SendWebMessage(string message)
    {
        EnsureInitialized();
        MacNative.WindowSendWebMessage(_windowHandle, message);
    }

    public void RegisterCustomScheme(string scheme, Func<string, (Stream? Content, string? ContentType)> handler)
    {
        if (_initialized)
        {
            // After initialization, only allow updating handlers for pre-registered schemes
            if (!_customSchemeHandlers.ContainsKey(scheme))
            {
                throw new InvalidOperationException(
                    $"The custom scheme '{scheme}' was registered after the window's WebView was created. On macOS, " +
                    "register custom schemes before the window is shown: before Show(), WaitForClose(), or a Hermes.Web app's Run().");
            }
            // Update the handler for an existing scheme
            _customSchemeHandlers[scheme] = handler;
            return;
        }

        _customSchemeHandlers[scheme] = handler;
    }

    #endregion

    #region Drag and Drop

    public unsafe Task<HermesDragResult> StartDragAsync(HermesDataPackage package)
    {
        EnsureInitialized();

        var native = MacNativePackage.Allocate(package);
        try
        {
            var drag = new TaskCompletionSource<HermesDragResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Set before the call, so a drag that ends during it is still reported.
            Volatile.Write(ref _drag, drag);
            if (MacNative.WindowStartDrag(_windowHandle, &native))
                return drag.Task;

            Interlocked.CompareExchange(ref _drag, null, drag);
            return Task.FromResult(HermesDragResult.Canceled);
        }
        finally
        {
            MacNativePackage.Free(ref native);
        }
    }

    #endregion

    #region Threading

    public int UIThreadId => _uiThreadId;

    public bool CheckAccess()
    {
        return Environment.CurrentManagedThreadId == _uiThreadId;
    }

    public void Invoke(Action action)
    {
        if (CheckAccess())
        {
            action();
            return;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_invokeQueue.TryEnqueue(action, completion, out var wakeupNeeded))
            throw new ObjectDisposedException(nameof(MacWindowBackend));

        if (wakeupNeeded)
            PostDrain();

        completion.Task.GetAwaiter().GetResult();
    }

    public void BeginInvoke(Action action)
    {
        // Rejection means the window is tearing down; fire-and-forget work is droppable then.
        if (_invokeQueue.TryEnqueue(action, completion: null, out var wakeupNeeded) && wakeupNeeded)
            PostDrain();
    }

    // The native post messages the window object, so it holds the lock Dispose destroys the window under.
    private void PostDrain()
    {
        GCHandle handle = default;
        var drain = new MacNativeDelegates.InvokeCallback(() =>
        {
            try
            {
                _invokeQueue.Drain(PostDrain);
            }
            finally
            {
                if (handle.IsAllocated)
                    handle.Free();
            }
        });

        lock (_handleLock)
        {
            if (_windowHandle == IntPtr.Zero)
                return;

            handle = GCHandle.Alloc(drain);
            MacNative.WindowBeginInvoke(_windowHandle, Marshal.GetFunctionPointerForDelegate(drain));
        }
    }

    #endregion

    #region Events

    public event Action? Closing;
    public event Action<int, int>? Resized;
    public event Action<int, int>? Moved;
    public event Action? FocusIn;
    public event Action? FocusOut;
    public event Action<string>? WebMessageReceived;
    public event Action? Maximized;
    public event Action? Restored;
    public event Action<HermesDropReport>? DropReported;

    public Func<bool>? CloseRequestedHandler { get; set; }

    #endregion

    #region Factory Methods

    internal MacMenuBackend CreateMenuBackend()
    {
        EnsureInitialized();
        return new MacMenuBackend(_windowHandle);
    }

    internal MacDialogBackend CreateDialogBackend()
    {
        return new MacDialogBackend();
    }

    internal MacContextMenuBackend CreateContextMenuBackend()
    {
        EnsureInitialized();
        return new MacContextMenuBackend(_windowHandle);
    }

    #endregion

    #region Private Helpers

    private void EnsureInitialized()
    {
        if (!_initialized)
            throw new InvalidOperationException("Window has not been initialized. Call Initialize() first.");
    }

    private void SetupCallbacks(ref HermesWindowParams parameters)
    {
        // Create delegates
        var closingDelegate = new MacNativeDelegates.ClosingCallback(OnNativeClosing);
        var resizedDelegate = new MacNativeDelegates.ResizedCallback(OnNativeResized);
        var movedDelegate = new MacNativeDelegates.MovedCallback(OnNativeMoved);
        var focusInDelegate = new MacNativeDelegates.FocusCallback(OnNativeFocusIn);
        var focusOutDelegate = new MacNativeDelegates.FocusCallback(OnNativeFocusOut);
        var webMessageDelegate = new MacNativeDelegates.WebMessageCallback(OnNativeWebMessage);

        // Store strong references to prevent GC
        _pinnedDelegates.Add(closingDelegate);
        _pinnedDelegates.Add(resizedDelegate);
        _pinnedDelegates.Add(movedDelegate);
        _pinnedDelegates.Add(focusInDelegate);
        _pinnedDelegates.Add(focusOutDelegate);
        _pinnedDelegates.Add(webMessageDelegate);

        // Set up custom scheme callback if we have any handlers
        if (_customSchemeHandlers.Count > 0)
        {
            _customSchemeCallback = new MacNativeDelegates.CustomSchemeCallback(OnNativeCustomScheme);
            _pinnedDelegates.Add(_customSchemeCallback);
            parameters.OnCustomScheme = Marshal.GetFunctionPointerForDelegate(_customSchemeCallback);
        }

        // Convert to function pointers
        parameters.OnClosing = Marshal.GetFunctionPointerForDelegate(closingDelegate);
        parameters.OnResized = Marshal.GetFunctionPointerForDelegate(resizedDelegate);
        parameters.OnMoved = Marshal.GetFunctionPointerForDelegate(movedDelegate);
        parameters.OnFocusIn = Marshal.GetFunctionPointerForDelegate(focusInDelegate);
        parameters.OnFocusOut = Marshal.GetFunctionPointerForDelegate(focusOutDelegate);
        parameters.OnWebMessage = Marshal.GetFunctionPointerForDelegate(webMessageDelegate);

        // Set up WebView crash callback
        var webViewCrashDelegate = new MacNativeDelegates.WebViewCrashCallback(OnNativeWebViewCrash);
        _pinnedDelegates.Add(webViewCrashDelegate);
        parameters.OnWebViewCrash = Marshal.GetFunctionPointerForDelegate(webViewCrashDelegate);

        var dragEndedDelegate = new MacNativeDelegates.DragEndedCallback(OnNativeDragEnded);
        _pinnedDelegates.Add(dragEndedDelegate);
        parameters.OnDragEnded = Marshal.GetFunctionPointerForDelegate(dragEndedDelegate);
    }

    private bool OnNativeClosing()
    {
        // Close() runs at once on macOS, so a Closing handler that calls it, or quits, would come back here.
        if (_isClosing) return true;

        if (CloseRequestedHandler is not null)
        {
            var shouldClose = CloseRequestedHandler();
            if (!shouldClose) return false;
        }

        _isClosing = true;
        Closing?.Invoke();
        return true;
    }

    private void OnNativeResized(int width, int height)
    {
        Resized?.Invoke(width, height);
    }

    private void OnNativeMoved(int x, int y)
    {
        Moved?.Invoke(x, y);
    }

    private void OnNativeFocusIn()
    {
        FocusIn?.Invoke();
    }

    private void OnNativeFocusOut()
    {
        FocusOut?.Invoke();
    }

    private void OnNativeDragEnded(bool dropped) =>
        Interlocked.Exchange(ref _drag, null)?.TrySetResult(dropped ? HermesDragResult.Dropped : HermesDragResult.Canceled);

    private void OnNativeWebViewCrash()
    {
        // Logged before the interceptor check so smoke mode records the crash as a hermes error and
        // ordinary apps get a logged error even without crash interception.
        Diagnostics.HermesLogger.Error("WebView content process terminated");

        // The page can no longer show or answer a prompt, so asking would leave the app impossible to close.
        CloseRequestedHandler = null;

        if (!Diagnostics.HermesCrashInterceptor.IsEnabled)
            return;

        var context = Diagnostics.HermesCrashInterceptor.BuildCrashContext(
            new InvalidOperationException("WKWebView content process terminated"),
            Contracts.Diagnostics.CrashSource.WebViewCrash);

        Diagnostics.HermesCrashInterceptor.NotifyCrash(context);
    }

    private void OnNativeWebMessage(IntPtr messagePtr) =>
        HandleWebMessage(Marshal.PtrToStringUTF8(messagePtr) ?? "");

    /// <summary>Raises the drop script's messages as drop reports in a window with drag and drop; the rest are web messages.</summary>
    internal void HandleWebMessage(string message)
    {
        if (!_dragDrop || !DropMessage.IsDropProtocol(message))
        {
            WebMessageReceived?.Invoke(message);
            return;
        }

        // Runs inside a native callback, where an exception would end the process.
        try
        {
            if (ToDropReport(message, TakeDropCapture) is { } report)
                DropReported?.Invoke(report);
        }
        catch (Exception ex)
        {
            HermesApplication.RaiseDispatcherUnhandledException(ex);
        }
    }

    /// <summary>
    /// The report for a drop-script message, with the native capture for a drop, or null when the message does not parse.
    /// </summary>
    internal static HermesDropReport? ToDropReport(string message, Func<HermesDataPackage?> takeCapture) =>
        DropMessage.TryParse(message) switch
        {
            null => null,
            { Kind: HermesDropReportKind.Drop } drop => drop.ToReport(takeCapture()),
            var other => other.ToReport(null),
        };

    private unsafe HermesDataPackage? TakeDropCapture()
    {
        var native = default(HermesNativePackage);
        if (!MacNative.WindowTakeDropCapture(_windowHandle, &native))
            return null;

        try
        {
            return MacNativePackage.Read(native);
        }
        finally
        {
            MacNative.FreeNativePackage(&native);
        }
    }

    private IntPtr OnNativeCustomScheme(IntPtr urlPtr, out int numBytes, out IntPtr contentTypePtr)
    {
        numBytes = 0;
        contentTypePtr = IntPtr.Zero;

        var url = Marshal.PtrToStringUTF8(urlPtr) ?? "";

        try
        {
            var uri = new Uri(url);
            var scheme = uri.Scheme;

            if (_customSchemeHandlers.TryGetValue(scheme, out var handler))
            {
                var (stream, handlerContentType) = handler(url);
                if (stream is not null)
                {
                    IntPtr resultPtr;
                    using (stream)
                        resultPtr = SchemeResponseBuffer.Copy(stream, out numBytes);

                    // Use Content-Type from handler if provided, otherwise fall back to extension-based detection
                    var contentType = handlerContentType ?? GetContentType(uri.AbsolutePath);
                    contentTypePtr = Marshal.StringToHGlobalAnsi(contentType);

                    return resultPtr;
                }
            }
        }
        catch (Exception ex)
        {
            Diagnostics.HermesLogger.Warning($"The custom scheme handler for {url} threw {ex.GetType().Name}: {ex.Message}");
        }

        return IntPtr.Zero;
    }

    private static string GetContentType(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();

        // Root URL (/) serves index.html
        if (string.IsNullOrEmpty(extension) && (path == "/" || string.IsNullOrEmpty(path)))
            return "text/html";

        return extension switch
        {
            ".html" or ".htm" => "text/html",
            ".css" => "text/css",
            ".js" => "application/javascript",
            ".json" => "application/json",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".svg" => "image/svg+xml",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".ttf" => "font/ttf",
            ".eot" => "application/vnd.ms-fontobject",
            ".ico" => "image/x-icon",
            ".wasm" => "application/wasm",
            ".dll" => "application/octet-stream",
            ".pdb" => "application/octet-stream",
            ".dat" => "application/octet-stream",
            ".blat" => "application/octet-stream",
            _ => "application/octet-stream"
        };
    }

    private static IntPtr MarshalString(string? str)
    {
        if (str is null) return IntPtr.Zero;
        var bytes = Encoding.UTF8.GetBytes(str + '\0');
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return ptr;
    }

    private static void FreeString(IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
            Marshal.FreeHGlobal(ptr);
    }

    #endregion

    #region IDisposable

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Interlocked.Exchange(ref _drag, null)?.TrySetResult(HermesDragResult.Canceled);
        _invokeQueue.Dispose();

        lock (_handleLock)
        {
            if (_windowHandle != IntPtr.Zero)
            {
                MacNative.WindowDestroy(_windowHandle);
                _windowHandle = IntPtr.Zero;
            }
        }

        _pinnedDelegates.Clear();
    }

    #endregion
}
