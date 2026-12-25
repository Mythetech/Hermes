// Copyright (c) Mythetech. Licensed under the MIT License.
#if WINDOWS
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Hermes.Menu;
using Hermes.Platforms.Windows;
using Xunit;

namespace Hermes.Tests.Platforms;

[SupportedOSPlatform("windows")]
public sealed class WindowsMenuBackendTests
{
    private const uint ByPosition = 0x400, Grayed = 0x1, Checked = 0x8;
    private const uint KeyS = 'S';

    private readonly WindowsMenuBackend _backend = new(default);
    private readonly NativeMenuBar _menuBar;

    public WindowsMenuBackendTests()
    {
        _menuBar = new NativeMenuBar(_backend);
        _menuBar.AddMenu("File", file => file
            .AddItem("Save", "save", item => item.WithAccelerator("Ctrl+S"))
            .AddSubmenu("Recent", recent => recent
                .AddItem("One", "one")
                .AddItem("Two", "two")));
    }

    [Fact]
    public void SubmenuItem_CanBeDisabledCheckedAndRelabelled()
    {
        _menuBar["one"].IsEnabled = false;
        _menuBar["two"].IsChecked = true;
        _menuBar["two"].Label = "Second";

        Assert.Equal("File[Save|Ctrl+S, Recent[One (disabled), Second (checked)]]", Shown());
    }

    [Fact]
    public void SubmenuItem_AddedDisabled_IsDisabled()
    {
        _menuBar.GetMenu("File").Submenus[0].AddItem("Three", "three", item => item.WithEnabled(false));

        Assert.Equal("File[Save|Ctrl+S, Recent[One, Two, Three (disabled)]]", Shown());
    }

    [Fact]
    public void SubmenuItem_CanBeRemoved()
    {
        _menuBar.GetMenu("File").Submenus[0].RemoveItem("one");

        Assert.Equal("File[Save|Ctrl+S, Recent[Two]]", Shown());
    }

    [Fact]
    public void SubmenuItem_CanBeInserted()
    {
        _menuBar.GetMenu("File").Submenus[0].InsertItem("one", "Between", "between");

        Assert.Equal("File[Save|Ctrl+S, Recent[One, Between, Two]]", Shown());
    }

    [Fact]
    public void AppMenuItem_CanBeDisabled()
    {
        _menuBar.AppMenu.AddItem("Settings", "settings", item => item.WithEnabled(false));

        Assert.Equal($"{_backend.AppName}[Settings (disabled)], File[Save|Ctrl+S, Recent[One, Two]]", Shown());
    }

    [Fact]
    public void Label_KeepsTheItemsStateAndShortcut()
    {
        _menuBar["save"].IsChecked = true;
        _menuBar["save"].IsEnabled = false;

        _menuBar["save"].Label = "Save all";

        Assert.Equal("File[Save all|Ctrl+S (disabled) (checked), Recent[One, Two]]", Shown());
    }

    [Fact]
    public void Label_ThatNamesItsOwnShortcut_IsShownAsGiven()
    {
        _menuBar["one"].Label = "Play\tSpace";
        _menuBar["one"].Label = "Pause";
        _menuBar["save"].Label = "Save all\tF12";

        Assert.Equal("File[Save all|F12, Recent[Pause, Two]]", Shown());
    }

    [Fact]
    public void SubmenuItem_CanGetAndLoseAShortcut()
    {
        _menuBar["one"].Accelerator = Accelerator.Parse("Ctrl+1");
        Assert.Equal("File[Save|Ctrl+S, Recent[One|Ctrl+1, Two]]", Shown());
        Assert.True(_backend.TryFindShortcut('1', control: true, shift: false, alt: false, out _));

        _menuBar["one"].Accelerator = null;
        Assert.Equal("File[Save|Ctrl+S, Recent[One, Two]]", Shown());
        Assert.False(_backend.TryFindShortcut('1', control: true, shift: false, alt: false, out _));
    }

