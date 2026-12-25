// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Hermes.Abstractions;

namespace Hermes.Platforms.Linux;

[SupportedOSPlatform("linux")]
internal sealed class LinuxMenuBackend : IMenuBackend
{
    private readonly IntPtr _menuHandle;
    private readonly LinuxWindowBackend _windowBackend;
    private readonly LinuxNativeDelegates.MenuItemCallback _menuCallback;
    private string? _appName;

    private const string NoShortcuts = "{}";
    private readonly PageMenuShortcuts _shortcuts = new();
    private string _pageShortcuts = NoShortcuts;

    public event Action<string>? MenuItemClicked;

    internal LinuxMenuBackend(IntPtr windowHandle, LinuxWindowBackend windowBackend)
    {
        _windowBackend = windowBackend;

        // Create callback and keep it alive for the menu's lifetime
        _menuCallback = OnMenuItemClicked;

        _menuHandle = LinuxNative.MenuCreate(
            windowHandle,
            Marshal.GetFunctionPointerForDelegate(_menuCallback));

        if (_menuHandle == IntPtr.Zero)
            throw new InvalidOperationException("Failed to create native menu.");

        // Hide native menu bar when using custom titlebar (HTML menus render instead)
        if (windowBackend.IsCustomTitleBarActive)
        {
            RunOnGtkThread(() => LinuxNative.MenuHide(_menuHandle));
        }

        // Subscribe to page load to inject JS keyboard accelerator handler
        _windowBackend.PageLoaded += OnPageLoaded;
    }

    /// <summary>
    /// Marshals an action to the GTK main thread. All GTK widget operations
    /// must run on the main thread to avoid silent failures or corruption.
    /// </summary>
    private void RunOnGtkThread(Action action)
    {
        if (_windowBackend.CheckAccess())
        {
            action();
        }
        else
        {
            _windowBackend.Invoke(action);
        }
    }

    /// <summary>Changes the native menu and the shortcuts together, so the page never runs one the menu has lost.</summary>
    private void Update(Action changeMenu, Action changeShortcuts)
    {
        RunOnGtkThread(() =>
        {
            changeMenu();
            changeShortcuts();
            SendShortcutsToPage();
        });
    }

    public void AddMenu(string label, int insertIndex = -1)
    {
        RunOnGtkThread(() => LinuxNative.MenuAddMenu(_menuHandle, label, insertIndex));
    }

    public void RemoveMenu(string label)
    {
        Update(
            () => LinuxNative.MenuRemoveMenu(_menuHandle, label),
            () => _shortcuts.RemoveMenu(label));
    }

    public void AddItem(string menuLabel, string itemId, string itemLabel, string? accelerator = null)
    {
        Update(
            () => LinuxNative.MenuAddItem(_menuHandle, menuLabel, itemId, itemLabel, accelerator),
            () => _shortcuts.Add(menuLabel, itemId, accelerator));
    }

    public void InsertItem(string menuLabel, string afterItemId, string itemId, string itemLabel, string? accelerator = null)
    {
        Update(
            () => LinuxNative.MenuInsertItem(_menuHandle, menuLabel, afterItemId, itemId, itemLabel, accelerator),
            () => _shortcuts.Add(menuLabel, itemId, accelerator));
    }

    public void RemoveItem(string menuLabel, string itemId)
    {
        Update(
            () => LinuxNative.MenuRemoveItem(_menuHandle, menuLabel, itemId),
            () => _shortcuts.Remove(itemId));
    }

    public void AddSeparator(string menuLabel)
    {
        RunOnGtkThread(() => LinuxNative.MenuAddSeparator(_menuHandle, menuLabel));
    }

    public void SetItemEnabled(string menuLabel, string itemId, bool enabled)
    {
        Update(
            () => LinuxNative.MenuSetItemEnabled(_menuHandle, menuLabel, itemId, enabled),
            () => _shortcuts.SetEnabled(itemId, enabled));
    }

    public void SetItemChecked(string menuLabel, string itemId, bool isChecked)
    {
        RunOnGtkThread(() => LinuxNative.MenuSetItemChecked(_menuHandle, menuLabel, itemId, isChecked));
    }

