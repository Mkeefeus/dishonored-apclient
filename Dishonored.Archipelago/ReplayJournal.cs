using Dishonored.Modding;
using Newtonsoft.Json;

namespace Dishonored.Archipelago;

public record ReplayRecord
{
    public required Guid Id { get; init; }
    public required Mission Mission { get; init; }
    public ReplayPhase CurrentPhase { get; init; }
    public required int ReturnSlot { get; init; }
    public IReadOnlyList<Guid> ReplayMarkers { get; init; } = [];
    public required Guid ReturnMarker { get; init; }
    public Guid? EndingMarker { get; init; }
    public Guid? FinishedMarker { get; init; }
    public PlayerSnapshot? StartingSnapshot { get; init; }
    public PlayerSnapshot? EndingSnapshot { get; init; }
}

public enum ReplayPhase
{
    MissionSelected,
    MissionInProgress,
    MissionCompleted,
    ItemsCopying,
    Completed,
}

public class ReplayJournal
{
    private string _path = "";

    [JsonProperty("markers", Required = Required.Always)]
    private readonly Dictionary<Guid, ReplayPhase> _phaseByMarker = [];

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

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // Written beside the real file and then swapped in, so a crash cannot leave half a file.
        string temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonConvert.SerializeObject(this, Formatting.Indented));
        File.Move(temporary, _path, overwrite: true);
    }

    public ReplayPhase GetPhase(Guid marker)
    {
        _phaseByMarker.TryGetValue(marker, out ReplayPhase phase);
        return phase;
    }

    public void SetPhase(Guid marker, ReplayPhase phase)
    {
        _phaseByMarker[marker] = phase;
    }
}
