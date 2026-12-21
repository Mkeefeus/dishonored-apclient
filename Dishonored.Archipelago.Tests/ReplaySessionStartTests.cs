using Dishonored.Modding;
using Dishonored.Modding.Bridge;
using Newtonsoft.Json.Linq;

namespace Dishonored.Archipelago.Tests;

/// <summary>
/// <see cref="ReplaySession.StartReplayAsync"/>, one test per row of the start flow's failure table. The journal only
/// writes its file when a record is added, so "no file" means "no record".
/// </summary>
public sealed class ReplaySessionStartTests : IDisposable
{
    private readonly TestFiles _files = new();
    private readonly FakeReplayGame _game = new();
    private readonly ReplayJournal _journal;
    private readonly GrantedPositions _positions;
    private readonly ReplaySession _session;

    public ReplaySessionStartTests()
    {
        _journal = _files.LoadJournal();
        _positions = _files.LoadHistory();
        _session = new ReplaySession(_game, _journal, _positions);
    }

    public void Dispose() => _files.Dispose();

    [Fact]
    public async Task A_failed_marker_read_stops_before_anything_is_written()
    {
        Guid hubMarker = StandAtBedWithOneItem();
        _game.FailNext(nameof(IReplayGame.ReadMarkerAsync), new BridgeException("no answer"));

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        Assert.False(File.Exists(_files.JournalPath));
        Assert.Equal(hubMarker, _game.Marker);
        Assert.Equal([nameof(IReplayGame.ReadMarkerAsync)], _game.Calls);
    }

    [Fact]
    public async Task A_marker_the_history_does_not_know_stops_before_anything_is_written()
    {
        Guid foreign = Guid.NewGuid();
        _game.Marker = foreign;

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        Assert.False(File.Exists(_files.JournalPath));
        Assert.Equal(foreign, _game.Marker);
        Assert.Equal([nameof(IReplayGame.ReadMarkerAsync)], _game.Calls);
    }

    [Fact]
    public async Task A_failed_journal_write_stops_with_the_game_untouched()
    {
        Guid hubMarker = StandAtBedWithOneItem();

        // Holding the journal's temporary file open makes its save fail.
        Directory.CreateDirectory(Path.GetDirectoryName(_files.JournalPath)!);
        bool started;
        using (new FileStream(_files.JournalPath + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            started = await _session.StartReplayAsync(Mission.Bridge);
        }

        Assert.False(started);
        Assert.False(File.Exists(_files.JournalPath));
        Assert.Equal(hubMarker, _game.Marker);
        Assert.Equal([nameof(IReplayGame.ReadMarkerAsync)], _game.Calls);
    }

    [Fact]
    public async Task A_known_marker_gets_a_record_written()
    {
        StandAtBedWithOneItem();

        await _session.StartReplayAsync(Mission.Bridge);

        Assert.True(File.Exists(_files.JournalPath));
        Assert.Contains("\"Bridge\"", File.ReadAllText(_files.JournalPath));
    }

    [Fact]
    public async Task No_marker_counts_as_a_save_with_no_items_and_gets_a_record_written()
    {
        _game.Marker = null;

        await _session.StartReplayAsync(Mission.Bridge);

        Assert.True(File.Exists(_files.JournalPath));
    }

    // Row 2a: the item history cannot be written, so the game must not be told about the return marker.
    [Fact]
    public async Task A_failed_history_write_stops_with_the_game_untouched()
    {
        Guid hubMarker = StandAtBedWithOneItem();

        bool started;
        using (HoldOpen(_files.HistoryPath))
        {
            started = await _session.StartReplayAsync(Mission.Bridge);
        }

        Assert.False(started);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionSelected, record.CurrentPhase);
        Assert.False(_files.LoadHistory().Knows(record.ReturnMarker));
        Assert.Equal(hubMarker, _game.Marker);
        Assert.Equal([nameof(IReplayGame.ReadMarkerAsync)], _game.Calls);
    }

