using Newtonsoft.Json;

namespace Dishonored.Archipelago;

/// <summary>What the apworld writes for this slot. Mirrors contract/slot_data.schema.json.</summary>
public class SlotData
{
    [JsonProperty("format", Required = Required.Always)]
    public required int Format { get; init; }

    [JsonProperty("contract_format", Required = Required.Always)]
    public required int ContractFormat { get; init; }

    [JsonProperty("options", Required = Required.Always)]
    public required SlotOptions Options { get; init; }
}

public class SlotOptions
{
    [JsonProperty("location_groups", Required = Required.Always)]
    public required HashSet<string> LocationGroups { get; init; }

    /// <summary>"items" or "runes".</summary>
    [JsonProperty("power_unlocks", Required = Required.Always)]
    public required string PowerUnlocks { get; init; }

    [JsonProperty("randomize_blink", Required = Required.Always)]
    public required bool RandomizeBlink { get; init; }

    [JsonProperty("randomize_heart", Required = Required.Always)]
    public required bool RandomizeHeart { get; init; }

    /// <summary>"none", "replays" or "missions".</summary>
    [JsonProperty("mission_gating", Required = Required.Always)]
    public required string MissionGating { get; init; }

    /// <summary>"rescue_emily".</summary>
    [JsonProperty("goal", Required = Required.Always)]
    public required string Goal { get; init; }

    [JsonProperty("death_link", Required = Required.Always)]
    public required bool DeathLink { get; init; }
}
