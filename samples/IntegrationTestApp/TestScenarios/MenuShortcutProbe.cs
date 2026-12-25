// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;
using Hermes;
using Hermes.Menu;

namespace IntegrationTestApp.TestScenarios;

/// <summary>
/// Proves that a new window's page has the keyboard without a click, and that the shortcuts of a native menu bar still
/// reach the menu then, while the editing ones and characters typed with AltGr stay with the page.
/// </summary>
public static partial class MenuShortcutProbe
{
    private const byte Control = 0xA2, RightAlt = 0xA5;
    private const uint Extended = 1, KeyUp = 2;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    // The main window has a custom title bar, which has no native menu bar.
    private const string Page =
        """
        <!DOCTYPE html><html><body>Menu probe<script>
            addEventListener('keydown', e => external.sendMessage(e.key));
            external.sendMessage('ready');
        </script></body></html>
        """;

    /// <summary>Null when every key went where it belongs.</summary>
    public static async Task<string?> RunAsync(HermesWindow mainWindow)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<string>();
        HermesWindow? window = null;

        void Record(string entry)
        {
            lock (seen)
                seen.Add(entry);
        }

        mainWindow.Invoke(() =>
        {
            window = new HermesWindow().SetTitle("Hermes menu probe").SetSize(500, 300).LoadHtml(Page).OnWebMessage(message =>
            {
                if (message == "ready")
                    ready.TrySetResult();
                else if (message is not ("Control" or "Alt" or "AltGraph"))
                    Record($"page:{message}");
            });
            window.Show();
            window.MenuBar.ItemClicked += item => Record($"menu:{item}");
            window.MenuBar.AddMenu("File", menu => menu
                .AddItem("Save", "save", item => item.WithAccelerator("Ctrl+S"))
                .AddItem("Locked", "locked", item => item.WithAccelerator("Ctrl+L").WithEnabled(false))
                .AddItem("Copy", "copy", item => item.WithAccelerator("Ctrl+C"))
                .AddItem("Export", "export", item => item.WithAccelerator("Ctrl+Alt+E"))
                .AddItem("Rebound", "rebound", item => item.WithAccelerator("Ctrl+M")));
            window.MenuBar["rebound"].Accelerator = Accelerator.Parse("Ctrl+B");
            SetForegroundWindow(FindWindowW(null, "Hermes menu probe"));
        });

        try
        {
            await ready.Task.WaitAsync(Wait);
            await Task.Delay(TimeSpan.FromSeconds(1));

            await PressAsync('K', control: false);
            await PressAsync('S', control: true);
            await PressAsync('L', control: true);
            await PressAsync('C', control: true);
            await PressAsync('M', control: true);
            await PressAsync('B', control: true);

            keybd_event(Control, 0, 0, 0);
            keybd_event(RightAlt, 0, Extended, 0);
            await PressAsync('E', control: false);
            keybd_event(RightAlt, 0, Extended | KeyUp, 0);
            keybd_event(Control, 0, KeyUp, 0);
        }
        finally
        {
            mainWindow.Invoke(window!.Dispose);
        }

        const string expected = "page:k, menu:save, page:l, page:c, page:m, menu:rebound, page:e";
        lock (seen)
        {
            var got = string.Join(", ", seen);
            return got == expected ? null : $"the keys went to '{got}', expected '{expected}'";
        }
    }

    private static async Task PressAsync(char key, bool control)
    {
        if (control)
            keybd_event(Control, 0, 0, 0);
        keybd_event((byte)key, 0, 0, 0);
        keybd_event((byte)key, 0, KeyUp, 0);
        if (control)
            keybd_event(Control, 0, KeyUp, 0);
        await Task.Delay(TimeSpan.FromMilliseconds(700));
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string? className, string title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial void keybd_event(byte key, byte scan, uint flags, nint extra);
}
