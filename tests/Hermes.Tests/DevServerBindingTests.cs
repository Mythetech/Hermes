// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Net;
using System.Net.Sockets;
using Hermes.Blazor.DevServer;
using Xunit;

namespace Hermes.Tests;

/// <summary>
/// These tests set process environment variables, which every host builder in the process reads.
/// </summary>
[CollectionDefinition(nameof(ProcessEnvironmentCollection), DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
}

/// <summary>
/// The hot reload dev server binds to a loopback port of its own, whatever the app's configuration says.
/// </summary>
[Collection(nameof(ProcessEnvironmentCollection))]
public sealed class DevServerBindingTests : IDisposable
{
    private readonly DirectoryInfo _wwwroot = Directory.CreateTempSubdirectory("hermes-devserver-binding-");

    public void Dispose() => _wwwroot.Delete(recursive: true);

    [Fact]
    public async Task DevServer_IgnoresKestrelEndpointsAndAllowedHostsInConfiguration()
    {
        File.WriteAllText(Path.Combine(_wwwroot.FullName, "index.html"), "<html><body>binding host page</body></html>");
        var configuredPort = FreePort();

        using var endpoint = new EnvironmentVariable("Kestrel__Endpoints__Http__Url", $"http://127.0.0.1:{configuredPort}");
        using var allowedHosts = new EnvironmentVariable("AllowedHosts", "example.com");
        await using var server = await HermesDevServer.StartAsync("index.html", _wwwroot.FullName);
        var address = new Uri(server.BaseUrl);
        using var http = new HttpClient { BaseAddress = address };
        using var response = await http.GetAsync("/");

        Assert.Equal("127.0.0.1", address.Host);
        Assert.NotEqual(configuredPort, address.Port);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("binding host page", await response.Content.ReadAsStringAsync());
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class EnvironmentVariable : IDisposable
    {
        private readonly string _name;
        private readonly string? _previous;

        public EnvironmentVariable(string name, string value)
        {
            _name = name;
            _previous = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _previous);
    }
}
