namespace Dishonored.Archipelago.Tests;

/// <summary>
/// A synchronization context that only queues: code awaiting under it resumes when a test calls
/// <see cref="RunPending"/>, on the test's own thread. Together with a fake clock this makes waits deterministic.
/// </summary>
internal sealed class ManualSynchronizationContext : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _pending = [];

    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_pending)
        {
            _pending.Enqueue((d, state));
        }
    }

    public override void Send(SendOrPostCallback d, object? state) =>
        throw new NotSupportedException("Fake: nothing in these tests should block on the context.");

    /// <summary>Runs <paramref name="start"/> under this context, so the awaits inside it come back here.</summary>
    public T Run<T>(Func<T> start)
    {
        SynchronizationContext? saved = Current;
        SetSynchronizationContext(this);
        try
        {
            return start();
        }
        finally
        {
            SetSynchronizationContext(saved);
        }
    }

    /// <summary>Runs queued continuations, and any they queue in turn, until none are left.</summary>
    public void RunPending()
    {
        while (TryDequeue(out (SendOrPostCallback Callback, object? State) next))
        {
            Run(() =>
            {
                next.Callback(next.State);
                return true;
            });
        }
    }

    private bool TryDequeue(out (SendOrPostCallback Callback, object? State) next)
    {
        lock (_pending)
        {
            return _pending.TryDequeue(out next);
        }
    }
}
