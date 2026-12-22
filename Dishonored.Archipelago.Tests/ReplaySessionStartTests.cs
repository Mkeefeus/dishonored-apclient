using Dishonored.Modding;
using Dishonored.Modding.Bridge;
using Microsoft.Extensions.Time.Testing;
using Newtonsoft.Json.Linq;

namespace Dishonored.Archipelago.Tests;

/// <summary>
/// <see cref="ReplaySession.StartReplayAsync"/>, one test per row of the start flow's failure table. The journal only
/// writes its file when a record is added, so "no file" means "no record". The clock is fake: it stands still until a
/// test advances it, so retry waits take no real time.
/// </summary>
public sealed class ReplaySessionStartTests : IDisposable
{
    private const int ReturnSlot = 99;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    private readonly TestFiles _files = new();
    private readonly FakeReplayGame _game = new();
    private readonly FakeTimeProvider _clock = new();
    private readonly ManualSynchronizationContext _context = new();
    private readonly FailingJournal _journal;
    private readonly GrantedPositions _positions;
    private readonly ReplaySession _session;

    public ReplaySessionStartTests()
    {
        _journal = new FailingJournal(_files.LoadJournal());
        _positions = _files.LoadHistory();
        _session = new ReplaySession(_game, _journal, _positions, _clock);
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

    // Row 1: the journal cannot be written, so nothing else may hear of a Return marker: the item history keeps only the
    // hub marker and the game is not asked to change.
    [Fact]
    public async Task A_failed_journal_write_stops_with_the_history_and_game_untouched()
    {
        Guid hubMarker = StandAtBedWithOneItem();

        bool started;
        using (TestFiles.HoldOpen(_files.JournalPath))
        {
            started = await _session.StartReplayAsync(Mission.Bridge);
        }

        Assert.False(started);
        Assert.False(File.Exists(_files.JournalPath));
        Assert.Equal([hubMarker], _files.HistoryMarkersOnDisk());
        Assert.Equal(hubMarker, _game.Marker);
        Assert.Equal([nameof(IReplayGame.ReadMarkerAsync)], _game.Calls);
    }

    // A save with no marker has no items. Another save's item is in the history, so copying the wrong branch would show.
    [Fact]
    public async Task No_marker_counts_as_a_save_with_no_items()
    {
        _positions.Branch(null, 1);
        _game.Marker = null;

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.True(started);
        ReplayRecord record = RecordOnDisk();
        GrantedPositions history = _files.LoadHistory();
        Assert.False(history.MarkerContains(record.ReturnMarker, 1));
        Assert.False(history.MarkerContains(Assert.Single(record.ReplayMarkers), 1));
        Assert.Equal(record.ReturnMarker, _game.Slots[ReturnSlot].Marker);
    }

    // Row 2a: the item history cannot be written, so the game must not be told about the return marker.
    [Fact]
    public async Task A_failed_history_write_stops_with_the_game_untouched()
    {
        Guid hubMarker = StandAtBedWithOneItem();

        bool started;
        using (TestFiles.HoldOpen(_files.HistoryPath))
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
                held = TestFiles.HoldOpen(_files.JournalPath);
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

    // Row 3: the in-progress write fails, so neither the history nor the game hears of a Replay marker. The abandon write
    // goes through. The abandoned record names the Replay marker, which nothing else knows: harmless, since the game can
    // never hold it.
    [Fact]
    public async Task A_failed_in_progress_write_marks_the_record_abandoned_on_the_return_marker()
    {
        Guid hubMarker = StandAtBedWithOneItem();
        _journal.FailNextUpdateTo(ReplayPhase.MissionInProgress, new IOException("disk full"));

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.Abandoned, record.CurrentPhase);
        Assert.Equal(new[] { hubMarker, record.ReturnMarker }.Order(), _files.HistoryMarkersOnDisk());
        Assert.False(_files.LoadHistory().Knows(Assert.Single(record.ReplayMarkers)));
        Assert.Equal(record.ReturnMarker, _game.Marker);
        Assert.Equal(record.ReturnMarker, _game.Slots[ReturnSlot].Marker);
        Assert.Equal(1, _game.CallCount(nameof(IReplayGame.UpdateMarkerGuidAsync)));
    }

    // Row 3 with a failing cleanup: the abandon write fails too (the same file is held), so the record stays
    // MissionSelected for recovery.
    [Fact]
    public async Task A_failed_in_progress_and_abandon_write_leaves_the_record_selected()
    {
        Guid hubMarker = StandAtBedWithOneItem();
        FileStream? held = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.CreateReturnSaveAsync))
            {
                held = TestFiles.HoldOpen(_files.JournalPath);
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
        Assert.Equal(new[] { hubMarker, record.ReturnMarker }.Order(), _files.HistoryMarkersOnDisk());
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
                held = TestFiles.HoldOpen(_files.HistoryPath);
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

    // Row 5: the mission did not load. The return save is loaded first, and only then is the record marked Abandoned.
    [Fact]
    public async Task A_failed_mission_start_returns_to_the_bed_before_marking_the_record_abandoned()
    {
        StandAtBedWithOneItem();
        _game.FailNext(nameof(IReplayGame.StartMissionAsync), new BridgeException("no answer"));
        ReplayPhase? phaseDuringLoad = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.LoadReturnSaveAsync))
            {
                phaseDuringLoad = RecordOnDisk().CurrentPhase;
            }
        };

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        Assert.Equal(ReplayPhase.MissionInProgress, phaseDuringLoad);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.Abandoned, record.CurrentPhase);
        Assert.Equal(record.ReturnMarker, _game.Marker);
        Assert.Null(_game.CurrentMission);
    }

    // Row 5: the mission start timed out, but the load had begun and the player ended up in the mission anyway. Loading
    // the return save regardless brings them back.
    [Fact]
    public async Task A_mission_start_that_timed_out_but_loaded_still_returns_to_the_bed()
    {
        StandAtBedWithOneItem();
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.StartMissionAsync))
            {
                _game.CurrentMission = Mission.Bridge;
                _game.FailNext(member, new BridgeException("timed out"));
            }
        };

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.False(started);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.Abandoned, record.CurrentPhase);
        Assert.Equal(record.ReturnMarker, _game.Marker);
        Assert.Null(_game.CurrentMission);
    }

    // Row 5 with a failing cleanup: the player is back at the bed but the record cannot be marked Abandoned. The start
    // still ends with false, not a throw; recovery finds Return with MissionInProgress and abandons the replay then.
    [Fact]
    public async Task A_failed_abandon_write_after_returning_to_the_bed_still_returns_false()
    {
        StandAtBedWithOneItem();
        _game.FailNext(nameof(IReplayGame.StartMissionAsync), new BridgeException("no answer"));
        FileStream? held = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.LoadReturnSaveAsync))
            {
                held = TestFiles.HoldOpen(_files.JournalPath);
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
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Assert.Equal(record.ReturnMarker, _game.Marker);
        Assert.Null(_game.CurrentMission);
    }

    // Row 5, both loads fail: the player is somewhere unknown. The session throws for the player to be told, keeps the
    // cause, and leaves the record MissionInProgress for recovery.
    [Fact]
    public async Task A_failed_return_load_after_a_failed_mission_start_strands_the_replay()
    {
        StandAtBedWithOneItem();
        ReturnLoadException loadFailure = new("did not start");
        _game.FailNext(nameof(IReplayGame.StartMissionAsync), new BridgeException("no answer"));
        _game.FailNext(nameof(IReplayGame.LoadReturnSaveAsync), loadFailure);

        ReplayStrandedException stranded = await Assert.ThrowsAsync<ReplayStrandedException>(() =>
            _session.StartReplayAsync(Mission.Bridge)
        );

        Assert.Same(loadFailure, stranded.InnerException);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Assert.Equal(Assert.Single(record.ReplayMarkers), _game.Marker);
    }

    // Row 5 with a bridge that stopped answering during the return load: stranded the same way.
    [Fact]
    public async Task A_return_load_the_bridge_did_not_answer_strands_the_replay()
    {
        StandAtBedWithOneItem();
        BridgeException loadFailure = new("no answer");
        _game.FailNext(nameof(IReplayGame.StartMissionAsync), new BridgeException("no answer"));
        _game.FailNext(nameof(IReplayGame.LoadReturnSaveAsync), loadFailure);

        ReplayStrandedException stranded = await Assert.ThrowsAsync<ReplayStrandedException>(() =>
            _session.StartReplayAsync(Mission.Bridge)
        );

        Assert.Same(loadFailure, stranded.InnerException);
        Assert.Equal(ReplayPhase.MissionInProgress, RecordOnDisk().CurrentPhase);
    }

    // Row 6: the first snapshot read fails. The session waits one second by the clock, not less, and the second read is
    // the one recorded.
    [Fact]
    public async Task A_failed_snapshot_read_is_retried_a_second_later()
    {
        StandAtBedWithOneItem();
        _game.Player = TestData.Snapshot(("Elixir", 2));
        _game.FailNext(nameof(IReplayGame.ReadPlayerSnapshotAsync), new BridgeException("no answer"));

        Task<bool> start = _context.Run(() => _session.StartReplayAsync(Mission.Bridge));

        Assert.False(start.IsCompleted);
        Assert.Equal(1, _game.CallCount(nameof(IReplayGame.ReadPlayerSnapshotAsync)));
        Advance(RetryDelay - TimeSpan.FromTicks(1));
        Assert.Equal(1, _game.CallCount(nameof(IReplayGame.ReadPlayerSnapshotAsync)));
        Advance(TimeSpan.FromTicks(1));
        Assert.True(start.IsCompleted);
        Assert.True(await start);
        Assert.Equal(2, _game.CallCount(nameof(IReplayGame.ReadPlayerSnapshotAsync)));
        Assert.True(TestData.Same(_game.Player, RecordOnDisk().StartingSnapshot!));
    }

    // Row 6: every read fails. Five reads with four one-second waits between them, none after the last; then the replay
    // goes on without a starting snapshot.
    [Fact]
    public async Task Five_failed_snapshot_reads_carry_on_without_a_starting_snapshot()
    {
        StandAtBedWithOneItem();
        for (int i = 0; i < 5; i++)
        {
            _game.FailNext(nameof(IReplayGame.ReadPlayerSnapshotAsync), new BridgeException("no answer"));
        }

        Task<bool> start = _context.Run(() => _session.StartReplayAsync(Mission.Bridge));

        for (int reads = 1; reads <= 4; reads++)
        {
            Assert.False(start.IsCompleted);
            Assert.Equal(reads, _game.CallCount(nameof(IReplayGame.ReadPlayerSnapshotAsync)));
            Advance(RetryDelay);
        }
        Assert.True(start.IsCompleted);
        Assert.True(await start);
        Assert.Equal(5, _game.CallCount(nameof(IReplayGame.ReadPlayerSnapshotAsync)));
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Assert.Null(record.StartingSnapshot);
        Assert.Equal(Mission.Bridge, _game.CurrentMission);
    }

    // Row 6: the snapshot was read but cannot be written. The replay goes on; the record stays MissionInProgress
    // without a starting snapshot, as if every read had failed.
    [Fact]
    public async Task A_failed_snapshot_write_carries_on_without_a_starting_snapshot()
    {
        StandAtBedWithOneItem();
        FileStream? held = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.ReadPlayerSnapshotAsync))
            {
                held = TestFiles.HoldOpen(_files.JournalPath);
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

        Assert.True(started);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Assert.Null(record.StartingSnapshot);
        Assert.Equal(Assert.Single(record.ReplayMarkers), _game.Marker);
        Assert.Equal(Mission.Bridge, _game.CurrentMission);
    }

    // Past row 6: the return save holds Return, while the journal, the history and the game all agree on one Replay
    // marker whose items are a copy of Return's, the mission is in play, and the record holds the starting snapshot.
    [Fact]
    public async Task A_successful_start_puts_the_player_in_the_mission_on_the_replay_marker()
    {
        StandAtBedWithOneItem();
        _game.Player = TestData.Snapshot(("Elixir", 2));

        bool started = await _session.StartReplayAsync(Mission.Bridge);

        Assert.True(started);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(Mission.Bridge, record.Mission);
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Guid replayMarker = Assert.Single(record.ReplayMarkers);
        Assert.Equal(ReturnSlot, record.ReturnSlot);
        Assert.Equal(record.ReturnMarker, _game.Slots[ReturnSlot].Marker);
        Assert.Equal(replayMarker, _game.Marker);
        Assert.Equal(Mission.Bridge, _game.CurrentMission);
        Assert.True(TestData.Same(_game.Player, record.StartingSnapshot!));
        GrantedPositions history = _files.LoadHistory();
        Assert.True(history.MarkerContains(record.ReturnMarker, 1));
        Assert.True(history.MarkerContains(replayMarker, 1));
        Assert.Equal(
            [
                nameof(IReplayGame.ReadMarkerAsync),
                nameof(IReplayGame.UpdateMarkerGuidAsync),
                nameof(IReplayGame.CreateReturnSaveAsync),
                nameof(IReplayGame.UpdateMarkerGuidAsync),
                nameof(IReplayGame.StartMissionAsync),
                nameof(IReplayGame.ReadPlayerSnapshotAsync),
            ],
            _game.Calls
        );
    }

    // A new start after a failed one, from the same session: the player is back on the first replay's Return marker,
    // which the history knows. The new replay gets its own record and markers and takes over slot 99, and the first
    // record stays Abandoned.
    [Fact]
    public async Task A_start_after_an_abandoned_replay_gets_its_own_record_and_markers()
    {
        StandAtBedWithOneItem();
        _game.FailNext(nameof(IReplayGame.StartMissionAsync), new BridgeException("no answer"));
        Assert.False(await _session.StartReplayAsync(Mission.Bridge));
        ReplayRecord first = RecordOnDisk();

        bool started = await _session.StartReplayAsync(Mission.Boyle);

        Assert.True(started);
        List<ReplayRecord> records = RecordsOnDisk();
        Assert.Equal(2, records.Count);
        Assert.Equal(ReplayPhase.Abandoned, records.Single(r => r.Id == first.Id).CurrentPhase);
        ReplayRecord second = records.Single(r => r.Id != first.Id);
        Assert.Equal(Mission.Boyle, second.Mission);
        Assert.NotEqual(first.ReturnMarker, second.ReturnMarker);
        Assert.Equal(second.ReturnMarker, _game.Slots[ReturnSlot].Marker);
        Assert.Equal(Assert.Single(second.ReplayMarkers), _game.Marker);
        Assert.True(_files.LoadHistory().MarkerContains(second.ReturnMarker, 1));
    }

    // Puts the game on a marker the item history knows, as a save that has received one item.
    private Guid StandAtBedWithOneItem()
    {
        Guid hubMarker = _positions.Branch(null, 1);
        _game.Marker = hubMarker;
        return hubMarker;
    }

    // The one record in the journal file, read back from disk rather than from the session's journal in memory.
    private ReplayRecord RecordOnDisk() => RecordsOnDisk().Single();

    private List<ReplayRecord> RecordsOnDisk()
    {
        JObject journal = JObject.Parse(File.ReadAllText(_files.JournalPath));
        return [.. journal["records"]!.Select(record => record.ToObject<ReplayRecord>()!)];
    }

    // A start begun under _context runs straight through to its first wait on the clock (the fake game answers at once).
    // Moving the clock queues the session's continuation on _context; running it here, on the test's thread, lets the
    // session reach its next wait or finish before the test checks anything.
    private void Advance(TimeSpan by)
    {
        _clock.Advance(by);
        _context.RunPending();
    }
}
