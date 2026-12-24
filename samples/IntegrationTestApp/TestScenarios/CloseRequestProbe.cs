// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;
using Hermes;

namespace IntegrationTestApp.TestScenarios;

/// <summary>
/// Proves that <c>Close()</c>, and on macOS a Quit, ask the <c>OnCloseRequested</c> handler, that the app keeps
/// running when it refuses, and that a close it allows later raises <c>Closing</c> once.
/// </summary>
public static partial class CloseRequestProbe
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);
    private static volatile bool _allow;
    private static bool _started;
    private static int _asked;
    private static int _closed;

    /// <summary>Null when a refused <c>Close()</c>, and on macOS a refused Quit, asked and left the window open.</summary>
    public static async Task<string?> RefuseAsync(HermesWindow window)
    {
        _started = true;
        window.Invoke(() => window
            .OnClosing(() =>
            {
                if (Interlocked.Increment(ref _closed) < 5)
                    window.Close();
            })
            .OnCloseRequested(async () =>
            {
                Interlocked.Increment(ref _asked);
                await Task.Delay(50);
                return _allow;
            }));

        window.Invoke(window.Close);
        await Task.Delay(Settle);
        if (Problem("Close()", expected: 1) is { } closeProblem)
            return closeProblem;

        if (!OperatingSystem.IsMacOS())
            return null;

        window.Invoke(RequestQuit);
        await Task.Delay(Settle);
        return Problem("Quit", expected: 2);
    }

    /// <summary>Ends the app with a Quit on macOS and <c>Close()</c>, which the title bar's button calls, elsewhere.</summary>
    public static void CloseForGood(HermesWindow window)
    {
        _allow = true;
        window.Invoke(OperatingSystem.IsMacOS() ? RequestQuit : window.Close);
    }

    /// <summary>Call after <c>Run()</c> returns. Null when the close that ended the app raised <c>Closing</c> once.</summary>
    public static string? Failure() => !_started || _closed == 1
        ? null
        : $"Closing was raised {_closed} times by the close that ended the app";

    private static string? Problem(string request, int expected) =>
        _asked != expected ? $"{request} asked the handler {_asked - expected + 1} times"
        : _closed != 0 ? $"a refused {request} raised Closing"
        : null;

    private static void RequestQuit() =>
        SendMessage(SendMessage(GetClass("NSApplication"), GetSelector("sharedApplication"), 0), GetSelector("terminate:"), 0);

    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetClass(string name);

    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetSelector(string name);

    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint SendMessage(nint receiver, nint selector, nint argument);
}
