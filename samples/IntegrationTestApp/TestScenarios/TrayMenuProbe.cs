// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;
using Hermes;
using Hermes.StatusIcon;

namespace IntegrationTestApp.TestScenarios;

/// <summary>Proves that a right-click on a tray icon opens the menu it was given before <c>Show()</c>.</summary>
public static partial class TrayMenuProbe
{
    private const uint TrayMessage = 0x8000, RightButtonUp = 0x0205, CancelMode = 0x001F, GetMenuHandle = 0x01E1, ByPosition = 0x0400;

    /// <summary>Null when the menu opened with the items it was given.</summary>
    public static async Task<string?> RunAsync(HermesWindow window)
    {
        NativeStatusIcon? icon = null;
        window.Invoke(() =>
        {
            icon = HermesApplication.CreateStatusIcon()!
                .SetTooltip("Hermes tray probe")
                .SetMenu(menu => menu.AddItem("Open", "open").AddSeparator().AddItem("Quit", "quit"));
            icon.Show();
        });

        try
        {
            var tray = FindWindowW("HermesTrayIconWindow", null);
            PostMessageW(tray, TrayMessage, 1, (nint)RightButtonUp);

            nint popup = 0;
            for (var tries = 0; popup == 0 && tries < 30; tries++)
            {
                await Task.Delay(100);
                popup = FindWindowW("#32768", null);
            }
            if (popup == 0)
                return "a right-click opened no menu";

            var items = ReadItems(SendMessageW(popup, GetMenuHandle, 0, 0));
            PostMessageW(tray, CancelMode, 0, 0);
            return items == "Open||Quit" ? null : $"the menu holds '{items}'";
        }
        finally
        {
            window.Invoke(() => icon!.Dispose());
        }
    }

    private static unsafe string ReadItems(nint menu)
    {
        var items = new string[Math.Max(0, GetMenuItemCount(menu))];
        var text = stackalloc char[64];
        for (var i = 0; i < items.Length; i++)
            items[i] = new string(text, 0, GetMenuStringW(menu, (uint)i, text, 64, ByPosition));
        return string.Join('|', items);
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string className, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial int GetMenuItemCount(nint menu);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetMenuStringW(nint menu, uint item, char* text, int capacity, uint flags);
}
