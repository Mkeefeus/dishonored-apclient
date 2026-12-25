using Dishonored.Modding;
using Dishonored.Modding.Bridge;
using Microsoft.Extensions.Time.Testing;
using Newtonsoft.Json.Linq;

namespace Dishonored.Archipelago.Tests;

/// <summary>
/// <see cref="ReplaySession.EndReplayAsync"/>: the normal ending, each step failing and being tried again, a second ending
/// from an earlier save, and the saves it must refuse. The replay is put straight into the journal and the item history, so
/// these tests do not depend on the start flow; only the last one runs both.
/// </summary>
public sealed class ReplaySessionEndTests : IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    private readonly TestFiles _files = new();
    private readonly FakeReplayGame _game = new();
    private readonly FakeTimeProvider _clock = new();
    private readonly ManualSynchronizationContext _context = new();
    private readonly FailingJournal _journal;
    private readonly GrantedPositions _positions;
    private readonly ReplaySession _session;

    public ReplaySessionEndTests()
    {
        _journal = new FailingJournal(_files.LoadJournal());
        _positions = _files.LoadHistory();
        _session = new ReplaySession(_game, _journal, _positions, _clock);
    }

    public void Dispose() => _files.Dispose();

    // The journal, the history and the game agree on the Ending marker, whose items are a copy of the last Replay marker's,
    // and the rest of the record is kept. The player stays in the mission: loading the return save is a later step.
    [Fact]
    public async Task A_normal_ending_records_the_snapshot_on_a_new_ending_marker()
    {
        ReplayRecord before = PlayMission();

        bool ended = await _session.EndReplayAsync(Mission.Bridge);

        Assert.True(ended);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionCompleted, record.CurrentPhase);
        Assert.NotNull(record.EndingMarker);
        Assert.Equal(record.EndingMarker, _game.Marker);
        Assert.True(TestData.Same(_game.Player, record.EndingSnapshot!));
        Assert.Equal(before.Id, record.Id);
        Assert.Equal(before.ReturnMarker, record.ReturnMarker);
        Assert.Equal(before.ReplayMarkers, record.ReplayMarkers);
        Assert.True(TestData.Same(before.StartingSnapshot!, record.StartingSnapshot!));
        GrantedPositions history = _files.LoadHistory();
        Assert.True(history.MarkerContains(record.EndingMarker, 1));
        Assert.True(history.MarkerContains(record.EndingMarker, 2));
        Assert.Equal(Mission.Bridge, _game.CurrentMission);
        Assert.Equal(
            [
                nameof(IReplayGame.ReadMarkerAsync),
                nameof(IReplayGame.UpdateMarkerGuidAsync),
                nameof(IReplayGame.ReadPlayerSnapshotAsync),
            ],
            _game.Calls
        );
    }

    // Write-ahead: a crash right after the game takes the Ending marker must leave a journal and a history that know it.
    [Fact]
    public async Task The_ending_marker_is_on_disk_before_the_game_gets_it()
    {
        PlayMission();
        ReplayRecord? recordAtUpdate = null;
        List<Guid> historyAtUpdate = [];
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.UpdateMarkerGuidAsync))
            {
                recordAtUpdate = RecordOnDisk();
                historyAtUpdate = _files.HistoryMarkersOnDisk();
            }
        };

        Assert.True(await _session.EndReplayAsync(Mission.Bridge));

        Assert.Equal(_game.Marker, recordAtUpdate!.EndingMarker);
        Assert.Equal(ReplayPhase.MissionInProgress, recordAtUpdate.CurrentPhase);
        Assert.Contains(_game.Marker!.Value, historyAtUpdate);
    }

    // The player loaded a save from before the replay's last item. The ending takes that save's items, not the last
    // marker's, or the item would count as given to a save that lacks it.
    [Fact]
    public async Task Ending_from_an_earlier_save_copies_that_saves_items()
    {
        ReplayRecord before = PlayMission();
        _game.Marker = before.ReplayMarkers[0];

        bool ended = await _session.EndReplayAsync(Mission.Bridge);

        Assert.True(ended);
        Guid? endingMarker = RecordOnDisk().EndingMarker;
        Assert.Equal(endingMarker, _game.Marker);
        GrantedPositions history = _files.LoadHistory();
        Assert.True(history.MarkerContains(endingMarker, 1));
        Assert.False(history.MarkerContains(endingMarker, 2));
    }

    [Fact]
    public async Task A_failed_marker_read_changes_nothing()
    {
        PlayMission();
        _game.FailNext(nameof(IReplayGame.ReadMarkerAsync), new BridgeException("no answer"));

        await AssertRefusedWithNothingChanged();
    }

    [Fact]
    public async Task A_marker_the_history_does_not_know_changes_nothing()
    {
        PlayMission();
        _game.Marker = Guid.NewGuid();

        await AssertRefusedWithNothingChanged();
    }

    [Fact]
    public async Task A_save_without_a_marker_changes_nothing()
    {
        PlayMission();
        _game.Marker = null;

        await AssertRefusedWithNothingChanged();
    }

    [Fact]
    public async Task A_marker_in_no_replay_changes_nothing()
    {
        PlayMission();
        _game.Marker = _positions.Branch(null, 3);

        await AssertRefusedWithNothingChanged();
    }

    // The saves with no ending to record. The first two are ones a player can load: a mission save or an ending save from a
    // replay that is already completed.
    [Theory]
    [InlineData(MarkerRole.Replay, ReplayPhase.Completed)]
    [InlineData(MarkerRole.Ending, ReplayPhase.Completed)]
    [InlineData(MarkerRole.Return, ReplayPhase.MissionInProgress)]
    [InlineData(MarkerRole.Return, ReplayPhase.MissionCompleted)]
    [InlineData(MarkerRole.Finished, ReplayPhase.Completed)]
    [InlineData(MarkerRole.Replay, ReplayPhase.MissionSelected)]
    public async Task A_save_with_no_ending_to_record_changes_nothing(MarkerRole role, ReplayPhase phase)
    {
        ReplayRecord record = PlayMission(phase, endedBefore: true);
        _game.Marker = role switch
        {
            MarkerRole.Return => record.ReturnMarker,
            MarkerRole.Replay => record.ReplayMarkers[^1],
            MarkerRole.Ending => record.EndingMarker,
            _ => record.FinishedMarker,
        };

        await AssertRefusedWithNothingChanged();
    }

    // The journal cannot be written, so neither the history nor the game may hear of an Ending marker.
    [Fact]
    public async Task A_failed_ending_marker_write_leaves_the_game_alone_and_can_be_tried_again()
    {
        ReplayRecord before = PlayMission();
        List<Guid> historyBefore = _files.HistoryMarkersOnDisk();
        _journal.FailNextUpdateTo(ReplayPhase.MissionInProgress, new IOException("disk full"));

        Assert.False(await _session.EndReplayAsync(Mission.Bridge));

        Assert.Null(RecordOnDisk().EndingMarker);
        Assert.Equal(historyBefore, _files.HistoryMarkersOnDisk());
        Assert.Equal(before.ReplayMarkers[^1], _game.Marker);
        Assert.Equal([nameof(IReplayGame.ReadMarkerAsync)], _game.Calls);
        await AssertTryingAgainCompletes();
    }

    // The history cannot be written. The journal names an Ending marker the game never gets; the next try replaces it.
    [Fact]
    public async Task A_failed_history_write_leaves_the_game_alone_and_can_be_tried_again()
    {
        ReplayRecord before = PlayMission();

        using (TestFiles.HoldOpen(_files.HistoryPath))
        {
            Assert.False(await _session.EndReplayAsync(Mission.Bridge));
        }

        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Assert.False(_files.LoadHistory().Knows(record.EndingMarker));
        Assert.Equal(before.ReplayMarkers[^1], _game.Marker);
        Assert.Equal([nameof(IReplayGame.ReadMarkerAsync)], _game.Calls);
        await AssertTryingAgainCompletes();
    }

    // The game did not take the marker, so it is still on Replay. The replay is not abandoned: its items can still be kept.
    [Fact]
    public async Task A_failed_marker_update_keeps_the_replay_in_progress_and_can_be_tried_again()
    {
        ReplayRecord before = PlayMission();
        _game.FailNext(nameof(IReplayGame.UpdateMarkerGuidAsync), new BridgeException("no answer"));

        Assert.False(await _session.EndReplayAsync(Mission.Bridge));

        Assert.Equal(ReplayPhase.MissionInProgress, RecordOnDisk().CurrentPhase);
        Assert.Equal(before.ReplayMarkers[^1], _game.Marker);
        Assert.DoesNotContain(nameof(IReplayGame.ReadPlayerSnapshotAsync), _game.Calls);
        await AssertTryingAgainCompletes();
    }

    // The answer was lost but the game did take the marker. The next try finds the game on Ending and keeps that marker.
    [Fact]
    public async Task A_marker_update_that_timed_out_but_applied_is_not_repeated()
    {
        PlayMission();
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.UpdateMarkerGuidAsync))
            {
                _game.Marker = RecordOnDisk().EndingMarker;
                _game.FailNext(member, new BridgeException("timed out"));
            }
        };

        Assert.False(await _session.EndReplayAsync(Mission.Bridge));

        Guid? endingMarker = RecordOnDisk().EndingMarker;
        Assert.Equal(endingMarker, _game.Marker);
        await AssertTryingAgainCompletes();
        Assert.Equal(endingMarker, _game.Marker);
        Assert.Equal(1, _game.CallCount(nameof(IReplayGame.UpdateMarkerGuidAsync)));
    }

    // The item worker gave an item between the read and the update, so the compare-and-swap refuses.
    [Fact]
    public async Task A_marker_changed_before_the_update_is_left_alone()
    {
        PlayMission();
        Guid? workerMarker = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.UpdateMarkerGuidAsync))
            {
                workerMarker = _positions.Branch(_game.Marker, 3);
                _game.Marker = workerMarker;
            }
        };

        bool ended = await _session.EndReplayAsync(Mission.Bridge);

        Assert.False(ended);
        Assert.Equal(workerMarker, _game.Marker);
        Assert.Equal(ReplayPhase.MissionInProgress, RecordOnDisk().CurrentPhase);
        Assert.DoesNotContain(nameof(IReplayGame.ReadPlayerSnapshotAsync), _game.Calls);
    }

    [Fact]
    public async Task A_failed_snapshot_read_is_retried_a_second_later()
    {
        PlayMission();
        _game.FailNext(nameof(IReplayGame.ReadPlayerSnapshotAsync), new BridgeException("no answer"));

        Task<bool> end = _context.Run(() => _session.EndReplayAsync(Mission.Bridge));

        Assert.False(end.IsCompleted);
        Advance(RetryDelay);
        Assert.True(end.IsCompleted);
        Assert.True(await end);
        Assert.True(TestData.Same(_game.Player, RecordOnDisk().EndingSnapshot!));
    }

    // Unlike the starting snapshot, the ending one is required: without it the return save must not be loaded. The game is
    // already on Ending, so the next try only reads the snapshot.
    [Fact]
    public async Task Five_failed_snapshot_reads_fail_the_ending_and_can_be_tried_again()
    {
        PlayMission();

        await FailEverySnapshotRead();

        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Assert.Null(record.EndingSnapshot);
        Assert.Equal(record.EndingMarker, _game.Marker);
        await AssertTryingAgainCompletes();
        Assert.Equal(record.EndingMarker, _game.Marker);
        Assert.Equal(1, _game.CallCount(nameof(IReplayGame.UpdateMarkerGuidAsync)));
    }

    [Fact]
    public async Task A_failed_snapshot_write_fails_the_ending_and_can_be_tried_again()
    {
        PlayMission();
        _journal.FailNextUpdateTo(ReplayPhase.MissionCompleted, new IOException("disk full"));

        Assert.False(await _session.EndReplayAsync(Mission.Bridge));

        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Assert.Null(record.EndingSnapshot);
        await AssertTryingAgainCompletes();
        Assert.Equal(record.EndingMarker, _game.Marker);
        Assert.Equal(1, _game.CallCount(nameof(IReplayGame.UpdateMarkerGuidAsync)));
    }

    // Everything was recorded, but the client stopped before the return save was loaded.
    [Fact]
    public async Task An_ending_already_recorded_succeeds_without_changing_anything()
    {
        ReplayRecord record = PlayMission(ReplayPhase.MissionCompleted, endedBefore: true);
        _game.Marker = record.EndingMarker;
        string journalBefore = File.ReadAllText(_files.JournalPath);

        bool ended = await _session.EndReplayAsync(Mission.Bridge);

        Assert.True(ended);
        Assert.Equal(journalBefore, File.ReadAllText(_files.JournalPath));
        Assert.Equal(record.EndingMarker, _game.Marker);
        Assert.Equal([nameof(IReplayGame.ReadMarkerAsync)], _game.Calls);
    }

    // The player ended the mission, loaded an earlier mission save and ended it again: the new ending is the one kept.
    [Theory]
    [InlineData(ReplayPhase.MissionCompleted)]
    [InlineData(ReplayPhase.ItemsCopying)]
    public async Task A_second_ending_replaces_the_first(ReplayPhase phase)
    {
        ReplayRecord first = PlayMission(phase, endedBefore: true);

        bool ended = await _session.EndReplayAsync(Mission.Bridge);

        Assert.True(ended);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionCompleted, record.CurrentPhase);
        Assert.NotEqual(first.EndingMarker, record.EndingMarker);
        Assert.Equal(record.EndingMarker, _game.Marker);
        Assert.True(TestData.Same(_game.Player, record.EndingSnapshot!));
    }

    // The second ending gets its marker but no snapshot. The record must not still offer the first ending's snapshot, or
    // the next try would keep the wrong items.
    [Fact]
    public async Task A_second_ending_that_fails_halfway_forgets_the_first_snapshot()
    {
        PlayMission(ReplayPhase.MissionCompleted, endedBefore: true);

        await FailEverySnapshotRead();

        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionInProgress, record.CurrentPhase);
        Assert.Null(record.EndingSnapshot);
        await AssertTryingAgainCompletes();
    }

    // The player went back to the bed without finishing, then loaded a mission save and finished after all.
    [Fact]
    public async Task An_abandoned_replay_can_still_be_ended()
    {
        PlayMission(ReplayPhase.Abandoned);

        bool ended = await _session.EndReplayAsync(Mission.Bridge);

        Assert.True(ended);
        Assert.Equal(ReplayPhase.MissionCompleted, RecordOnDisk().CurrentPhase);
    }

    // Both flows in a row, so the end flow is also checked against the record the start flow really writes.
    [Fact]
    public async Task A_started_replay_can_be_ended()
    {
        _game.Marker = _positions.Branch(null, 1);
        PlayerSnapshot start = TestData.Snapshot(("Elixir", 2));
        _game.Player = start;
        Assert.True(await _session.StartReplayAsync(Mission.Bridge));
        _game.Player = TestData.Snapshot(("Rune", 5));

        bool ended = await _session.EndReplayAsync(Mission.Bridge);

        Assert.True(ended);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionCompleted, record.CurrentPhase);
        Assert.Equal(record.EndingMarker, _game.Marker);
        Assert.True(TestData.Same(start, record.StartingSnapshot!));
        Assert.True(TestData.Same(_game.Player, record.EndingSnapshot!));
    }

    // Puts the player at the end of the mission with five runes, on the second of two Replay markers: the first has item 1,
    // the second items 1 and 2. With endedBefore, the record also holds an earlier ending with one rune.
    private ReplayRecord PlayMission(ReplayPhase phase = ReplayPhase.MissionInProgress, bool endedBefore = false)
    {
        Guid returnMarker = _positions.Branch(null, 1);
        Guid firstReplayMarker = _positions.CopyBranch(returnMarker, null);
        Guid secondReplayMarker = _positions.Branch(firstReplayMarker, 2);
        ReplayRecord record = new()
        {
            Id = Guid.NewGuid(),
            Mission = Mission.Bridge,
            CurrentPhase = phase,
            ReturnSlot = 99,
            ReturnMarker = returnMarker,
            ReplayMarkers = [firstReplayMarker, secondReplayMarker],
            StartingSnapshot = TestData.Snapshot(("Elixir", 2)),
            EndingMarker = endedBefore ? _positions.CopyBranch(secondReplayMarker, null) : null,
            EndingSnapshot = endedBefore ? TestData.Snapshot(("Rune", 1)) : null,
            FinishedMarker = phase == ReplayPhase.Completed ? _positions.CopyBranch(returnMarker, null) : null,
        };
        _journal.AddReplayRecord(record);
        _game.Marker = secondReplayMarker;
        _game.CurrentMission = Mission.Bridge;
        _game.Player = TestData.Snapshot(("Rune", 5));
        return record;
    }

    // Ends the replay with all five snapshot reads failing, moving the clock past the four waits between them.
    private async Task FailEverySnapshotRead()
    {
        for (int i = 0; i < 5; i++)
        {
            _game.FailNext(nameof(IReplayGame.ReadPlayerSnapshotAsync), new BridgeException("no answer"));
        }
        Task<bool> end = _context.Run(() => _session.EndReplayAsync(Mission.Bridge));
        for (int wait = 0; wait < 4; wait++)
        {
            Assert.False(end.IsCompleted);
            Advance(RetryDelay);
        }
        Assert.True(end.IsCompleted);
        Assert.False(await end);
    }

    private async Task AssertRefusedWithNothingChanged()
    {
        Guid? marker = _game.Marker;
        string journalBefore = File.ReadAllText(_files.JournalPath);
        string historyBefore = File.ReadAllText(_files.HistoryPath);

        bool ended = await _session.EndReplayAsync(Mission.Bridge);

        Assert.False(ended);
        Assert.Equal(marker, _game.Marker);
        Assert.Equal(journalBefore, File.ReadAllText(_files.JournalPath));
        Assert.Equal(historyBefore, File.ReadAllText(_files.HistoryPath));
        Assert.Equal([nameof(IReplayGame.ReadMarkerAsync)], _game.Calls);
    }

    // Calls the end flow again after a failure and checks that it finishes the job.
    private async Task AssertTryingAgainCompletes()
    {
        bool ended = await _session.EndReplayAsync(Mission.Bridge);

        Assert.True(ended);
        ReplayRecord record = RecordOnDisk();
        Assert.Equal(ReplayPhase.MissionCompleted, record.CurrentPhase);
        Assert.Equal(record.EndingMarker, _game.Marker);
        Assert.True(_files.LoadHistory().Knows(record.EndingMarker));
        Assert.True(TestData.Same(_game.Player, record.EndingSnapshot!));
    }

    // The one record in the journal file, read back from disk rather than from the session's journal in memory.
    private ReplayRecord RecordOnDisk()
    {
        JObject journal = JObject.Parse(File.ReadAllText(_files.JournalPath));
        return journal["records"]!.Single().ToObject<ReplayRecord>()!;
    }

    // Moves the clock, then lets the session run on to its next wait or its end, on the test's thread.
    private void Advance(TimeSpan by)
    {
        _clock.Advance(by);
        _context.RunPending();
    }
}
