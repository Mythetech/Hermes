// Copyright (c) Mythetech. Licensed under the MIT License.
namespace Hermes.Platforms;

/// <summary>Reads the ways apps write a dialog filter's extensions: "dll", ".dll" and "*.dll", and "*" and "*.*" for every file.</summary>
internal static class DialogFilterExtensions
{
    /// <summary>The extension alone, or an empty string for every file.</summary>
    public static string ToBare(string extension) => extension.TrimStart('*', '.');

    public static string ToWindowsPattern(string[] extensions) =>
        extensions.Length == 0 ? "*.*" : string.Join(';', extensions.Select(ToWindowsPattern));

    private static string ToWindowsPattern(string extension) =>
        ToBare(extension) is { Length: > 0 } bare ? $"*.{bare}" : "*.*";
}
