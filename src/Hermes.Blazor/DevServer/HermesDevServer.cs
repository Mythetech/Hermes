// Copyright (c) Mythetech. Licensed under the MIT License.
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.StaticFiles;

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
    /// Creates and starts the internal dev server.
    /// </summary>
    /// <param name="hostPage">The host page's path in the web root.</param>
    /// <param name="wwwrootPath">The build output's wwwroot, served for any path the manifest does not map.</param>
    /// <param name="requestHandlers">Handlers for the paths the app mapped with <c>MapRequestHandler</c>.</param>
    /// <param name="manifestPath">The static web assets runtime manifest to serve; the app's own when null.</param>
    internal static async Task<HermesDevServer> StartAsync(
        string hostPage,
        string wwwrootPath,
        HermesRequestHandlers? requestHandlers = null,
        string? manifestPath = null)
    {
        manifestPath ??= DevServerManifest.Find();

        const int MaxRetries = 3;
        Exception? lastException = null;

        for (int attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                return await TryStartAsync(hostPage, wwwrootPath, requestHandlers, manifestPath);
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
        string wwwrootPath,
        HermesRequestHandlers? requestHandlers,
        string? manifestPath)
    {
        var stylesheetRoots = StylesheetRoots(wwwrootPath, manifestPath).ToList();

        // The web root is fixed when the builder is created, and ASP.NET Core creates a missing one, so it is
        // given only when it exists; the content root keeps the working directory's wwwroot out of it.
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Directory.Exists(wwwrootPath) ? wwwrootPath : null,
        });

        // ASP.NET Core's own loader puts every asset the runtime manifest maps in front of the web root.
        if (manifestPath is not null)
        {
            builder.Configuration[WebHostDefaults.StaticWebAssetsKey] = manifestPath;
            StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);
        }

        var webRoot = builder.Environment.WebRootFileProvider;
        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");

        // Track SSE clients for CSS reload notifications
        var sseClients = new List<TaskCompletionSource<bool>>();
        var sseLock = new object();
        long cssVersion = 0;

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

            while (!ctx.RequestAborted.IsCancellationRequested)
            {
                var tcs = new TaskCompletionSource<bool>();
                lock (sseLock) { sseClients.Add(tcs); }

                try
                {
                    await tcs.Task.WaitAsync(ctx.RequestAborted);
                    await ctx.Response.WriteAsync($"data: reload\n\n", ctx.RequestAborted);
                    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                }
                catch (OperationCanceledException) { break; }
                finally
                {
                    lock (sseLock) { sseClients.Remove(tcs); }
                }
            }
        });

        await app.StartAsync();

        var address = app.Urls.FirstOrDefault()
            ?? throw new InvalidOperationException("Dev server did not bind to any address.");

        void OnCssChanged(object sender, FileSystemEventArgs e)
        {
            Interlocked.Increment(ref cssVersion);
            List<TaskCompletionSource<bool>> clients;
            lock (sseLock)
            {
                clients = new List<TaskCompletionSource<bool>>(sseClients);
                sseClients.Clear();
            }
            foreach (var tcs in clients)
            {
                tcs.TrySetResult(true);
            }
        }

        // Watch every folder a stylesheet is served from, so a rebuilt scoped CSS bundle reloads the page too
        var watchers = new List<FileSystemWatcher>();
        foreach (var root in stylesheetRoots)
        {
            var watcher = new FileSystemWatcher(root, "*.css")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
            };
            watcher.Changed += OnCssChanged;
            watcher.Created += OnCssChanged;
            watcher.Renamed += OnCssChanged;

            try
            {
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                watcher.Dispose();
                Console.WriteLine($"[Hermes] Warning: CSS changes in {root} will not reload the page ({ex.GetType().Name}).");
            }
        }

        var server = new HermesDevServer(app, watchers)
        {
            BaseUrl = address
        };

        Console.WriteLine($"[Hermes] Dev mode detected (dotnet watch). Starting internal dev server on {address}");
        Console.WriteLine("[Hermes] Hot reload is active. Edit .razor, .cs, or .css files and changes will apply automatically.");

        return server;
    }

    /// <summary>
    /// The folders whose stylesheets the page can load: the manifest's stylesheet roots and the build output's wwwroot.
    /// </summary>
    private static IEnumerable<string> StylesheetRoots(string wwwrootPath, string? manifestPath)
    {
        var roots = manifestPath is null ? [] : DevServerManifest.StylesheetRoots(manifestPath);
        if (!Directory.Exists(wwwrootPath))
            return roots;

        var fallback = Path.TrimEndingDirectorySeparator(Path.GetFullPath(wwwrootPath));
        return roots.Contains(fallback) ? roots : roots.Append(fallback);
    }

    /// <summary>
    /// Script tag injected into the host page to enable CSS hot reload via SSE.
    /// Connects to the /_hermes/css-reload SSE endpoint and cache-busts all
    /// stylesheet hrefs when a CSS file change is detected.
    /// </summary>
    private const string CssHotReloadScriptTag = """
        <script>
        (function() {
            var es = new EventSource('/_hermes/css-reload');
            es.onmessage = function() {
                document.querySelectorAll('link[rel="stylesheet"]').forEach(function(link) {
                    var url = new URL(link.href);
                    url.searchParams.set('_hr', Date.now());
                    link.href = url.toString();
                });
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
