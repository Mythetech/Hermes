// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Blazor;
using Hermes.Testing;
using Hermes.Web;
using Xunit;

namespace Hermes.Tests.Web;

public class ConfigureWindowTests
{
    [Fact]
    public void Blazor_ConfigureWindow_KeepsEarlierCalls()
    {
        var backend = new RecordingWindowBackend();
        var builder = HermesBlazorAppBuilder.CreateSlimBuilder();
        builder.ConfigureWindow(options => options.Title = "First");
        builder.ConfigureWindow(options => options.Width = 640);

        RunBlazor(builder, backend);

        Assert.Equal("First", backend.InitialOptions!.Title);
        Assert.Equal(640, backend.InitialOptions.Width);
    }

    [Fact]
    public void Blazor_ConfigureWindow_LaterCallOverridesWhatItSets()
    {
        var backend = new RecordingWindowBackend();
        var builder = HermesBlazorAppBuilder.CreateSlimBuilder();
        builder.ConfigureWindow(options => options.Title = "First");
        builder.ConfigureWindow(options => options.Title = "Second");

        RunBlazor(builder, backend);

        Assert.Equal("Second", backend.InitialOptions!.Title);
    }

    [Fact]
    public void Blazor_UseProductionDefaults_WinsOverALaterConfigureWindow()
    {
        var backend = new RecordingWindowBackend();
        var builder = HermesBlazorAppBuilder.CreateSlimBuilder();
        builder.UseProductionDefaults();
        builder.ConfigureWindow(options =>
        {
            options.DevToolsEnabled = true;
            options.ContextMenuEnabled = true;
        });

        RunBlazor(builder, backend);

        Assert.False(backend.InitialOptions!.DevToolsEnabled);
        Assert.False(backend.InitialOptions.ContextMenuEnabled);
    }

    [Fact]
    public void Blazor_UseProductionDefaults_AppliesWithoutConfigureWindow()
    {
        var backend = new RecordingWindowBackend();
        var builder = HermesBlazorAppBuilder.CreateSlimBuilder();
        builder.UseProductionDefaults();

        RunBlazor(builder, backend);

        Assert.False(backend.InitialOptions!.ContextMenuEnabled);
    }

    [Fact]
    public async Task Web_ConfigureWindow_KeepsEarlierCalls()
    {
        var backend = new RecordingWindowBackend();
        var builder = HermesWebAppBuilder.CreateSlimBuilder(["--environment", "Production"]);
        builder.ConfigureWindow(options => options.Title = "First");
        builder.ConfigureWindow(options => options.Width = 640);

        var app = HermesWebAppBuilder.BuildForTest(builder, backend);
        WebAppRunner.Run(app);

        Assert.Equal("First", backend.InitialOptions!.Title);
        Assert.Equal(640, backend.InitialOptions.Width);
        await app.DisposeAsync();
    }

    private static void RunBlazor(HermesBlazorAppBuilder builder, RecordingWindowBackend backend)
    {
        builder.ForceDevServer(false);

        // Build and Run install the Hermes synchronization context on this thread; put the test's back.
        var previous = SynchronizationContext.Current;
        try
        {
            var app = HermesBlazorAppBuilder.BuildForTest(builder, backend);
            app.Run();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}
