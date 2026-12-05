// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Blazor.DevServer;
using Xunit;

namespace Hermes.Tests;

/// <summary>
/// The signal the hot reload dev server's reload streams wait on for stylesheet changes.
/// </summary>
public sealed class CssChangeSignalTests
{
    [Fact]
    public async Task Signal_KeepsAChangeMadeWhileTheLastOneIsBeingSent()
    {
        var signal = new CssChangeSignal();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var first = signal.WaitForChangeAsync(signal.Version, timeout.Token);
        signal.Notify();
        var sent = await first;
        signal.Notify();
        var second = signal.WaitForChangeAsync(sent, timeout.Token);

        Assert.True(second.IsCompleted);
        Assert.Equal(sent + 1, await second);
    }

    [Fact]
    public async Task Signal_WakesAWaiterOnceForABurstOfChanges()
    {
        var signal = new CssChangeSignal();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var start = signal.Version;

        signal.Notify();
        signal.Notify();
        signal.Notify();
        var sent = await signal.WaitForChangeAsync(start, timeout.Token);

        Assert.Equal(start + 3, sent);
        Assert.False(signal.WaitForChangeAsync(sent, timeout.Token).IsCompleted);
    }

    [Fact]
    public async Task Signal_DoesNotRunAWaitersContinuationOnTheNotifyingThread()
    {
        var signal = new CssChangeSignal();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var release = new ManualResetEventSlim();

        var blocked = signal.WaitForChangeAsync(signal.Version, timeout.Token).ContinueWith(
            _ => release.Wait(TimeSpan.FromSeconds(10)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        var notify = Task.Factory.StartNew(signal.Notify, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var returned = await Task.WhenAny(notify, Task.Delay(TimeSpan.FromSeconds(5))) == notify;
        release.Set();
        await notify;
        await blocked;

        Assert.True(returned);
    }

    [Fact]
    public async Task Signal_StopsWaitingWhenCancelled()
    {
        var signal = new CssChangeSignal();
        using var cancel = new CancellationTokenSource();

        var wait = signal.WaitForChangeAsync(signal.Version, cancel.Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }
}
