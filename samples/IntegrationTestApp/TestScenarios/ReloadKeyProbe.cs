// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;
using System.Text.Json;
using Hermes;

namespace IntegrationTestApp.TestScenarios;

/// <summary>Proves that F5 reaches the page but does not reload it while developer tools are off.</summary>
public static partial class ReloadKeyProbe
{
    private const byte F5 = 0x74;
    private const uint KeyUp = 2, LeftDown = 2, LeftUp = 4;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Null when the page saw F5 and is still the page that was loaded before it.</summary>
    public static async Task<string?> RunAsync(HermesWindow window)
    {
        var keySeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<double>? loadedAt = null;
        window.OnWebMessage(message =>
        {
            if (message.Contains("\"reload-key\"", StringComparison.Ordinal))
                keySeen.TrySetResult();
            else if (message.Contains("\"page-loaded-at\"", StringComparison.Ordinal))
                loadedAt?.TrySetResult(JsonDocument.Parse(message).RootElement.GetProperty("value").GetDouble());
        });

        var before = await LoadedAtAsync();

        // A click on the page's empty bottom left corner gives the WebView the keyboard.
        window.Invoke(() =>
        {
            var (x, y) = window.Position;
            SetCursorPos(x + 20, y + window.Size.Height - 20);
            mouse_event(LeftDown, 0, 0, 0, 0);
            mouse_event(LeftUp, 0, 0, 0, 0);
        });
        await Task.Delay(500);
        keybd_event(F5, 0, 0, 0);
        keybd_event(F5, 0, KeyUp, 0);

        try
        {
            await keySeen.Task.WaitAsync(Wait);
        }
        catch (TimeoutException)
        {
            return "the page never received F5, so nothing was proved";
        }

        await Task.Delay(TimeSpan.FromSeconds(2));
        return await LoadedAtAsync() == before ? null : "F5 reloaded the page";

        async Task<double> LoadedAtAsync()
        {
            loadedAt = new(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Invoke(() => window.SendMessage("{\"type\":\"page-loaded-at-query\"}"));
            return await loadedAt.Task.WaitAsync(Wait);
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial void mouse_event(uint flags, uint x, uint y, uint data, nint extra);

    [LibraryImport("user32.dll")]
    private static partial void keybd_event(byte key, byte scan, uint flags, nint extra);
}
