using Newtonsoft.Json;

namespace Dishonored.Archipelago;

/// <summary>Which received items have been granted, saved in one file per seed and slot.</summary>
public class GrantedPositions
{
    private string _path = "";

    [JsonProperty("history", Required = Required.Always)]
    public HashSet<long> History { get; set; } = [];

    /// <summary>Reads the history, or starts an empty one if there is no file yet.</summary>
    /// <exception cref="InvalidDataException">The file is empty.</exception>
    /// <exception cref="JsonException">The file is not a valid history.</exception>
    public static GrantedPositions Load(string seed, int slot)
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Dishonored.Archipelago"
        );
        string path = Path.Combine(folder, $"history_{seed}_{slot}.json");

        // A damaged file throws, because starting over would grant everything again.
        GrantedPositions positions = File.Exists(path)
            ? JsonConvert.DeserializeObject<GrantedPositions>(File.ReadAllText(path))
                ?? throw new InvalidDataException($"The item history is empty: {path}")
            : new GrantedPositions();

        positions._path = path;
        return positions;
    }

    /// <summary>Writes the history to the file it was loaded for.</summary>
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // Written beside the real file and then swapped in, so a crash cannot leave half a file.
        string temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonConvert.SerializeObject(this, Formatting.Indented));
        File.Move(temporary, _path, overwrite: true);
    }
}
