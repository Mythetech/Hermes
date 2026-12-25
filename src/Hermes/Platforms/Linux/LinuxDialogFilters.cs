// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Abstractions;

namespace Hermes.Platforms.Linux;

/// <summary>Turns dialog filters into the list the native dialogs read: a name, then its patterns, for each filter.</summary>
internal static class LinuxDialogFilters
{
    public static string[] ToNamePatternPairs(DialogFilter[]? filters) =>
        [.. (filters ?? []).SelectMany(filter => new[] { filter.Name, ToPatterns(filter.Extensions) })];

    // GTK hides every file from a filter without patterns.
    private static string ToPatterns(string[] extensions) =>
        extensions.Length == 0 ? "*" : string.Join(';', extensions.Select(ToPattern));

    private static string ToPattern(string extension)
    {
        var bare = DialogFilterExtensions.ToBare(extension);
        return bare.Length == 0 ? "*" : "*." + string.Concat(bare.Select(MatchBothCases));
    }

    // GTK matches patterns case-sensitively, unlike the Windows and macOS dialogs.
    private static string MatchBothCases(char c) =>
        char.IsAsciiLetter(c) ? $"[{char.ToLowerInvariant(c)}{char.ToUpperInvariant(c)}]" : c.ToString();
}
