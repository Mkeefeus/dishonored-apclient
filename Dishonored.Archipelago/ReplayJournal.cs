using Dishonored.Modding;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace Dishonored.Archipelago;

public record ReplayRecord
{
    [JsonProperty(Required = Required.Always)]
    public required Guid Id { get; init; }

    [JsonProperty(Required = Required.Always), JsonConverter(typeof(StringEnumConverter))]
    public required Mission Mission { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required ReplayPhase CurrentPhase { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required int ReturnSlot { get; init; }
    public IReadOnlyList<Guid> ReplayMarkers { get; init; } = [];

    [JsonProperty(Required = Required.Always)]
    public required Guid ReturnMarker { get; init; }
    public Guid? EndingMarker { get; init; }
    public Guid? FinishedMarker { get; init; }
    public PlayerSnapshot? StartingSnapshot { get; init; }
    public PlayerSnapshot? EndingSnapshot { get; init; }
}

/// <summary>How far a replay has got. Saved in the journal by name, so renaming a member breaks existing files.</summary>
[JsonConverter(typeof(StringEnumConverter))]
public enum ReplayPhase
{
    /// <summary>The player picked a mission at the bed. The mission has not started.</summary>
    MissionSelected,

    /// <summary>The player is in the mission. Written together with the first replay marker.</summary>
    MissionInProgress,

    /// <summary>The end screen closed and the end snapshot is stored. The return point is loaded next.</summary>
    MissionCompleted,

    /// <summary>The return point is loaded and the copy has started. It may be partway done.</summary>
    ItemsCopying,

    /// <summary>The copy is done and the finished marker is set. The replay is over.</summary>
    Completed,

    /// <summary>The player went back to the return point without finishing the mission. Nothing is copied.</summary>
    Abandoned,
}

/// <summary>
/// Which of a replay's markers the game has, which tells where the loaded save is in the replay. Worked out by
/// <see cref="ReplayJournal.GetRecordFromMarker"/> and never saved.
/// </summary>
public enum MarkerRole
{
    /// <summary>At the bed, in the return point. The same before the mission and after it, so the phase tells which.</summary>
    Return,

    /// <summary>In the mission. A replay has several of these: one from the start and one for each item given.</summary>
    Replay,

    /// <summary>At the end of the mission, after the end screen closed.</summary>
    Ending,

    /// <summary>Back in the hub with the copy done.</summary>
    Finished,
}

public record ReplayMarkerMatch(ReplayRecord Record, MarkerRole Role);

/// <summary>
/// The replay records, kept on disk. The session talks to this interface, so offline checks can make one write fail while
/// the others go through.
/// </summary>
public interface IReplayJournal
{
    /// <summary>Adds a record and writes the file.</summary>
    /// <exception cref="ArgumentException">A record with this ID is already in the journal.</exception>
    /// <exception cref="IOException">The file could not be written. The record is not added.</exception>
    /// <exception cref="UnauthorizedAccessException">The file could not be written. The record is not added.</exception>
    void AddReplayRecord(ReplayRecord record);

    /// <summary>Replaces the record with the same ID and writes the file.</summary>
    /// <exception cref="ArgumentException">No record has this ID.</exception>
    /// <exception cref="IOException">The file could not be written. The old record is kept.</exception>
    /// <exception cref="UnauthorizedAccessException">The file could not be written. The old record is kept.</exception>
    void UpdateReplayRecord(ReplayRecord record);

    /// <summary>Finds the replay a marker belongs to, and which of its markers it is.</summary>
    /// <returns>The record and the marker's role, or null if no replay has this marker.</returns>
    ReplayMarkerMatch? GetRecordFromMarker(Guid marker);
}

public class ReplayJournal : IReplayJournal
{
    private string _path = "";

    [JsonProperty("records", Required = Required.Always)]
    private readonly List<ReplayRecord> _records = [];

    public static ReplayJournal Load(string seed, int slot)
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Dishonored.Archipelago"
        );
        string path = Path.Combine(folder, $"replay_{seed}_{slot}.json");
        ReplayJournal replay = File.Exists(path)
            ? JsonConvert.DeserializeObject<ReplayJournal>(File.ReadAllText(path))
                ?? throw new InvalidDataException($"The replay journal is empty: {path}")
            : new ReplayJournal();

        replay._path = path;
        return replay;
    }

    public void AddReplayRecord(ReplayRecord record)
    {
        if (_records.Exists(r => r.Id == record.Id))
        {
            throw new ArgumentException($"A replay record with ID {record.Id} already exists");
        }
        _records.Add(record);
        try
        {
            Save();
        }
        catch
        {
            _records.Remove(record);
            throw;
        }
    }

    public void UpdateReplayRecord(ReplayRecord record)
    {
        int index = _records.FindIndex(r => r.Id == record.Id);
        if (index == -1)
        {
            throw new ArgumentException($"No replay record with ID {record.Id} found");
        }
        ReplayRecord oldRecord = _records[index];
        _records[index] = record;
        try
        {
            Save();
        }
        catch
        {
            _records[index] = oldRecord;
            throw;
        }
    }

    public ReplayMarkerMatch? GetRecordFromMarker(Guid marker)
    {
        foreach (ReplayRecord record in _records)
        {
            if (record.ReturnMarker == marker)
            {
                return new(record, MarkerRole.Return);
            }
            else if (record.ReplayMarkers.Contains(marker))
            {
                return new(record, MarkerRole.Replay);
            }
            else if (record.EndingMarker == marker)
            {
                return new(record, MarkerRole.Ending);
            }
            else if (record.FinishedMarker == marker)
            {
                return new(record, MarkerRole.Finished);
            }
        }
        return null;
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // Written beside the real file and then swapped in, so a crash cannot leave half a file.
        string temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonConvert.SerializeObject(this, Formatting.Indented));
        File.Move(temporary, _path, overwrite: true);
    }
}
