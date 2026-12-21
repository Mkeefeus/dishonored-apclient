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

    // Past row 2c: the return save exists, holds the Return marker, and the record is not abandoned.
    [Fact]
    public async Task The_return_save_holds_the_return_marker()
    {
        StandAtBedWithOneItem();

        await _session.StartReplayAsync(Mission.Bridge);

        ReplayRecord record = RecordOnDisk();
        Assert.NotEqual(ReplayPhase.Abandoned, record.CurrentPhase);
        Assert.Equal(record.ReturnMarker, _game.Marker);
        Assert.True(_files.LoadHistory().Knows(record.ReturnMarker));
        Assert.Equal(record.ReturnMarker, _game.Slots[record.ReturnSlot].Marker);
        Assert.Equal(
            [
                nameof(IReplayGame.ReadMarkerAsync),
                nameof(IReplayGame.UpdateMarkerGuidAsync),
                nameof(IReplayGame.CreateReturnSaveAsync),
            ],
            _game.Calls.Take(3)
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
