using System.Diagnostics.Contracts;
using Newtonsoft.Json;

namespace Dishonored.Archipelago;

public class ContractItem
{
    [JsonProperty("id", Required = Required.Always)]
    public required long Id { get; init; }

    [JsonProperty("name", Required = Required.Always)]
    public required string Name { get; init; }

    [JsonProperty("key", Required = Required.Always)]
    public required string Key { get; init; }

    [JsonProperty("group", Required = Required.Always)]
    public required string Group { get; init; }

    [JsonProperty("class", Required = Required.Always)]
    public required string Classification { get; init; }

    [JsonProperty("grant", Required = Required.Always), JsonConverter(typeof(GrantConverter))]
    public required Grant Grant { get; init; }

    [JsonProperty("max_count")]
    public int? MaxCount { get; init; }

    [JsonProperty("unique")]
    public bool Unique { get; init; }

    [JsonProperty("game_requires")]
    public List<string>? GameRequires { get; init; }
}

public class ItemTable
{
    [JsonProperty("format", Required = Required.Always)]
    public required int Format { get; init; }

    [JsonProperty("items", Required = Required.Always)]
    public required List<ContractItem> Items { get; init; }

    [JsonIgnore]
    public IReadOnlyDictionary<long, ContractItem> ItemsById { get; private set; } =
        new Dictionary<long, ContractItem>();

    /// <summary>Reads the item table built into the client from contract/items.json.</summary>
    public static ItemTable Load()
    {
        using Stream stream = typeof(ItemTable).Assembly.GetManifestResourceStream("items.json")
            ?? throw new InvalidOperationException("Unable to get stream from items.json");
        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Reads an item table from the text of an items.json file.</summary>
    /// <exception cref="JsonException">The text is not a valid item table.</exception>
    /// <exception cref="NotSupportedException">The table's format version is not one this client reads.</exception>
    /// <exception cref="ArgumentException">Two items have the same ID.</exception>
    public static ItemTable Parse(string json)
    {
        // Make new object and load data into Items list
        ItemTable table = JsonConvert.DeserializeObject<ItemTable>(json)
            ?? throw new JsonSerializationException("Failed to deserialize items.json");
        if (table.Format != 1)
        {
            throw new NotSupportedException("Invalid items.json format version");
        }
        table.ItemsById = table.Items.ToDictionary(item => item.Id);
        return table;
    }
}
