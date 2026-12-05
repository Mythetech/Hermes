// Copyright (c) Mythetech. Licensed under the MIT License.
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace Hermes.Blazor.DevServer;

/// <summary>
/// Internal Kestrel-based dev server for Blazor hot reload support.
/// Serves the app's static web assets over HTTP so the webview can load them
/// with no-cache headers, enabling CSS hot reload. Rendering and interactivity
/// are handled by the WebViewManager through the native bridge (blazor.webview.js),
/// not by Blazor Server: this is purely a static file server with an SSE endpoint.
/// </summary>
internal sealed class HermesDevServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly IReadOnlyList<FileSystemWatcher> _cssWatchers;

    private HermesDevServer(WebApplication app, IReadOnlyList<FileSystemWatcher> cssWatchers)
    {
        _app = app;
        _cssWatchers = cssWatchers;
    }

    /// <summary>
    /// The base URL the webview should navigate to (e.g., http://127.0.0.1:54321).
    /// </summary>
    internal string BaseUrl { get; private set; } = null!;

    /// <summary>
    /// The dev server's own services.
    /// </summary>
    internal IServiceProvider Services => _app.Services;

    /// <summary>
    /// Creates and starts the internal dev server.
    /// </summary>
    /// <param name="hostPage">The host page's path in the web root.</param>
    /// <param name="wwwrootPath">The build output's wwwroot, served for any path the manifest does not map.</param>
    /// <param name="requestHandlers">Handlers for the paths the app mapped with <c>MapRequestHandler</c>.</param>
    /// <param name="manifestPath">The static web assets runtime manifest to serve; the app's own when null.</param>
    /// <param name="logging">The app's Logging configuration, whose filters the dev server's logs follow.</param>
    internal static async Task<HermesDevServer> StartAsync(
        string hostPage,
        string wwwrootPath,
        HermesRequestHandlers? requestHandlers = null,
        string? manifestPath = null,
        IConfiguration? logging = null)
    {
        var (webRoot, stylesheetRoots) = LoadAssets(wwwrootPath, manifestPath ?? DevServerManifest.Find());

        const int MaxRetries = 3;
        Exception? lastException = null;

        for (int attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                return await TryStartAsync(hostPage, webRoot, stylesheetRoots, requestHandlers, logging);
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException)
            {
                lastException = ex;
                Console.WriteLine($"[Hermes] Dev server port binding failed (attempt {attempt + 1}/{MaxRetries}): {ex.Message}");
            }
        }

        throw new InvalidOperationException(
            $"Dev server failed to start after {MaxRetries} attempts.",
            lastException);
    }

    private static async Task<HermesDevServer> TryStartAsync(
        string hostPage,
        IFileProvider webRoot,
        IReadOnlyList<string> stylesheetRoots,
        HermesRequestHandlers? requestHandlers,
        IConfiguration? logging)
    {
        // An empty builder reads no configuration, so nothing can replace the loopback binding; it is handed only the app's Logging section.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.WebHost.UseKestrelCore();
        builder.Services.AddRoutingCore();
        if (logging is not null)
            builder.Logging.AddConfiguration(logging);
        builder.Logging.AddSimpleConsole();

        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");

        var cssChanges = new CssChangeSignal();

        // Intercept the host page request BEFORE UseStaticFiles to inject the
        // CSS hot reload script. WebViewManager navigates to /{hostPage} (e.g.,
        // /index.html), which UseStaticFiles would serve directly from disk
        // without the script injection.
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value?.TrimStart('/') ?? "";
            if (path.Equals(hostPage, StringComparison.OrdinalIgnoreCase)
                || path == string.Empty)
            {
                var hostPageFile = webRoot.GetFileInfo(hostPage);
                if (hostPageFile.Exists && !hostPageFile.IsDirectory)
                {
                    string html;
                    using (var reader = new StreamReader(hostPageFile.CreateReadStream()))
                    {
                        html = await reader.ReadToEndAsync(context.RequestAborted);
                    }

                    html = html.Replace("</body>", CssHotReloadScriptTag + "\n</body>", StringComparison.OrdinalIgnoreCase);

                    context.Response.ContentType = "text/html";
                    context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
                    await context.Response.WriteAsync(html);
                    return;
                }
            }
            await next();
        });

        if (requestHandlers is { IsEmpty: false })
        {
            var contentTypes = new FileExtensionContentTypeProvider();
            app.Use(async (context, next) =>
            {
                if (!requestHandlers.TryHandle(context.Request.Path, context.Request.GetDisplayUrl(), out var response))
                {
                    await next();
                    return;
                }

                if (response.Content is not { } content)
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                await using (content)
                {
                    context.Response.ContentType = response.ContentType
                        ?? (contentTypes.TryGetContentType(context.Request.Path.Value!, out var inferred) ? inferred : "application/octet-stream");
                    context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
                    await content.CopyToAsync(context.Response.Body, context.RequestAborted);
                }
            });
        }

        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = webRoot,
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
            }
        });

        // SSE endpoint for CSS hot reload notifications
        app.MapGet("/_hermes/css-reload", async (HttpContext ctx) =>
        {
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers.Connection = "keep-alive";

            // Each wait starts from the change last sent, so one made while a reload is being written is sent next
            var sent = cssChanges.Version;
            while (!ctx.RequestAborted.IsCancellationRequested)
            {
                try
                {
                    sent = await cssChanges.WaitForChangeAsync(sent, ctx.RequestAborted);
                    await ctx.Response.WriteAsync("data: reload\n\n", ctx.RequestAborted);
                    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                }
                catch (OperationCanceledException) { break; }
            }
        });

        List<FileSystemWatcher> watchers = [];
        var started = false;
        try
        {
            await app.StartAsync();
            started = true;

            var address = app.Urls.FirstOrDefault()
                ?? throw new InvalidOperationException("Dev server did not bind to any address.");

            // Watch every folder a stylesheet is served from, so a rebuilt scoped CSS bundle reloads the page too
            watchers = WatchStylesheets(stylesheetRoots, cssChanges.Notify);

            Console.WriteLine($"[Hermes] Dev mode detected (dotnet watch). Starting internal dev server on {address}");
            Console.WriteLine("[Hermes] Hot reload is active. Edit .razor, .cs, or .css files and changes will apply automatically.");

            return new HermesDevServer(app, watchers)
            {
                BaseUrl = address
            };
        }
        catch
        {
            foreach (var watcher in watchers)
                watcher.Dispose();
            if (started)
                await app.StopAsync();
            await app.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Watches the stylesheets under each root. A root that can't be watched, such as one removed since the
    /// manifest was read, is skipped with a warning.
    /// </summary>
    internal static List<FileSystemWatcher> WatchStylesheets(IEnumerable<string> roots, Action changed)
    {
        var watchers = new List<FileSystemWatcher>();
        foreach (var root in roots)
        {
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(root, "*.css")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
                };
                watcher.Changed += OnChanged;
                watcher.Created += OnChanged;
                watcher.Renamed += OnChanged;
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                watcher?.Dispose();
                Console.WriteLine($"[Hermes] Warning: CSS changes in {root} will not reload the page ({ex.GetType().Name}).");
            }
        }

        return watchers;

        void OnChanged(object sender, FileSystemEventArgs e) => changed();
    }

    /// <summary>
    /// The files to serve and the folders whose stylesheets to watch: the manifest's assets in front of the build
    /// output's wwwroot, or that wwwroot alone when the manifest can't be read.
    /// </summary>
    private static (IFileProvider WebRoot, IReadOnlyList<string> StylesheetRoots) LoadAssets(string wwwrootPath, string? manifestPath)
    {
        var buildOutput = Directory.Exists(wwwrootPath) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(wwwrootPath)) : null;
        IFileProvider buildOutputFiles = buildOutput is null ? new NullFileProvider() : new PhysicalFileProvider(buildOutput);
        IReadOnlyList<string> buildOutputRoots = buildOutput is null ? [] : [buildOutput];
        if (manifestPath is null)
            return (buildOutputFiles, buildOutputRoots);

        try
        {
            var webRoot = DevServerManifest.Compose(manifestPath, buildOutputFiles);
            var roots = DevServerManifest.StylesheetRoots(manifestPath);
            return (webRoot, buildOutput is null || roots.Contains(buildOutput) ? roots : [.. roots, buildOutput]);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Hermes] Warning: the dev server serves only the build output's wwwroot, because the static web assets manifest could not be read ({ex.GetType().Name}: {ex.Message}).");
            return (buildOutputFiles, buildOutputRoots);
        }
    }

    /// <summary>
    /// Script tag injected into the host page for CSS hot reload. On each message from /_hermes/css-reload, after a
    /// short debounce, it swaps every stylesheet link for a cache-busted copy and re-imports the scoped CSS bundles they pull in.
    /// </summary>
    private const string CssHotReloadScriptTag = """
        <script>
        (function() {
            var bundleImport = /\.bundle\.scp\.css(\?|$)/;
            var versionParameter = /([?&])v=\d+(&|$)/;
            var pending;

            function bust(href, version) {
                var stripped = href.replace(versionParameter, function(match, lead, tail) { return tail === '&' ? lead : ''; }).replace(/[?&]$/, '');
                return stripped + (stripped.indexOf('?') >= 0 ? '&' : '?') + 'v=' + version;
            }

            // A library's bundle comes in through an @import whose URL never changes, which a WebView may reuse, so it is imported under a new one
            function replaceBundleImports(sheet, version) {
                var rules;
                try { rules = sheet.cssRules; } catch (e) { return; }
                for (var i = 0; i < rules.length; i++) {
                    var rule = rules[i];
                    if (!rule.href || !bundleImport.test(rule.href) || bust(rule.href, version) === rule.href) continue;
                    var original = rule.cssText;
                    var layer = rule.layerName == null ? '' : rule.layerName === '' ? ' layer' : ' layer(' + rule.layerName + ')';
                    var media = rule.media && rule.media.mediaText ? ' ' + rule.media.mediaText : '';
                    sheet.deleteRule(i);
                    try { sheet.insertRule('@import url("' + bust(rule.href, version) + '")' + layer + media + ';', i); }
                    catch (e) { sheet.insertRule(original, i); }
                }
            }

            function refresh() {
                var version = Date.now();
                document.querySelectorAll('link[rel="stylesheet"]').forEach(function(link) {
                    var clone = link.cloneNode(true);
                    clone.href = bust(link.href, version);
                    // The refetched app bundle brings back the original import URLs, so they are replaced once it loads.
                    // WebKit fires load again when an inserted import loads, hence once.
                    clone.addEventListener('load', function() {
                        link.remove();
                        if (clone.sheet) replaceBundleImports(clone.sheet, version);
                    }, { once: true });
                    clone.addEventListener('error', function() { clone.remove(); }, { once: true });
                    link.after(clone);
                });
                Array.prototype.forEach.call(document.styleSheets, function(sheet) { replaceBundleImports(sheet, version); });
            }

            var es = new EventSource('/_hermes/css-reload');
            es.onmessage = function() {
                clearTimeout(pending);
                pending = setTimeout(refresh, 150);
            };
        })();
        </script>
        """;

    public async ValueTask DisposeAsync()
    {
        Console.WriteLine("[Hermes] Dev server stopped.");
        foreach (var watcher in _cssWatchers)
            watcher.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
