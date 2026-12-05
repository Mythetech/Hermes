// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Hermes.Blazor;
using Hermes.Blazor.DevServer;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.Tests;

/// <summary>
/// The hot reload dev server serves what the app's static web assets runtime manifest maps.
/// </summary>
public sealed class DevServerStaticWebAssetsTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("hermes-devserver-assets-");

    public void Dispose() => _directory.Delete(recursive: true);

    private string Root => _directory.FullName;

    private string AppWwwroot => Path.Combine(Root, "App", "wwwroot");

    private string AppBundle => Path.Combine(Root, "App", "obj", "scopedcss", "bundle");

    private string PackageBuild => Path.Combine(Root, "packages", "webview", "build");

    private string PackageAssets => Path.Combine(Root, "packages", "webview", "staticwebassets");

    private string LibraryBundle => Path.Combine(Root, "Lib", "obj", "scopedcss", "projectbundle");

    private string LibraryWwwroot => Path.Combine(Root, "Lib", "wwwroot");

    /// <summary>
    /// Every asset a host page loads: the app's wwwroot, its scoped CSS bundle, a library's <c>_content</c>, and
    /// <c>_framework</c> split across two package folders as the net11 WebView package ships it.
    /// </summary>
    [Theory]
    [InlineData("/css/app.css", "app stylesheet")]
    [InlineData("/App.styles.css", "app scoped bundle")]
    [InlineData("/_framework/blazor.webview.js", "webview script")]
    [InlineData("/_framework/blazor.modules.json", "[]")]
    [InlineData("/_content/Lib/lib.css", "library stylesheet")]
    [InlineData("/_content/Lib/Lib.abc123.bundle.scp.css", "library scoped bundle")]
    public async Task DevServer_ServesEveryAssetTheManifestMaps(string path, string expected)
    {
        var manifest = WriteFixture();

        await using var server = await HermesDevServer.StartAsync("index.html", MissingWwwroot(), manifestPath: manifest);
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        using var response = await http.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// The fixture lists the scoped CSS bundle's folder before the app's wwwroot, as the SDK does when the
    /// bundle's name sorts first, so the host page must come from the manifest's tree.
    /// </summary>
    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    public async Task DevServer_ServesTheHostPageWithTheReloadScript(string path)
    {
        var manifest = WriteFixture();

        await using var server = await HermesDevServer.StartAsync("index.html", MissingWwwroot(), manifestPath: manifest);
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        using var response = await http.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("fixture host page", html);
        Assert.Contains("/_hermes/css-reload", html);
    }

    [Fact]
    public async Task DevServer_ServesFilesAddedUnderAPatternAfterTheBuild()
    {
        var manifest = WriteFixture();

        await using var server = await HermesDevServer.StartAsync("index.html", MissingWwwroot(), manifestPath: manifest);
        Write(Path.Combine(AppWwwroot, "added.css"), "added app stylesheet");
        Write(Path.Combine(LibraryWwwroot, "added.css"), "added library stylesheet");
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };

        Assert.Equal("added app stylesheet", await http.GetStringAsync("/added.css"));
        Assert.Equal("added library stylesheet", await http.GetStringAsync("/_content/Lib/added.css"));
    }

    [Fact]
    public async Task DevServer_ServesTheBuildOutputWwwrootForPathsTheManifestDoesNotMap()
    {
        var manifest = WriteFixture();
        var buildOutput = Path.Combine(Root, "bin", "wwwroot");
        Write(Path.Combine(buildOutput, "_content", "Package", "package.css"), "copied package stylesheet");

        await using var server = await HermesDevServer.StartAsync("index.html", buildOutput, manifestPath: manifest);
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };

        Assert.Equal("copied package stylesheet", await http.GetStringAsync("/_content/Package/package.css"));
        Assert.Equal("app scoped bundle", await http.GetStringAsync("/App.styles.css"));
    }

    [Fact]
    public async Task DevServer_LeavesAMissingBuildOutputWwwrootUncreated()
    {
        var manifest = WriteFixture();
        var buildOutput = MissingWwwroot();

        await using var server = await HermesDevServer.StartAsync("index.html", buildOutput, manifestPath: manifest);

        Assert.False(Directory.Exists(buildOutput));
    }

    [Theory]
    [InlineData("/.secret.json")]
    [InlineData("/secret.txt")]
    [InlineData("/../secret.txt")]
    [InlineData("/_content/Lib/..%2F..%2Fsecret.txt")]
    [InlineData("/_content/Lib/..%5C..%5Csecret.txt")]
    [InlineData("/_content/Lib/%2e%2e/%2e%2e/secret.txt")]
    [InlineData("/staticwebassets.runtime.json")]
    [InlineData("/Hermes.Tests.deps.json")]
    public async Task DevServer_RefusesFilesTheManifestDoesNotServe(string path)
    {
        var manifest = WriteFixture();
        Write(Path.Combine(AppWwwroot, ".secret.json"), """{ "secret": 1 }""");
        Write(Path.Combine(Root, "secret.txt"), "secret");

        await using var server = await HermesDevServer.StartAsync("index.html", MissingWwwroot(), manifestPath: manifest);
        var (status, body) = await RawGetAsync(new Uri(server.BaseUrl), path);

        Assert.Equal(404, status);
        Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A web page that rebinds its own name to 127.0.0.1 sends that name as the Host, so only loopback names are answered.
    /// </summary>
    [Theory]
    [InlineData("evil.example", 400)]
    [InlineData("evil.example:{port}", 400)]
    [InlineData("127.0.0.1.evil.example:{port}", 400)]
    [InlineData("127.0.0.1:{port}", 200)]
    [InlineData("localhost:{port}", 200)]
    [InlineData("LOCALHOST:{port}", 200)]
    [InlineData("[::1]:{port}", 200)]
    public async Task DevServer_AnswersOnlyRequestsAddressedToALoopbackName(string host, int expected)
    {
        var manifest = WriteFixture();
        var handlers = new HermesRequestHandlers();
        handlers.Map("/media", _ => _ => (new MemoryStream("media"u8.ToArray()), "text/plain"));
        using var services = new ServiceCollection().BuildServiceProvider();
        handlers.Attach(services);

        await using var server = await HermesDevServer.StartAsync("index.html", MissingWwwroot(), handlers, manifestPath: manifest);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var address = new Uri(server.BaseUrl);
        var hostHeader = host.Replace("{port}", address.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var page = await RawStatusAsync(address, "/", hostHeader, timeout.Token);
        var asset = await RawStatusAsync(address, "/_content/Lib/lib.css", hostHeader, timeout.Token);
        var handler = await RawStatusAsync(address, "/media/clip.txt", hostHeader, timeout.Token);

        // The stream sends nothing until the first reload, so keep rewriting a stylesheet until it answers
        var stream = RawStatusAsync(address, "/_hermes/css-reload", hostHeader, timeout.Token);
        var rewrite = 0;
        while (!stream.IsCompleted)
        {
            Write(Path.Combine(AppWwwroot, "css", "app.css"), $"rewrite {++rewrite}");
            await Task.WhenAny(stream, Task.Delay(250, timeout.Token));
            timeout.Token.ThrowIfCancellationRequested();
        }

        var reloadStream = await stream;

        Assert.Equal(expected, page);
        Assert.Equal(expected, asset);
        Assert.Equal(expected, handler);
        Assert.Equal(expected, reloadStream);
    }

    /// <summary>
    /// The fixture's first content root is missing, so every other root moves down one place when it is left out.
    /// </summary>
    [Fact]
    public async Task DevServer_ServesTheRestOfTheManifestWhenAContentRootIsMissing()
    {
        var manifest = WriteFixture(withMissingRoot: true);

        await using var server = await HermesDevServer.StartAsync("index.html", MissingWwwroot(), manifestPath: manifest);
        Write(Path.Combine(LibraryWwwroot, "added.css"), "added library stylesheet");
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        using var gone = await http.GetAsync("/_content/Gone/gone.css");

        Assert.Contains("fixture host page", await http.GetStringAsync("/"));
        Assert.Equal("app scoped bundle", await http.GetStringAsync("/App.styles.css"));
        Assert.Equal("app stylesheet", await http.GetStringAsync("/css/app.css"));
        Assert.Equal("webview script", await http.GetStringAsync("/_framework/blazor.webview.js"));
        Assert.Equal("library scoped bundle", await http.GetStringAsync("/_content/Lib/Lib.abc123.bundle.scp.css"));
        Assert.Equal("added library stylesheet", await http.GetStringAsync("/_content/Lib/added.css"));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task DevServer_ServesTheBuildOutputWwwrootWhenTheManifestCannotBeRead()
    {
        var manifest = Path.Combine(Root, "staticwebassets.runtime.json");
        Write(manifest, "{ \"ContentRoots\": [");
        var buildOutput = Path.Combine(Root, "bin", "wwwroot");
        Write(Path.Combine(buildOutput, "index.html"), "<html><body>build output host page</body></html>");

        await using var server = await HermesDevServer.StartAsync("index.html", buildOutput, manifestPath: manifest);
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };

        Assert.Contains("build output host page", await http.GetStringAsync("/"));
    }

    [Fact]
    public async Task WatchStylesheets_SkipsARootThatNoLongerExists()
    {
        var styles = Path.Combine(Root, "styles");
        Directory.CreateDirectory(styles);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var watchers = HermesDevServer.WatchStylesheets([Path.Combine(Root, "gone"), styles], () => changed.TrySetResult());
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var rewrite = 0;
            while (!changed.Task.IsCompleted)
            {
                Write(Path.Combine(styles, "site.css"), $"rewrite {++rewrite}");
                await Task.WhenAny(changed.Task, Task.Delay(250, timeout.Token));
                timeout.Token.ThrowIfCancellationRequested();
            }

            Assert.Single(watchers);
        }
        finally
        {
            foreach (var watcher in watchers)
                watcher.Dispose();
        }
    }

    [Theory]
    [InlineData("app bundle")]
    [InlineData("app wwwroot")]
    [InlineData("library bundle")]
    [InlineData("library wwwroot")]
    public async Task DevServer_ReloadsThePageWhenAStylesheetItServesChanges(string stylesheet)
    {
        var manifest = WriteFixture();
        var path = stylesheet switch
        {
            "app bundle" => Path.Combine(AppBundle, "App.styles.css"),
            "app wwwroot" => Path.Combine(AppWwwroot, "css", "app.css"),
            "library bundle" => Path.Combine(LibraryBundle, "Lib.bundle.scp.css"),
            _ => Path.Combine(LibraryWwwroot, "lib.css"),
        };

        await using var server = await HermesDevServer.StartAsync("index.html", MissingWwwroot(), manifestPath: manifest);
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        // The stream sends nothing until the first reload, so keep rewriting until the server has the client
        var subscribe = http.GetAsync("/_hermes/css-reload", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        var rewrite = 0;
        while (!subscribe.IsCompleted)
        {
            Write(path, $"{stylesheet} {++rewrite}");
            await Task.WhenAny(subscribe, Task.Delay(250, timeout.Token));
        }

        using var response = await subscribe;
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));

        Assert.Equal("data: reload", await reader.ReadLineAsync(timeout.Token));
    }

    [Fact]
    public async Task DevServer_DoesNotReloadThePageForOtherFiles()
    {
        var manifest = WriteFixture();

        await using var server = await HermesDevServer.StartAsync("index.html", MissingWwwroot(), manifestPath: manifest);
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };

        // macOS can deliver the fixture's own stylesheet writes once the watchers start; a stream ignores changes made before it connects
        await Task.Delay(TimeSpan.FromSeconds(1));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var subscribe = http.GetAsync("/_hermes/css-reload", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        for (var rewrite = 0; rewrite < 8; rewrite++)
        {
            Write(Path.Combine(AppWwwroot, "index.html"), $"<html><body>rewrite {rewrite}</body></html>");
            Write(Path.Combine(AppBundle, "App.styles.css.gz"), $"compressed {rewrite}");
            await Task.Delay(250);
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => subscribe);
    }

    [Fact]
    public void StylesheetRoots_AreTheRootsOfStylesheetAssetsAndPatterns()
    {
        var manifest = WriteFixture();

        var roots = DevServerManifest.StylesheetRoots(manifest);

        Assert.Equal(
            new[] { AppBundle, AppWwwroot, LibraryBundle, LibraryWwwroot }.Select(Normalize).Order(),
            roots.Order());
    }

    [Fact]
    public void StylesheetRoots_LeaveOutARootInsideAnotherAndOneThatIsMissing()
    {
        var project = Path.Combine(Root, "App");
        Directory.CreateDirectory(AppWwwroot);
        var manifest = WriteManifest(
            [project, AppWwwroot, Path.Combine(Root, "missing")],
            new JsonObject
            {
                ["Children"] = new JsonObject
                {
                    ["site.css"] = Asset(0, "site.css"),
                    ["gone.css"] = Asset(2, "gone.css"),
                },
                ["Patterns"] = new JsonArray(Pattern(1, depth: 0)),
            });

        var roots = DevServerManifest.StylesheetRoots(manifest);

        Assert.Equal(new[] { Normalize(project) }, roots);
    }

    private string MissingRoot => Path.Combine(Root, "Gone", "wwwroot");

    /// <param name="withMissingRoot">Lists a content root that does not exist first, with an asset and a pattern under <c>_content/Gone</c>.</param>
    private string WriteFixture(bool withMissingRoot = false)
    {
        Write(Path.Combine(AppWwwroot, "index.html"), "<html><body>fixture host page</body></html>");
        Write(Path.Combine(AppWwwroot, "css", "app.css"), "app stylesheet");
        Write(Path.Combine(AppBundle, "App.styles.css"), "app scoped bundle");
        Write(Path.Combine(PackageBuild, "blazor.modules.json"), "[]");
        Write(Path.Combine(PackageAssets, "blazor.webview.js"), "webview script");
        Write(Path.Combine(LibraryBundle, "Lib.bundle.scp.css"), "library scoped bundle");
        Write(Path.Combine(LibraryWwwroot, "lib.css"), "library stylesheet");

        var shift = withMissingRoot ? 1 : 0;
        var content = new JsonObject
        {
            ["Lib"] = new JsonObject
            {
                ["Children"] = new JsonObject
                {
                    ["Lib.abc123.bundle.scp.css"] = Asset(shift + 4, "Lib.bundle.scp.css"),
                    ["lib.css"] = Asset(shift + 5, "lib.css"),
                },
                ["Asset"] = null,
                ["Patterns"] = new JsonArray(Pattern(shift + 5, depth: 2)),
            },
        };
        if (withMissingRoot)
        {
            content["Gone"] = new JsonObject
            {
                ["Children"] = new JsonObject { ["gone.css"] = Asset(0, "gone.css") },
                ["Asset"] = null,
                ["Patterns"] = new JsonArray(Pattern(0, depth: 2)),
            };
        }

        string[] roots = [AppBundle, AppWwwroot, PackageBuild, PackageAssets, LibraryBundle, LibraryWwwroot];
        return WriteManifest(
            withMissingRoot ? [MissingRoot, .. roots] : roots,
            new JsonObject
            {
                ["Children"] = new JsonObject
                {
                    ["App.styles.css"] = Asset(shift + 0, "App.styles.css"),
                    ["index.html"] = Asset(shift + 1, "index.html"),
                    ["css"] = Folder(new JsonObject { ["app.css"] = Asset(shift + 1, "css/app.css") }),
                    ["_framework"] = Folder(new JsonObject
                    {
                        ["blazor.modules.json"] = Asset(shift + 2, "blazor.modules.json"),
                        ["blazor.webview.js"] = Asset(shift + 3, "blazor.webview.js"),
                    }),
                    ["_content"] = Folder(content),
                },
                ["Asset"] = null,
                ["Patterns"] = new JsonArray(Pattern(shift + 1, depth: 0)),
            });
    }

    private string WriteManifest(string[] contentRoots, JsonObject root)
    {
        var manifest = new JsonObject
        {
            ["ContentRoots"] = new JsonArray(contentRoots.Select(r => (JsonNode)(r + Path.DirectorySeparatorChar)).ToArray()),
            ["Root"] = root,
        };

        var path = Path.Combine(Root, "staticwebassets.runtime.json");
        File.WriteAllText(path, manifest.ToJsonString());
        return path;
    }

    private static JsonObject Asset(int contentRoot, string subPath) => new()
    {
        ["Children"] = null,
        ["Asset"] = new JsonObject { ["ContentRootIndex"] = contentRoot, ["SubPath"] = subPath },
        ["Patterns"] = null,
    };

    private static JsonObject Folder(JsonObject children) => new()
    {
        ["Children"] = children,
        ["Asset"] = null,
        ["Patterns"] = null,
    };

    private static JsonObject Pattern(int contentRoot, int depth) => new()
    {
        ["ContentRootIndex"] = contentRoot,
        ["Pattern"] = "**",
        ["Depth"] = depth,
    };

    private string MissingWwwroot() => Path.Combine(Root, "bin", "missing-wwwroot");

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>
    /// Sends the request target as written, since HttpClient would resolve its dot segments before sending.
    /// </summary>
    /// <summary>
    /// Sends a GET with the given Host header and reads only the status line, since the reload stream never ends.
    /// </summary>
    private static async Task<int> RawStatusAsync(Uri server, string target, string host, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(server.Host, server.Port, cancellationToken);
        await using var stream = client.GetStream();

        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {target} HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n"), cancellationToken);

        using var reader = new StreamReader(stream, Encoding.ASCII);
        var statusLine = await reader.ReadLineAsync(cancellationToken) ?? throw new InvalidOperationException("The server closed the connection without answering.");
        return int.Parse(statusLine.Split(' ', 3)[1], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<(int Status, string Body)> RawGetAsync(Uri server, string target, string? host = null)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(server.Host, server.Port);
        await using var stream = client.GetStream();

        var request = Encoding.ASCII.GetBytes($"GET {target} HTTP/1.1\r\nHost: {host ?? server.Authority}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(request);

        using var reader = new StreamReader(stream, Encoding.UTF8);
        var response = await reader.ReadToEndAsync();
        var status = int.Parse(response.Split(' ', 3)[1]);
        var bodyStart = response.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        return (status, bodyStart < 0 ? "" : response[(bodyStart + 4)..]);
    }
}
