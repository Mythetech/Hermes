// Copyright (c) Mythetech. Licensed under the MIT License.
namespace Hermes.Platforms;

/// <summary>Which keys a menu shortcut may take from the page, by Windows virtual key code.</summary>
internal static class MenuShortcutKeys
{
    private const uint Backspace = 0x08, End = 0x23, Down = 0x28, Insert = 0x2D, Delete = 0x2E, F1 = 0x70, F24 = 0x87;

    public static bool GoToMenu(uint virtualKey, bool control, bool shift, bool alt)
    {
        if (alt || virtualKey is >= F1 and <= F24)
            return true;

        return control && !IsEditingKey(virtualKey, shift);
    }

    // A menu's Cut or Undo entry must not keep the page's text fields from doing it themselves.
    private static bool IsEditingKey(uint key, bool shift) =>
        key is Backspace or Insert or Delete or (>= End and <= Down)
        || (shift ? key is 'V' or 'Z' : key is 'A' or 'C' or 'V' or 'X' or 'Y' or 'Z');
}
