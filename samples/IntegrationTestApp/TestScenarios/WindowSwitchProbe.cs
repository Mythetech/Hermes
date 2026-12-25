// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;
using Hermes;

namespace IntegrationTestApp.TestScenarios;

/// <summary>Proves that the page has the keyboard again after a switch to another window and back, without a click.</summary>
public static partial class WindowSwitchProbe
{
    private const byte F8 = 0x77;
    private const uint KeyUp = 2, LeftDown = 2, LeftUp = 4, VisibleWindow = 0x10CF0000;
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);

    /// <summary>Null when the page saw a key pressed before the switch and one pressed after it.</summary>
    public static async Task<string?> RunAsync(HermesWindow window)
    {
        var keys = 0;
        window.OnWebMessage(message =>
        {
            if (message.Contains("\"switch-key\"", StringComparison.Ordinal))
                Interlocked.Increment(ref keys);
        });

        // A click on the page's empty bottom left corner gives the WebView the keyboard.
        window.Invoke(() =>
        {
            var (x, y) = window.Position;
            SetCursorPos(x + 20, y + window.Size.Height - 20);
            mouse_event(LeftDown, 0, 0, 0, 0);
            mouse_event(LeftUp, 0, 0, 0, 0);
        });
        await Task.Delay(Settle);
        await PressAsync();
        if (Volatile.Read(ref keys) != 1)
            return "the page never received the key before the switch, so nothing was proved";

        var app = GetForegroundWindow();
        nint other = 0;
        window.Invoke(() =>
        {
            other = CreateWindowExW(0, "STATIC", "Another window", VisibleWindow, 0, 0, 300, 200, 0, 0, 0, 0);
            SetForegroundWindow(other);
        });
        await Task.Delay(Settle);
        if (GetForegroundWindow() != other)
            return "the other window never came to the front, so nothing was proved";

        window.Invoke(() => SetForegroundWindow(app));
        await Task.Delay(Settle);
        var returned = GetForegroundWindow() == app;
        await PressAsync();
        window.Invoke(() => DestroyWindow(other));

        if (!returned)
            return "the app's window never came back to the front, so nothing was proved";

        return Volatile.Read(ref keys) == 2 ? null : "the page does not receive keys after switching back to the window";
    }

    private static async Task PressAsync()
    {
        keybd_event(F8, 0, 0, 0);
        keybd_event(F8, 0, KeyUp, 0);
        await Task.Delay(TimeSpan.FromSeconds(1));
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial void mouse_event(uint flags, uint x, uint y, uint data, nint extra);

    [LibraryImport("user32.dll")]
    private static partial void keybd_event(byte key, byte scan, uint flags, nint extra);
}
