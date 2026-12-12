using Newtonsoft.Json;

namespace Dishonored.Archipelago;

/// <summary>
/// Which received items each save has (by its save marker), and which items have ever been given. Saved in one file per
/// seed and slot.
/// </summary>
public class GrantedPositions
{
    private string _path = "";

    // Marker -> the item indices a save with that marker has. Private so only Branch adds to it: an entry must never change.
    [JsonProperty("markers", Required = Required.Always)]
    private readonly Dictionary<Guid, HashSet<long>> _itemsByMarker = [];

    // Item indices the game has confirmed giving at least once, to any save. Unlike the marker sets, this only grows after a
    // grant has happened, so an item whose grant failed or was skipped is not in it.
    [JsonProperty("granted", Required = Required.Always)]
    private readonly HashSet<long> _everGranted = [];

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

    /// <summary>True if the marker is no marker (null) or one this history has recorded.</summary>
    /// <param name="marker">The marker read from the game.</param>
    public bool Knows(Guid? marker) => marker is not { } id || _itemsByMarker.ContainsKey(id);

    /// <summary>True if a save with this marker has the item at this index.</summary>
    /// <param name="marker">The marker read from the game, or null for no marker (which has nothing).</param>
    /// <param name="index">The received item's index.</param>
    /// <exception cref="InvalidOperationException">The marker is unknown. Check <see cref="Knows"/> first.</exception>
    public bool MarkerContains(Guid? marker, long index) => SetFor(marker).Contains(index);

    /// <summary>True if the game has confirmed giving this item before, to any save. False means it is new to the player.</summary>
    /// <param name="index">The received item's index.</param>
    public bool WasEverGranted(long index) => _everGranted.Contains(index);

    /// <summary>Records that the game gave this item, and writes the file if that is new.</summary>
    /// <param name="index">The received item's index.</param>
    /// <exception cref="IOException">The file could not be written. The item stays recorded in memory.</exception>
    public void RecordGranted(long index)
    {
        if (_everGranted.Add(index))
        {
            Save();
        }
    }

    /// <summary>
    /// Records a new marker whose save has everything <paramref name="from"/> has plus one item, writes the file, and
    /// returns the new marker. Call it before the grant, and give the grant <c>SaveMarker.Change(from, result)</c>.
    /// </summary>
    /// <remarks>
    /// Existing entries are never changed or removed: several saves can carry the same marker, and a save holding an entry
    /// may still exist.
    /// </remarks>
    /// <param name="from">The marker the game has now, or null for no marker.</param>
    /// <param name="index">The received item's index.</param>
    /// <returns>The new marker.</returns>
    /// <exception cref="InvalidOperationException">The marker is unknown, or its save already has the item.</exception>
    /// <exception cref="IOException">The file could not be written. Do not grant.</exception>
    public Guid Branch(Guid? from, long index)
    {
        HashSet<long> current = SetFor(from);
        if (current.Contains(index))
        {
            throw new InvalidOperationException($"The save with marker {from} already has item {index}");
        }

        // A copy, not the same set: saves with the old marker must keep what they had.

        HashSet<long> next = [.. current, index];
        Guid to = Guid.NewGuid();
        _itemsByMarker[to] = next;
        try
        {
            Save();
        }
        catch
        {
            // Not on disk, so the game must never get this marker. Removing it keeps memory and the file the same.
            _itemsByMarker.Remove(to);
            throw;
        }
        return to;
    }

    /// <summary>
    /// Records a new marker whose save has the same contents as <paramref name="from"/>, writes the file, and returns the new marker
    /// </summary>
    /// <param name="from">The marker to copy.</param>
    /// <param name="to"> The Guid for the copied marker to use, automatically generated if omitted.</param>
    /// <returns>The new marker.</returns>
    /// <exception cref="InvalidOperationException"> A marker with the specified Guid already exists or is unknown.</exception>
    /// <exception cref="IOException">The file could not be written.</exception>
    public Guid CopyBranch(Guid? from, Guid? to)
    {
        if (to is Guid toExists && _itemsByMarker.ContainsKey(toExists))
        {
            throw new InvalidOperationException($"An entry with GUID {toExists} already exists.");
        }
        HashSet<long> current = SetFor(from);

        HashSet<long> copy = [.. current];
        if (to is not Guid toFinal)
        {
            toFinal = Guid.NewGuid();
        }
        _itemsByMarker[toFinal] = copy;
        try
        {
            Save();
        }
        catch
        {
            _itemsByMarker.Remove(toFinal);
            throw;
        }
        return toFinal;
    }

    // The set for a marker: empty for no marker, an error for one not recorded.
    private HashSet<long> SetFor(Guid? marker)
    {
        if (marker is not { } id)
        {
            return [];
        }

        return _itemsByMarker.TryGetValue(id, out HashSet<long>? set)
            ? set
            : throw new InvalidOperationException($"Marker {id} is not in the item history");
    }
}
