// Copyright (c) Mythetech. Licensed under the MIT License.
namespace Hermes.Blazor.DevServer;

/// <summary>
/// Counts stylesheet changes and wakes the reload streams waiting for one.
/// </summary>
internal sealed class CssChangeSignal
{
    private readonly object _lock = new();
    private TaskCompletionSource<long>? _waiting;
    private long _version;

    /// <summary>
    /// The number of changes so far.
    /// </summary>
    internal long Version
    {
        get
        {
            lock (_lock)
                return _version;
        }
    }

    /// <summary>
    /// Records a change and wakes every waiter, whose continuations run on the thread pool rather than the caller's thread.
    /// </summary>
    internal void Notify()
    {
        TaskCompletionSource<long>? waiting;
        long version;
        lock (_lock)
        {
            version = ++_version;
            waiting = _waiting;
            _waiting = null;
        }

        waiting?.TrySetResult(version);
    }

    /// <summary>
    /// Waits for a version newer than <paramref name="seen"/> and returns it, at once when there already is one.
    /// </summary>
    internal Task<long> WaitForChangeAsync(long seen, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_version != seen)
                return Task.FromResult(_version);

            _waiting ??= new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _waiting.Task.WaitAsync(cancellationToken);
        }
    }
}