    // Row 2b: the game did not answer. Nothing to clean up.
    [Fact]
    public async Task A_failed_marker_update_stops_without_cleanup()
    {
        Guid hubMarker = StandAtBedWithOneItem();
        _game.FailNext(nameof(IReplayGame.UpdateMarkerGuidAsync), new BridgeException("no answer"));

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        Assert.Equal(ReplayPhase.MissionSelected, RecordOnDisk().CurrentPhase);
        Assert.Equal(hubMarker, _game.Marker);
        Assert.DoesNotContain(nameof(IReplayGame.CreateReturnSaveAsync), _game.Calls);
    }

    // Row 2b: the item worker branched the marker between the read and the update, so the compare-and-swap refuses.
    [Fact]
    public async Task A_marker_changed_before_the_update_stops_without_cleanup()
    {
        StandAtBedWithOneItem();
        Guid? workerMarker = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.UpdateMarkerGuidAsync))
            {
                workerMarker = _positions.Branch(_game.Marker, 2);
                _game.Marker = workerMarker;
            }
        };

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        Assert.Equal(ReplayPhase.MissionSelected, RecordOnDisk().CurrentPhase);
        Assert.Equal(workerMarker, _game.Marker);
        Assert.DoesNotContain(nameof(IReplayGame.CreateReturnSaveAsync), _game.Calls);
    }

    // Row 2c: the game refused saves until the timeout. The record is marked Abandoned.
    [Fact]
    public async Task A_refused_return_save_marks_the_record_abandoned()
    {
        StandAtBedWithOneItem();
        _game.FailNext(nameof(IReplayGame.CreateReturnSaveAsync), new ReturnSaveException("refused"));

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.Abandoned, record.CurrentPhase);
        Assert.Equal(record.ReturnMarker, _game.Marker);
        Assert.Empty(_game.Slots);
    }

    // Row 2c: the item worker branched the Return marker while the session waited for the save.
    [Fact]
    public async Task A_marker_changed_before_the_return_save_marks_the_record_abandoned()
    {
        StandAtBedWithOneItem();
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.CreateReturnSaveAsync))
            {
                _game.Marker = _positions.Branch(_game.Marker, 2);
            }
        };

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        Assert.Equal(ReplayPhase.Abandoned, RecordOnDisk().CurrentPhase);
        Assert.Empty(_game.Slots);
    }

    // Row 2c with a failing cleanup: marking Abandoned is best effort, so the start still ends with false, not a throw.
    // The record stays MissionSelected for recovery to handle.
    [Fact]
    public async Task A_failed_abandon_write_still_returns_false()
    {
        StandAtBedWithOneItem();
        _game.FailNext(nameof(IReplayGame.CreateReturnSaveAsync), new ReturnSaveException("refused"));
        FileStream? held = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.CreateReturnSaveAsync))
            {
                held = HoldOpen(_files.JournalPath);
            }
        };

        bool started;
        try
        {
            started = await _session.StartReplayAsync(Mission.Bridge);
        }
        finally
        {
            held?.Dispose();
        }

        Assert.False(started);
        Assert.Equal(ReplayPhase.MissionSelected, RecordOnDisk().CurrentPhase);
    }

    // Row 3: the journal cannot be written, so neither the history nor the game hears of a Replay marker. The abandon
    // write fails too (the same file is held), so the record stays MissionSelected for recovery.
    [Fact]
    public async Task A_failed_in_progress_write_leaves_the_game_on_the_return_marker()
    {
        StandAtBedWithOneItem();
        FileStream? held = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.CreateReturnSaveAsync))
            {
                held = HoldOpen(_files.JournalPath);
            }
        };

        bool started;
        try
        {
            started = await _session.StartReplayAsync(Mission.Bridge);
        }
        finally
        {
            held?.Dispose();
        }

        Assert.False(started);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionSelected, record.CurrentPhase);
        Assert.Empty(record.ReplayMarkers);
        Assert.Equal(record.ReturnMarker, _game.Marker);
        Assert.Equal(1, _game.CallCount(nameof(IReplayGame.UpdateMarkerGuidAsync)));
    }

    // Row 4a: the history cannot be written. The journal already names the Replay marker, so the record is marked
    // Abandoned with it, and the game stays on Return.
    [Fact]
    public async Task A_failed_replay_history_write_marks_the_record_abandoned()
    {
        StandAtBedWithOneItem();
        FileStream? held = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.CreateReturnSaveAsync))
            {
                held = HoldOpen(_files.HistoryPath);
            }
        };

        bool started;
        try
        {
            started = await _session.StartReplayAsync(Mission.Bridge);
        }
        finally
        {
            held?.Dispose();
        }

        Assert.False(started);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.Abandoned, record.CurrentPhase);
        Guid replayMarker = Assert.Single(record.ReplayMarkers);
        Assert.False(_files.LoadHistory().Knows(replayMarker));
        Assert.Equal(record.ReturnMarker, _game.Marker);
        Assert.Equal(1, _game.CallCount(nameof(IReplayGame.UpdateMarkerGuidAsync)));
    }

    // Row 4b: the game did not answer the second marker update. The record is marked Abandoned.
    [Fact]
    public async Task A_failed_replay_marker_update_marks_the_record_abandoned()
    {
        StandAtBedWithOneItem();
        _game.BeforeCall = member =>
        {
            // Queued after the first update (2b) has gone through, so only the second one (4b) fails.
            if (member == nameof(IReplayGame.CreateReturnSaveAsync))
            {
                _game.FailNext(nameof(IReplayGame.UpdateMarkerGuidAsync), new BridgeException("no answer"));
            }
        };

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.Abandoned, record.CurrentPhase);
        Assert.Single(record.ReplayMarkers);
        Assert.Equal(record.ReturnMarker, _game.Marker);
        Assert.DoesNotContain(nameof(IReplayGame.StartMissionAsync), _game.Calls);
    }

    // Row 4b: the item worker branched the Return marker before the swap to Replay, so the compare-and-swap refuses.
    [Fact]
    public async Task A_marker_changed_before_the_replay_update_marks_the_record_abandoned()
    {
        StandAtBedWithOneItem();
        Guid? workerMarker = null;
        _game.BeforeCall = member =>
        {
            // The call is listed before this hook runs, so a count of 2 is the second update (4b).
            if (member == nameof(IReplayGame.UpdateMarkerGuidAsync) && _game.CallCount(member) == 2)
            {
                workerMarker = _positions.Branch(_game.Marker, 2);
                _game.Marker = workerMarker;
            }
        };

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        Assert.Equal(ReplayPhase.Abandoned, RecordOnDisk().CurrentPhase);
        Assert.Equal(workerMarker, _game.Marker);
        Assert.DoesNotContain(nameof(IReplayGame.StartMissionAsync), _game.Calls);
    }

    // Past row 4b: the return save holds Return, while the journal, the history and the game all agree on one Replay
    // marker whose items are a copy of Return's.
    [Fact]
    public async Task A_successful_start_moves_the_game_to_the_replay_marker()
    {
        StandAtBedWithOneItem();

        await _session.StartReplayAsync(Mission.Bridge);

        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Guid replayMarker = Assert.Single(record.ReplayMarkers);
        Assert.Equal(record.ReturnMarker, _game.Slots[record.ReturnSlot].Marker);
        Assert.Equal(replayMarker, _game.Marker);
        GrantedPositions history = _files.LoadHistory();
        Assert.True(history.MarkerContains(record.ReturnMarker, 1));
        Assert.True(history.MarkerContains(replayMarker, 1));
        Assert.Equal(
            [
                nameof(IReplayGame.ReadMarkerAsync),
                nameof(IReplayGame.UpdateMarkerGuidAsync),
                nameof(IReplayGame.CreateReturnSaveAsync),
                nameof(IReplayGame.UpdateMarkerGuidAsync),
            ],
            _game.Calls.Take(4)
        );
    }

    // Puts the game on a marker the item history knows, as a save that has received one item.
    private Guid StandAtBedWithOneItem()
    {
        Guid hubMarker = _positions.Branch(null, 1);
        _game.Marker = hubMarker;
        return hubMarker;
    }

    // Holding a file's temporary twin open makes the next save of that file fail with an IOException.
    private static FileStream HoldOpen(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None);
    }

    // The one record in the journal file, read back from disk rather than from the session's journal in memory.
    private ReplayRecord RecordOnDisk()
    {
        JObject journal = JObject.Parse(File.ReadAllText(_files.JournalPath));
        return journal["records"]!.Single().ToObject<ReplayRecord>()!;
    }
}
