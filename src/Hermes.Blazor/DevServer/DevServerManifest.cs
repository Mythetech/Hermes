// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Text.Json;

namespace Hermes.Blazor.DevServer;

/// <summary>
/// Reads the static web assets runtime manifest the build writes beside the app, which maps every asset
/// the page can request (wwwroot, scoped CSS bundles, <c>_content</c>, <c>_framework</c>) to a content root.
/// </summary>
internal static class DevServerManifest
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    /// <summary>
    /// The entry assembly's runtime manifest beside the app, or null when the build wrote none.
    /// </summary>
    internal static string? Find()
    {
        var name = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name;
        if (name is null)
            return null;

        var path = Path.Combine(AppContext.BaseDirectory, $"{name}.staticwebassets.runtime.json");
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// The existing content roots a stylesheet can be served from: the roots of the manifest's <c>.css</c>
    /// assets and of its patterns, which also serve files added after the build. A root inside another is left out.
    /// </summary>
    internal static IReadOnlyList<string> StylesheetRoots(string manifestPath)
    {
        using var stream = File.OpenRead(manifestPath);
        using var document = JsonDocument.Parse(stream);
        var manifest = document.RootElement;

        if (!manifest.TryGetProperty("ContentRoots", out var contentRootsElement) || contentRootsElement.ValueKind != JsonValueKind.Array)
            return [];

        var contentRoots = contentRootsElement.EnumerateArray()
            .Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null)
            .ToArray();

        var indexes = new HashSet<int>();
        if (manifest.TryGetProperty("Root", out var root))
            CollectStylesheetRoots(root, indexes);

        var candidates = indexes
            .Where(i => i >= 0 && i < contentRoots.Length && !string.IsNullOrEmpty(contentRoots[i]))
            .Select(i => Path.TrimEndingDirectorySeparator(Path.GetFullPath(contentRoots[i]!)))
            .Where(Directory.Exists)
            .OrderBy(path => path.Length);

        var outermost = new List<string>();
        foreach (var candidate in candidates)
        {
            if (!outermost.Any(outer => candidate.Equals(outer, PathComparison)
                || candidate.StartsWith(outer + Path.DirectorySeparatorChar, PathComparison)))
            {
                outermost.Add(candidate);
            }
        }

        return outermost;
    }

    private static void CollectStylesheetRoots(JsonElement node, HashSet<int> indexes)
    {
        if (node.ValueKind != JsonValueKind.Object)
            return;

        if (node.TryGetProperty("Asset", out var asset) && asset.ValueKind == JsonValueKind.Object
            && asset.TryGetProperty("SubPath", out var subPath) && subPath.ValueKind == JsonValueKind.String
            && subPath.GetString()!.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
            && TryGetContentRootIndex(asset, out var assetIndex))
        {
            indexes.Add(assetIndex);
        }

        if (node.TryGetProperty("Patterns", out var patterns) && patterns.ValueKind == JsonValueKind.Array)
        {
            foreach (var pattern in patterns.EnumerateArray())
            {
                if (TryGetContentRootIndex(pattern, out var patternIndex))
                    indexes.Add(patternIndex);
            }
        }

        if (node.TryGetProperty("Children", out var children) && children.ValueKind == JsonValueKind.Object)
        {
            foreach (var child in children.EnumerateObject())
                CollectStylesheetRoots(child.Value, indexes);
        }
    }

    private static bool TryGetContentRootIndex(JsonElement element, out int index)
    {
        index = -1;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty("ContentRootIndex", out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out index);
    }
}