    [Fact]
    public void ContextMenuLabel_KeepsTheItemsState()
    {
        using var menu = new WindowsContextMenuBackend(default);
        menu.AddItem("copy", "Copy");
        menu.SetItemEnabled("copy", false);
        menu.SetItemChecked("copy", true);

        menu.SetItemLabel("copy", "Copy all");

        Assert.Equal("Copy all (disabled) (checked)", Describe(menu.Menu));
    }

    [Fact]
    public void TrayMenuLabel_KeepsTheItemsState()
    {
        using var tray = new WindowsStatusIconBackend();
        tray.AddSubmenu("more", "More");
        tray.AddSubmenuItem("more", "sync", "Sync");
        tray.SetMenuItemEnabled("sync", false);
        tray.SetMenuItemChecked("sync", true);

        tray.SetMenuItemLabel("sync", "Syncing");

        Assert.Equal("More[Syncing (disabled) (checked)]", Describe(tray.Menu));
    }

    [Fact]
    public void Accelerator_KeepsTheItemsState()
    {
        _menuBar["save"].IsEnabled = false;

        _menuBar["save"].Accelerator = Accelerator.Parse("Ctrl+Shift+S");

        Assert.Equal("File[Save|Ctrl+Shift+S (disabled), Recent[One, Two]]", Shown());
    }

    [Fact]
    public void RemovedItem_NoLongerHasItsShortcut()
    {
        Assert.True(_backend.TryFindShortcut(KeyS, control: true, shift: false, alt: false, out _));
        Assert.False(_backend.AccelTable.IsNull);

        _menuBar.GetMenu("File").RemoveItem("save");

        Assert.False(_backend.TryFindShortcut(KeyS, control: true, shift: false, alt: false, out _));
        Assert.True(_backend.AccelTable.IsNull);
    }

    [Fact]
    public void RemovedMenu_TakesTheShortcutsOfItsItemsAndSubmenus()
    {
        _menuBar["one"].Accelerator = Accelerator.Parse("Ctrl+1");
        _menuBar.AddMenu("Edit", edit => edit.AddItem("Find", "find", item => item.WithAccelerator("Ctrl+F")));
        Assert.Equal(3, CopyAcceleratorTableW(_backend.AccelTable, null, 0));

        _menuBar.RemoveMenu("File");

        Assert.Equal("Edit[Find|Ctrl+F]", Shown());
        Assert.Equal(1, CopyAcceleratorTableW(_backend.AccelTable, null, 0));
        Assert.True(_backend.TryFindShortcut('F', control: true, shift: false, alt: false, out _));
    }

    [Fact]
    public void RemovedMenu_CanBeAddedAgainWithTheSameItems()
    {
        _menuBar.RemoveMenu("File");

        _menuBar.AddMenu("File", file => file
            .AddItem("Save", "save", item => item.WithAccelerator("Ctrl+S"))
            .AddSubmenu("Recent", recent => recent.AddItem("One", "one")));
        _menuBar["save"].IsEnabled = false;

        Assert.Equal("File[Save|Ctrl+S (disabled), Recent[One]]", Shown());
        Assert.Equal(1, CopyAcceleratorTableW(_backend.AccelTable, null, 0));
    }

    private string Shown() => Describe(_backend.MenuBar);

    private static string Describe(nint menu) =>
        string.Join(", ", Enumerable.Range(0, GetMenuItemCount(menu)).Select(position =>
        {
            var text = new char[256];
            var label = new string(text, 0, GetMenuStringW(menu, (uint)position, text, text.Length, ByPosition)).Replace('\t', '|');
            var submenu = GetSubMenu(menu, position);
            if (submenu != 0)
                return $"{label}[{Describe(submenu)}]";

            var state = GetMenuState(menu, (uint)position, ByPosition);
            return label + ((state & Grayed) != 0 ? " (disabled)" : "") + ((state & Checked) != 0 ? " (checked)" : "");
        }));

    [DllImport("user32.dll")]
    private static extern int CopyAcceleratorTableW(nint table, byte[]? copy, int length);

    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(nint menu);

    [DllImport("user32.dll")]
    private static extern nint GetSubMenu(nint menu, int position);

    [DllImport("user32.dll")]
    private static extern uint GetMenuState(nint menu, uint item, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMenuStringW(nint menu, uint item, [Out] char[] text, int length, uint flags);
}
#endif
