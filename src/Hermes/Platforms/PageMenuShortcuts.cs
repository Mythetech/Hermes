// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Hermes.Platforms;

/// <summary>
/// The menu bar shortcuts that a page passes on to its window. GTK hands a page every key that runs no visible, enabled
/// menu item.
/// </summary>
internal sealed class PageMenuShortcuts
{
    private readonly List<Item> _items = [];

    /// <summary>Two items may share an id to give it two shortcuts.</summary>
    public void Add(string menuPath, string itemId, string? accelerator) =>
        _items.Add(new Item(menuPath, itemId, ToPageKeys(accelerator), IsEnabled: true));

    /// <summary>Replaces the item's shortcut; null or an empty string leaves it without one.</summary>
    public void SetAccelerator(string itemId, string? accelerator)
    {
        if (_items.FindLast(item => item.Id == itemId) is not { } item)
            return;

        // The item given a shortcut last is the one that runs, so it moves to the end.
        _items.Remove(item);
        _items.Add(item with { Keys = ToPageKeys(accelerator) });
    }

    public void SetEnabled(string itemId, bool enabled)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (_items[i].Id == itemId)
                _items[i] = _items[i] with { IsEnabled = enabled };
        }
    }

    public void Remove(string itemId) => _items.RemoveAll(item => item.Id == itemId);

    /// <summary>Removes the items of a menu and of every submenu in it.</summary>
    public void RemoveMenu(string menuPath) =>
        _items.RemoveAll(item => item.MenuPath == menuPath || item.MenuPath.StartsWith(menuPath + "/", StringComparison.Ordinal));

    /// <summary>Whether a shortcut may run this item.</summary>
    public bool CanRun(string itemId) => _items.Exists(item => item.Id == itemId && item is { IsEnabled: true, Keys: not null });

    /// <summary>The item to run for each key press, as a JSON object.</summary>
    public string ToJson()
    {
        var itemsByKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in _items)
        {
            if (item is { IsEnabled: true, Keys: { } keys })
                itemsByKeys[keys] = item.Id;
        }

        return $"{{{string.Join(',', itemsByKeys.Select(entry => $"{Quote(entry.Key)}:{Quote(entry.Value)}"))}}}";
    }

    private static string Quote(string text) => $"\"{JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping)}\"";

    // The page's script names a key press the same way: ctrl, alt, shift, then the key.
    private static string? ToPageKeys(string? accelerator)
    {
        if (string.IsNullOrEmpty(accelerator))
            return null;

        bool control = false, alt = false, shift = false;
        string? key = null;
        foreach (var part in accelerator.ToLowerInvariant().Split('+'))
        {
            switch (part)
            {
                case "ctrl" or "control":
                    control = true;
                    break;
                case "alt":
                    alt = true;
                    break;
                case "shift":
                    shift = true;
                    break;
                case "win":
                    // The script does not look at this key, so the rest of the shortcut would run the item without it.
                    return null;
                default:
                    key = part switch
                    {
                        "" => "+", // "Ctrl++" splits into an empty part for the '+' key.
                        "return" => "enter",
                        "esc" => "escape",
                        "del" => "delete",
                        _ => part,
                    };
                    break;
            }
        }

        if (key is null)
            return null;

        var keys = new StringBuilder();
        if (control) keys.Append("ctrl+");
        if (alt) keys.Append("alt+");
        if (shift) keys.Append("shift+");
        return keys.Append(key).ToString();
    }

    private sealed record Item(string MenuPath, string Id, string? Keys, bool IsEnabled);
}
