// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Diagnostics;
using System.Runtime.InteropServices;
using Hermes;
using Hermes.Menu;

namespace IntegrationTestApp.TestScenarios;

/// <summary>
/// Changes a menu bar while its page is open, then reads back the menu GTK built and presses each shortcut from another
/// process.
/// </summary>
public static partial class LinuxMenuProbe
{
    private const string Title = "Hermes Linux menu probe";
    private const string Gtk = "libgtk-3.so.0", GObject = "libgobject-2.0.so.0", GLib = "libglib-2.0.so.0", Atk = "libatk-1.0.so.0";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    private const string Page =
        """
        <!DOCTYPE html><html><body>Menu probe<script>
            addEventListener('keydown', e => { if (e.key !== 'Control') external.sendMessage(e.key); });
            external.sendMessage('ready');
        </script></body></html>
        """;

    /// <summary>Null when the native menu bar shows the changes and only the current shortcuts of enabled items run.</summary>
    public static Task<string?> RunNativeBarAsync(HermesWindow mainWindow) => RunAsync(mainWindow, customTitleBar: false);

    /// <summary>The same with a custom title bar, where the native bar is hidden and the page passes the shortcuts on.</summary>
    public static Task<string?> RunCustomTitleBarAsync(HermesWindow mainWindow) => RunAsync(mainWindow, customTitleBar: true);

    private static async Task<string?> RunAsync(HermesWindow mainWindow, bool customTitleBar)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<string>();
        var shown = "";
        HermesWindow? window = null;

        void Record(string entry)
        {
            lock (seen)
                seen.Add(entry);
        }

        mainWindow.Invoke(() =>
        {
            window = new HermesWindow().SetTitle(Title).SetSize(500, 300).SetCustomTitleBar(customTitleBar).LoadHtml(Page).OnWebMessage(message =>
            {
                if (message == "ready")
                    ready.TrySetResult();
                else
                    Record($"page:{message}");
            });
            window.Show();
            window.MenuBar.ItemClicked += item =>
            {
                Record($"menu:{item}");
                if (item == "one")
                    window.MenuBar.GetMenu("File").Submenus[0].RemoveItem(item);
            };
            window.MenuBar
                .AddMenu("File", file => file
                    .AddItem("Save", "save", item => item.WithAccelerator("Ctrl+S"))
                    .AddItem("Locked", "locked", item => item.WithAccelerator("Ctrl+L").WithEnabled(false))
                    .AddItem("Rebound", "rebound", item => item.WithAccelerator("Ctrl+M"))
                    .AddItem("Cleared", "cleared", item => item.WithAccelerator("Ctrl+E"))
                    .AddItem("Removed", "removed", item => item.WithAccelerator("Ctrl+D"))
                    .AddSubmenu("Recent", recent => recent
                        .AddItem("One", "one", item => item.WithAccelerator("Ctrl+1"))
                        .AddSeparator()
                        .AddSubmenu("Older", older => older.AddItem("Two", "two", item => item.WithAccelerator("Ctrl+2")))))
                .AddMenu("Plugin", plugin => plugin
                    .AddItem("Open", "open", item => item.WithAccelerator("Ctrl+O"))
                    .AddSubmenu("Tools", tools => tools.AddItem("Three", "three", item => item.WithAccelerator("Ctrl+3"))));
        });

        try
        {
            await ready.Task.WaitAsync(Wait);
            await Task.Delay(TimeSpan.FromSeconds(1));

            mainWindow.Invoke(() =>
            {
                var menuBar = window!.MenuBar;
                menuBar["rebound"].Accelerator = Accelerator.Parse("Ctrl+B");
                menuBar["cleared"].Accelerator = null;
                menuBar["two"].IsEnabled = false;
                menuBar.GetMenu("File").RemoveItem("removed");
                menuBar.RemoveMenu("Plugin");
                menuBar.GetMenu("File").AddItem("Added", "added", item => item.WithAccelerator("Ctrl+G"));
                shown = DescribeMenuBar();
            });

            RunXdotool("search", "--sync", "--name", Title, "windowfocus", "--sync");
            foreach (var key in "slmbedo312g1")
            {
                int before;
                lock (seen)
                    before = seen.Count;
                RunXdotool("key", $"ctrl+{key}");
                await WaitForAnswerAsync(seen, before);
            }
        }
        finally
        {
            mainWindow.Invoke(window!.Dispose);
        }