    public void SetItemLabel(string menuLabel, string itemId, string label)
    {
        RunOnGtkThread(() => LinuxNative.MenuSetItemLabel(_menuHandle, menuLabel, itemId, label));
    }

    public void SetItemAccelerator(string menuLabel, string itemId, string accelerator)
    {
        Update(
            () => LinuxNative.MenuSetItemAccelerator(_menuHandle, menuLabel, itemId, accelerator),
            () => _shortcuts.SetAccelerator(itemId, accelerator));
    }

    #region Submenu Operations

    public void AddSubmenu(string menuPath, string submenuLabel)
    {
        RunOnGtkThread(() => LinuxNative.MenuAddSubmenu(_menuHandle, menuPath, submenuLabel));
    }

    public void AddSubmenuItem(string menuPath, string itemId, string itemLabel, string? accelerator = null)
    {
        Update(
            () => LinuxNative.MenuAddSubmenuItem(_menuHandle, menuPath, itemId, itemLabel, accelerator),
            () => _shortcuts.Add(menuPath, itemId, accelerator));
    }

    public void AddSubmenuSeparator(string menuPath)
    {
        RunOnGtkThread(() => LinuxNative.MenuAddSubmenuSeparator(_menuHandle, menuPath));
    }

    #endregion

    #region App Menu Operations

    public string AppName => _appName ??= System.Diagnostics.Process.GetCurrentProcess().ProcessName;

    public void AddAppMenuItem(string itemId, string itemLabel, string? accelerator = null, string? position = null)
    {
        // On Linux, app menu is just another top-level menu with the app name
        // First ensure the app menu exists
        EnsureAppMenu();

        // Add item to the app menu
        Update(
            () => LinuxNative.MenuAddItem(_menuHandle, AppName, itemId, itemLabel, accelerator),
            () => _shortcuts.Add(AppName, itemId, accelerator));
    }

    public void AddAppMenuSeparator(string? position = null)
    {
        EnsureAppMenu();
        RunOnGtkThread(() => LinuxNative.MenuAddSeparator(_menuHandle, AppName));
    }

    public void RemoveAppMenuItem(string itemId) => RemoveItem(AppName, itemId);

    private bool _appMenuCreated;

    private void EnsureAppMenu()
    {
        if (_appMenuCreated) return;

        // Insert app menu at position 0 (leftmost)
        RunOnGtkThread(() => LinuxNative.MenuAddMenu(_menuHandle, AppName, 0));
        _appMenuCreated = true;
    }

    #endregion

    private void OnMenuItemClicked(IntPtr itemIdPtr)
    {
        var itemId = Marshal.PtrToStringUTF8(itemIdPtr) ?? "";
        MenuItemClicked?.Invoke(itemId);
    }

    internal void HandleAcceleratorMessage(string itemId)
    {
        if (_shortcuts.CanRun(itemId))
            MenuItemClicked?.Invoke(itemId);
    }

    private void OnPageLoaded()
    {
        _pageShortcuts = NoShortcuts;
        SendShortcutsToPage();
    }

    private void SendShortcutsToPage()
    {
        // A page asks for them when it has loaded.
        if (!_windowBackend.IsPageLoaded)
            return;

        var shortcuts = _shortcuts.ToJson();
        if (shortcuts == _pageShortcuts)
            return;

        _pageShortcuts = shortcuts;
        _windowBackend.RunPageScript($$"""
            (function(){
              window.__hermesAccels={{shortcuts}};
              if(!window.__hermesAccelListenerInstalled){
                window.__hermesAccelListenerInstalled=true;
                document.addEventListener('keydown',function(e){
                  var key='';
                  if(e.ctrlKey) key+='ctrl+';
                  if(e.altKey) key+='alt+';
                  if(e.shiftKey) key+='shift+';
                  var k=e.key===' '?'space':e.key.toLowerCase();
                  key+=k;
                  var id=window.__hermesAccels[key];
                  if(id){e.preventDefault();e.stopPropagation();window.external.sendMessage('__hermes_accel:'+id);}
                },true);
              }
            })();
            """);
    }
}
