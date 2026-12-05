// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Net;
using System.Net.Sockets;
using Hermes.Blazor.DevServer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Hermes.Tests;

/// <summary>
/// The hot reload dev server logs under the app's Logging configuration, the only configuration it is handed.
/// </summary>
public sealed class DevServerLoggingTests : IDisposable
{
    private readonly DirectoryInfo _wwwroot = Directory.CreateTempSubdirectory("hermes-devserver-logging-");

    public DevServerLoggingTests() =>
        File.WriteAllText(Path.Combine(_wwwroot.FullName, "index.html"), "<html><body>logging host page</body></html>");

    public void Dispose() => _wwwroot.Delete(recursive: true);

    [Fact]
    public async Task DevServer_AppliesTheAppsLoggingSectionAndNothingElseFromItsConfiguration()
    {
        var configuredPort = FreePort();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Logging:LogLevel:Default"] = "Information",
                ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning",
                ["Logging:LogLevel:Hermes.Quiet"] = "Error",
                ["Kestrel:Endpoints:Http:Url"] = $"http://127.0.0.1:{configuredPort}",
                ["AllowedHosts"] = "example.com",
            })
            .Build();

        await using var server = await HermesDevServer.StartAsync("index.html", _wwwroot.FullName, logging: configuration.GetSection("Logging"));
        var loggers = server.Services.GetRequiredService<ILoggerFactory>();
        var address = new Uri(server.BaseUrl);
        using var http = new HttpClient { BaseAddress = address };
        using var response = await http.GetAsync("/");

        Assert.False(loggers.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics").IsEnabled(LogLevel.Information));
        Assert.True(loggers.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics").IsEnabled(LogLevel.Warning));
        Assert.False(loggers.CreateLogger("Hermes.Quiet").IsEnabled(LogLevel.Warning));
        Assert.True(loggers.CreateLogger("Hermes.Other").IsEnabled(LogLevel.Information));
        Assert.NotEqual(configuredPort, address.Port);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task DevServer_FollowsTheAppsLoggingSectionWhenItReloads()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning" })
            .Build();

        await using var server = await HermesDevServer.StartAsync("index.html", _wwwroot.FullName, logging: configuration.GetSection("Logging"));
        var requests = server.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics");
        var enabledBefore = requests.IsEnabled(LogLevel.Information);
        configuration["Logging:LogLevel:Microsoft.AspNetCore"] = "Information";
        configuration.Reload();

        Assert.False(enabledBefore);
        Assert.True(requests.IsEnabled(LogLevel.Information));
    }

    /// <summary>
    /// A console lifetime would swallow Ctrl+C and announce the dev server's environment and content root as the app's.
    /// </summary>
    [Fact]
    public async Task DevServer_LeavesSignalsAndHostingStatusMessagesToTheApp()
    {
        await using var server = await HermesDevServer.StartAsync("index.html", _wwwroot.FullName);

        Assert.IsNotType<ConsoleLifetime>(server.Services.GetRequiredService<IHostLifetime>());
    }

    /// <summary>
    /// Kestrel's "Now listening on" names the dev server's port, which reads as the app's, whatever the app's levels say.
    /// </summary>
    [Fact]
    public async Task DevServer_DoesNotLogItsOwnListeningAddress()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Logging:LogLevel:Microsoft.Hosting.Lifetime"] = "Information",
                ["Logging:Console:LogLevel:Microsoft.Hosting.Lifetime"] = "Information",
            })
            .Build();

        await using var server = await HermesDevServer.StartAsync("index.html", _wwwroot.FullName, logging: configuration.GetSection("Logging"));
        var loggers = server.Services.GetRequiredService<ILoggerFactory>();

        Assert.False(loggers.CreateLogger("Microsoft.Hosting.Lifetime").IsEnabled(LogLevel.Critical));
        Assert.True(loggers.CreateLogger("Microsoft.Hosting.Other").IsEnabled(LogLevel.Information));
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