        const string expectedMenu = "File[Save|<Primary>s, Locked|<Primary>l (disabled), Rebound|<Primary>b, Cleared, "
            + "Recent[One|<Primary>1, -, Older[Two|<Primary>2 (disabled)]], Added|<Primary>g]";
        const string expectedKeys = "menu:save, page:l, page:m, menu:rebound, page:e, page:d, page:o, page:3, menu:one, page:2, menu:added, page:1";
        lock (seen)
        {
            var keys = string.Join(", ", seen);
            return shown == expectedMenu && keys == expectedKeys
                ? null
                : $"the menu bar is '{shown}', expected '{expectedMenu}'; the keys went to '{keys}', expected '{expectedKeys}'";
        }
    }

    private static async Task WaitForAnswerAsync(List<string> seen, int before)
    {
        for (var elapsed = Stopwatch.StartNew(); elapsed.Elapsed < TimeSpan.FromSeconds(3);)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100));
            lock (seen)
            {
                if (seen.Count > before)
                    return;
            }
        }
    }

    private static void RunXdotool(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("xdotool", arguments) { UseShellExecute = false })!;
        if (!process.WaitForExit(10_000))
        {
            process.Kill();
            throw new InvalidOperationException("xdotool did not exit within 10s");
        }

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"xdotool exited with code {process.ExitCode}");
    }

    private static unsafe string DescribeMenuBar()
    {
        var windows = gtk_window_list_toplevels();
        var shown = "no window";
        for (var node = (GList*)windows; node != null; node = node->Next)
        {
            if (Marshal.PtrToStringUTF8(gtk_window_get_title(node->Data)) == Title)
                shown = FindMenuBar(node->Data) is var bar and not 0 ? DescribeMenu(bar) : "no menu bar";
        }
        g_list_free(windows);
        return shown;
    }

    private static nint FindMenuBar(nint widget)
    {
        if (g_type_check_instance_is_a(widget, gtk_menu_bar_get_type()))
            return widget;
        if (!g_type_check_instance_is_a(widget, gtk_container_get_type()))
            return 0;

        return Children(widget).Select(FindMenuBar).FirstOrDefault(found => found != 0);
    }

    private static string DescribeMenu(nint menu) => string.Join(", ", Children(menu).Select(item =>
    {
        if (g_type_check_instance_is_a(item, gtk_separator_menu_item_get_type()))
            return "-";

        var label = Marshal.PtrToStringUTF8(gtk_menu_item_get_label(item));
        if (gtk_menu_item_get_submenu(item) is var submenu and not 0)
            return $"{label}[{DescribeMenu(submenu)}]";

        // The last part is the shortcut shown beside the label, such as "<Primary>s" for Ctrl+S.
        var shortcut = Marshal.PtrToStringUTF8(atk_action_get_keybinding(gtk_widget_get_accessible(item), 0))?.Split(';')[^1];
        return label + (string.IsNullOrEmpty(shortcut) ? "" : $"|{shortcut}") + (gtk_widget_get_sensitive(item) ? "" : " (disabled)");
    }));

    private static unsafe List<nint> Children(nint container)
    {
        var children = new List<nint>();
        var list = gtk_container_get_children(container);
        for (var node = (GList*)list; node != null; node = node->Next)
            children.Add(node->Data);
        g_list_free(list);
        return children;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct GList
    {
        public nint Data;
        public GList* Next;
        public GList* Previous;
    }

    [LibraryImport(GLib)]
    private static partial void g_list_free(nint list);

    [LibraryImport(GObject)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool g_type_check_instance_is_a(nint instance, nuint type);

    [LibraryImport(Atk)]
    private static partial nint atk_action_get_keybinding(nint action, int index);

    [LibraryImport(Gtk)]
    private static partial nint gtk_window_list_toplevels();

    [LibraryImport(Gtk)]
    private static partial nint gtk_window_get_title(nint window);

    [LibraryImport(Gtk)]
    private static partial nint gtk_container_get_children(nint container);

    [LibraryImport(Gtk)]
    private static partial nuint gtk_container_get_type();

    [LibraryImport(Gtk)]
    private static partial nuint gtk_menu_bar_get_type();

    [LibraryImport(Gtk)]
    private static partial nuint gtk_separator_menu_item_get_type();

    [LibraryImport(Gtk)]
    private static partial nint gtk_menu_item_get_label(nint item);

    [LibraryImport(Gtk)]
    private static partial nint gtk_menu_item_get_submenu(nint item);

    [LibraryImport(Gtk)]
    private static partial nint gtk_widget_get_accessible(nint widget);

    [LibraryImport(Gtk)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool gtk_widget_get_sensitive(nint widget);
}
