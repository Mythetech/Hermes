// Copyright (c) Mythetech. Licensed under the MIT License.
namespace Hermes.Platforms;

/// <summary>The keys WebView2 reloads the page for, by Windows virtual key code.</summary>
internal static class ReloadKeys
{
    private const uint F5 = 0x74;
    private const uint R = 0x52;
    private const uint BrowserRefresh = 0xA8;

    public static bool Reloads(uint virtualKey, bool control) =>
        virtualKey is F5 or BrowserRefresh || (control && virtualKey == R);
}
