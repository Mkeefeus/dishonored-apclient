using Dishonored.Modding;
using Newtonsoft.Json;

namespace Dishonored.Archipelago.Tests;

public sealed class ReplayJournalTests : IDisposable
{
    private readonly TestFiles _files = new();

    private readonly Guid _return = Guid.NewGuid();
    private readonly Guid _replay1 = Guid.NewGuid();
    private readonly Guid _replay2 = Guid.NewGuid();
    private readonly Guid _ending = Guid.NewGuid();
    private readonly Guid _finished = Guid.NewGuid();

    public void Dispose() => _files.Dispose();

    [Fact]
    public void A_new_journal_has_no_file_and_matches_nothing()
    {
        ReplayJournal journal = _files.LoadJournal();

        Assert.False(File.Exists(_files.JournalPath));
        Assert.Null(journal.GetRecordFromMarker(Guid.NewGuid()));
    }

    [Fact]
    public void A_record_survives_saving_and_loading()
    {
        ReplayRecord record = InProgress();
        _files.LoadJournal().AddReplayRecord(record);

        ReplayMarkerMatch? match = _files.LoadJournal().GetRecordFromMarker(_replay2);

        Assert.NotNull(match);
        Assert.Equal(MarkerRole.Replay, match.Role);
        Assert.Equal(Json(record), Json(match.Record));
        Assert.True(TestData.Same(record.StartingSnapshot!, match.Record.StartingSnapshot!));
        Assert.Null(match.Record.EndingSnapshot);
    }

    [Fact]
    public void Enums_are_stored_by_name()
    {
        _files.LoadJournal().AddReplayRecord(InProgress());

        string text = File.ReadAllText(_files.JournalPath);

        Assert.Contains("\"Bridge\"", text);
        Assert.Contains("\"MissionInProgress\"", text);
    }

    [Fact]
    public void Each_marker_is_found_with_its_role()
    {
        ReplayJournal journal = _files.LoadJournal();
        ReplayRecord record = InProgress() with { FinishedMarker = _finished };
        journal.AddReplayRecord(record);

        ReplayJournal loaded = _files.LoadJournal();

        Assert.Equal(MarkerRole.Return, loaded.GetRecordFromMarker(_return)?.Role);
        Assert.Equal(MarkerRole.Replay, loaded.GetRecordFromMarker(_replay1)?.Role);
        Assert.Equal(MarkerRole.Replay, loaded.GetRecordFromMarker(_replay2)?.Role);
        Assert.Equal(MarkerRole.Ending, loaded.GetRecordFromMarker(_ending)?.Role);
        Assert.Equal(MarkerRole.Finished, loaded.GetRecordFromMarker(_finished)?.Role);
        Assert.Null(loaded.GetRecordFromMarker(Guid.NewGuid()));
    }

    // Each replay adds a record, so the journal soon holds several. Markers and updates must stay with their own record.
    [Fact]
    public void Several_records_are_kept_apart()
    {
        ReplayJournal journal = _files.LoadJournal();
        ReplayRecord first = InProgress();
        Guid secondReturn = Guid.NewGuid();
        Guid secondReplay = Guid.NewGuid();
        ReplayRecord second = InProgress() with
        {
            ReturnMarker = secondReturn,
            ReplayMarkers = [secondReplay],
            EndingMarker = null,
        };
        journal.AddReplayRecord(first);
        journal.AddReplayRecord(second);

        journal.UpdateReplayRecord(second with { CurrentPhase = ReplayPhase.Abandoned });

        ReplayJournal loaded = _files.LoadJournal();
        Assert.Equal(first.Id, loaded.GetRecordFromMarker(_replay1)?.Record.Id);
        Assert.Equal(ReplayPhase.MissionInProgress, loaded.GetRecordFromMarker(_return)?.Record.CurrentPhase);
        Assert.Equal(second.Id, loaded.GetRecordFromMarker(secondReplay)?.Record.Id);
        Assert.Equal(ReplayPhase.Abandoned, loaded.GetRecordFromMarker(secondReturn)?.Record.CurrentPhase);
    }

