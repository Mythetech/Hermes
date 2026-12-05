// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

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
    /// The assets the manifest maps, read by ASP.NET Core's own loader, in front of <paramref name="fallback"/>.
    /// A content root that no longer exists is left out, with the assets and patterns under it.
    /// </summary>
    internal static IFileProvider Compose(string manifestPath, IFileProvider fallback)
    {
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject
            ?? throw new JsonException("The static web assets manifest is not a JSON object.");
        var missing = RemoveMissingContentRoots(manifest);

        string? reduced = null;
        try
        {
            if (missing.Count > 0)
            {
                Console.WriteLine($"[Hermes] Warning: the dev server leaves out the static web assets under content roots that no longer exist: {string.Join(", ", missing)}");
                reduced = Path.GetTempFileName();
                File.WriteAllText(reduced, manifest.ToJsonString());
            }

            var environment = new LoaderEnvironment(fallback);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection([new(WebHostDefaults.StaticWebAssetsKey, reduced ?? manifestPath)])
                .Build();
            StaticWebAssetsLoader.UseStaticWebAssets(environment, configuration);
            return environment.WebRootFileProvider;
        }
        finally
        {
            if (reduced is not null)
                DeleteTemporaryManifest(reduced);
        }
    }

    /// <summary>
    /// Deletes the reduced manifest. A file left in the temp folder, such as one a virus scan holds open, costs nothing,
    /// while a throw here would discard the provider already built.
    /// </summary>
    private static void DeleteTemporaryManifest(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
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

    /// <summary>
    /// Removes the content roots that do not exist and the assets and patterns that point at them, renumbering
    /// the rest, and returns the removed roots.
    /// </summary>
    private static List<string> RemoveMissingContentRoots(JsonObject manifest)
    {
        var missing = new List<string>();
        if (manifest["ContentRoots"] is not JsonArray contentRoots)
            return missing;

        var moved = new int[contentRoots.Count];
        var kept = new JsonArray();
        for (var i = 0; i < contentRoots.Count; i++)
        {
            var root = contentRoots[i] is JsonValue value && value.TryGetValue<string>(out var path) ? path : null;
            if (root is not null && Directory.Exists(root))
            {
                moved[i] = kept.Count;
                kept.Add((JsonNode?)JsonValue.Create(root));
            }
            else
            {
                moved[i] = -1;
                missing.Add(root ?? "(not a path)");
            }
        }

        if (missing.Count == 0)
            return missing;

        manifest["ContentRoots"] = kept;
        if (manifest["Root"] is JsonObject node)
            MoveContentRoots(node, moved);
        return missing;
    }

    private static void MoveContentRoots(JsonObject node, int[] moved)
    {
        if (node["Asset"] is JsonObject asset)
        {
            var index = MovedIndex(asset, moved);
            if (index < 0)
                node["Asset"] = null;
            else
                asset["ContentRootIndex"] = index;
        }

        if (node["Patterns"] is JsonArray patterns)
        {
            foreach (var pattern in patterns.ToList())
            {
                var index = pattern is JsonObject patternObject ? MovedIndex(patternObject, moved) : -1;
                if (index < 0)
                    patterns.Remove(pattern);
                else
                    pattern!["ContentRootIndex"] = index;
            }
        }

        if (node["Children"] is JsonObject children)
        {
            foreach (var child in children)
            {
                if (child.Value is JsonObject childNode)
                    MoveContentRoots(childNode, moved);
            }
        }
    }

    private static int MovedIndex(JsonObject element, int[] moved) =>
        element["ContentRootIndex"] is JsonValue value && value.TryGetValue<int>(out var index) && index >= 0 && index < moved.Length
            ? moved[index]
            : -1;

    private static bool TryGetContentRootIndex(JsonElement element, out int index)
    {
        index = -1;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty("ContentRootIndex", out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out index);
    }

    /// <summary>
    /// The host environment <see cref="StaticWebAssetsLoader"/> needs: it reads the web root's provider and replaces it.
    /// </summary>
    private sealed class LoaderEnvironment(IFileProvider webRootFileProvider) : IWebHostEnvironment
    {
        public IFileProvider WebRootFileProvider { get; set; } = webRootFileProvider;

        public string WebRootPath { get; set; } = "";

        public string ApplicationName { get; set; } = "";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public string EnvironmentName { get; set; } = "Development";
    }
}
