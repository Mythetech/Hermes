// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Abstractions;

namespace Hermes.Platforms;

/// <summary>Reads the ways apps write a dialog filter's extensions: "dll", ".dll" and "*.dll", and "*" and "*.*" for every file.</summary>
internal static class DialogFilterExtensions
{
    /// <summary>The extension alone, or an empty string for every file.</summary>
    public static string ToBare(string extension) => extension.TrimStart('*', '.');

    public static string ToWindowsPattern(string[] extensions) =>
        extensions.Length == 0 ? "*.*" : string.Join(';', extensions.Select(ToWindowsPattern));

    /// <summary>
    /// The extensions of all filters, since the macOS dialog applies them together. Empty when one of the filters is for
    /// every file.
    /// </summary>
    public static string[] ToMacExtensions(DialogFilter[]? filters)
    {
        var extensions = (filters ?? []).SelectMany(filter => filter.Extensions.DefaultIfEmpty("*")).Select(ToMacExtension).ToArray();
        return extensions.Contains("") ? [] : extensions;
    }

    // macOS knows a file by its last extension and has no wildcards, so "tar.gz" shows .gz files and "xls*" every file.
    private static string ToMacExtension(string extension)
    {
        var last = ToBare(extension).Split('.')[^1];
        return last.Contains('*') || last.Contains('?') ? "" : last;
    }

    private static string ToWindowsPattern(string extension) =>
        ToBare(extension) is { Length: > 0 } bare ? $"*.{bare}" : "*.*";
}