    [Fact]
    public void An_update_replaces_the_record_on_disk()
    {
        ReplayJournal journal = _files.LoadJournal();
        ReplayRecord record = InProgress();
        journal.AddReplayRecord(record);
        ReplayRecord done = record with
        {
            CurrentPhase = ReplayPhase.Completed,
            EndingSnapshot = TestData.FullSnapshot(),
            FinishedMarker = _finished,
        };

        journal.UpdateReplayRecord(done);

        Assert.Equal(Json(done), Json(_files.LoadJournal().GetRecordFromMarker(_finished)?.Record));
    }

    [Fact]
    public void Adding_the_same_id_twice_throws()
    {
        ReplayJournal journal = _files.LoadJournal();
        ReplayRecord record = InProgress();
        journal.AddReplayRecord(record);

        Assert.Throws<ArgumentException>(() => journal.AddReplayRecord(record));
    }

    [Fact]
    public void Updating_an_unknown_id_throws()
    {
        ReplayJournal journal = _files.LoadJournal();
        journal.AddReplayRecord(InProgress());

        Assert.Throws<ArgumentException>(() => journal.UpdateReplayRecord(InProgress()));
    }

    [Fact]
    public void A_failed_save_changes_neither_memory_nor_the_file()
    {
        ReplayJournal journal = _files.LoadJournal();
        ReplayRecord record = InProgress();
        journal.AddReplayRecord(record);
        string before = File.ReadAllText(_files.JournalPath);
        Guid other = Guid.NewGuid();

        using (TestFiles.HoldOpen(_files.JournalPath))
        {
            Assert.ThrowsAny<IOException>(() =>
                journal.AddReplayRecord(
                    InProgress() with
                    {
                        ReturnMarker = other,
                        ReplayMarkers = [],
                        EndingMarker = null,
                    }
                )
            );
            Assert.ThrowsAny<IOException>(() =>
                journal.UpdateReplayRecord(record with { CurrentPhase = ReplayPhase.ItemsCopying })
            );
        }

        Assert.Null(journal.GetRecordFromMarker(other));
        Assert.Equal(ReplayPhase.MissionInProgress, journal.GetRecordFromMarker(_return)?.Record.CurrentPhase);
        Assert.Equal(before, File.ReadAllText(_files.JournalPath));
    }

    // A damaged file must throw: starting over would forget replays that recovery still has to finish.
    [Fact]
    public void An_empty_file_is_rejected()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_files.JournalPath)!);
        File.WriteAllText(_files.JournalPath, "");

        Assert.Throws<InvalidDataException>(() => _files.LoadJournal());
    }

    [Theory]
    [InlineData("records")]
    [InlineData("Id")]
    [InlineData("Mission")]
    [InlineData("CurrentPhase")]
    [InlineData("ReturnSlot")]
    [InlineData("ReturnMarker")]
    public void A_file_missing_a_required_field_is_rejected(string field)
    {
        _files.LoadJournal().AddReplayRecord(InProgress());
        string text = File.ReadAllText(_files.JournalPath);
        File.WriteAllText(_files.JournalPath, text.Replace($"\"{field}\":", $"\"X{field}\":"));

        Assert.Throws<JsonSerializationException>(() => _files.LoadJournal());
    }

    private ReplayRecord InProgress() =>
        new()
        {
            Id = Guid.NewGuid(),
            Mission = Mission.Bridge,
            CurrentPhase = ReplayPhase.MissionInProgress,
            ReturnSlot = 99,
            ReturnMarker = _return,
            ReplayMarkers = [_replay1, _replay2],
            EndingMarker = _ending,
            StartingSnapshot = TestData.FullSnapshot(),
        };

    private static string Json(object? value) => JsonConvert.SerializeObject(value, Formatting.Indented);
}
