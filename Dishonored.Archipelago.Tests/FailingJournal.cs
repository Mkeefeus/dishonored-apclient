namespace Dishonored.Archipelago.Tests;

/// <summary>
/// A real <see cref="ReplayJournal"/> that can fail one chosen update while the others still write the file. Holding the
/// file open fails every write at once; this fails only the write of one phase.
/// </summary>
internal sealed class FailingJournal(IReplayJournal inner) : IReplayJournal
{
    private readonly Dictionary<ReplayPhase, Queue<Exception>> _failures = [];

    /// <summary>
    /// Makes the next update that writes a record in <paramref name="phase"/> throw <paramref name="exception"/> without
    /// writing anything, as the real journal does when its file cannot be written.
    /// </summary>
    public void FailNextUpdateTo(ReplayPhase phase, Exception exception)
    {
        if (!_failures.TryGetValue(phase, out Queue<Exception>? queue))
        {
            queue = new Queue<Exception>();
            _failures[phase] = queue;
        }
        queue.Enqueue(exception);
    }

    public void AddReplayRecord(ReplayRecord record) => inner.AddReplayRecord(record);

    public void UpdateReplayRecord(ReplayRecord record)
    {
        if (
            _failures.TryGetValue(record.CurrentPhase, out Queue<Exception>? queue)
            && queue.TryDequeue(out Exception? e)
        )
        {
            throw e;
        }
        inner.UpdateReplayRecord(record);
    }

    public ReplayMarkerMatch? GetRecordFromMarker(Guid marker) => inner.GetRecordFromMarker(marker);
}
