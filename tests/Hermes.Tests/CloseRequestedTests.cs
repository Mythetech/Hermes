// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Testing;
using Xunit;

namespace Hermes.Tests;

public class CloseRequestedTests
{
    [Fact]
    public void Close_WithNoHandler_Proceeds()
    {
        using var testWindow = new TestableHermesWindow()
            .SetTitle("Test");

        testWindow.Show();
        testWindow.Close();

        Assert.True(testWindow.Backend.IsClosed);
    }

    [Fact]
    public void Close_WithHandlerReturningTrue_Proceeds()
    {
        using var testWindow = new TestableHermesWindow()
            .SetTitle("Test")
            .OnCloseRequested(() => Task.FromResult(true));

        testWindow.Show();
        testWindow.Close();

        Assert.True(testWindow.Backend.IsClosed);
    }

    [Fact]
    public void Close_WithHandlerReturningFalse_Cancels()
    {
        using var testWindow = new TestableHermesWindow()
            .SetTitle("Test")
            .OnCloseRequested(() => Task.FromResult(false));

        testWindow.Show();
        testWindow.Close();

        Assert.False(testWindow.Backend.IsClosed);
    }

    [Fact]
    public void Close_WithThrowingHandler_ProceedsAndLogs()
    {
        using var testWindow = new TestableHermesWindow()
            .SetTitle("Test")
            .OnCloseRequested(() => throw new InvalidOperationException("test error"));

        testWindow.Show();
        testWindow.Close();

        Assert.True(testWindow.Backend.IsClosed);
    }

    [Fact]
    public void Close_BypassFlag_DoesNotReFireHandler()
    {
        var callCount = 0;
        using var testWindow = new TestableHermesWindow()
            .SetTitle("Test")
            .OnCloseRequested(() =>
            {
                callCount++;
                return Task.FromResult(true);
            });

        testWindow.Show();
        testWindow.Close();

        Assert.Equal(1, callCount);
    }

    [Fact]
    public void Close_AfterCancel_HandlerFiresAgain()
    {
        var callCount = 0;
        var allowClose = false;

        using var testWindow = new TestableHermesWindow()
            .SetTitle("Test")
            .OnCloseRequested(() =>
            {
                callCount++;
                return Task.FromResult(allowClose);
            });

        testWindow.Show();

        testWindow.Close();
        Assert.Equal(1, callCount);
        Assert.False(testWindow.Backend.IsClosed);

        allowClose = true;
        testWindow.Close();
        Assert.Equal(2, callCount);
        Assert.True(testWindow.Backend.IsClosed);
    }

    [Fact]
    public void Close_ReplacingHandler_UsesNewHandler()
    {
        using var testWindow = new TestableHermesWindow()
            .SetTitle("Test")
            .OnCloseRequested(() => Task.FromResult(false));

        testWindow.Show();
        testWindow.Close();
        Assert.False(testWindow.Backend.IsClosed);

        testWindow.Window.OnCloseRequested(() => Task.FromResult(true));

        testWindow.Close();
        Assert.True(testWindow.Backend.IsClosed);
    }

    [Fact]
    public void Close_WhileTheHandlerIsStillAsking_DoesNotAskAgain()
    {
        var callCount = 0;
        var answer = new TaskCompletionSource<bool>();
        using var testWindow = new TestableHermesWindow()
            .SetTitle("Test")
            .OnCloseRequested(() =>
            {
                callCount++;
                return answer.Task;
            });

        testWindow.Show();
        testWindow.Close();
        testWindow.Close();

        Assert.Equal(1, callCount);
        Assert.False(testWindow.Backend.IsClosed);
    }

    [Fact]
    public void Close_WithNewHandler_AsksItWhenTheOldOneNeverAnswered()
    {
        using var testWindow = new TestableHermesWindow()
            .SetTitle("Test")
            .OnCloseRequested(() => new TaskCompletionSource<bool>().Task);

        testWindow.Show();
        testWindow.Close();
        testWindow.Window.OnCloseRequested(() => Task.FromResult(true));
        testWindow.Close();

        Assert.True(testWindow.Backend.IsClosed);
    }
}
