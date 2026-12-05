using Dishonored.Modding;

using Newtonsoft.Json;

namespace Dishonored.Archipelago;

/// <summary>What receiving an item does. There is one subclass for each "call" in contract/items.json.</summary>
public abstract class Grant { }

public sealed class AmmoGrant : Grant
{
    [JsonProperty("type", Required = Required.Always)]
    public required AmmoType Type { get; init; }

    [JsonProperty("amount", Required = Required.Always)]
    public required int Amount { get; init; }
}

public sealed class ElixirGrant : Grant
{
    [JsonProperty("type", Required = Required.Always)]
    public required ElixirType Type { get; init; }

    [JsonProperty("amount", Required = Required.Always)]
    public required int Amount { get; init; }
}

public sealed class CoinsGrant : Grant
{
    [JsonProperty("amount", Required = Required.Always)]
    public required int Amount { get; init; }
}

public sealed class RunesGrant : Grant
{
    [JsonProperty("amount", Required = Required.Always)]
    public required int Amount { get; init; }
}

public sealed class ItemGrant : Grant
{
    /// <summary>The item's tweak path.</summary>
    [JsonProperty("item", Required = Required.Always)]
    public required string Item { get; init; }

    [JsonProperty("amount", Required = Required.Always)]
    public required int Amount { get; init; }
}

public sealed class PowerGrant : Grant
{
    [JsonProperty("power", Required = Required.Always)]
    public required Power Power { get; init; }
}

public sealed class WeaponGrant : Grant
{
    [JsonProperty("weapon", Required = Required.Always)]
    public required Weapon Weapon { get; init; }
}

public sealed class UpgradeGrant : Grant
{
    /// <summary>The upgrade's name without its "Twk_Upgrade_" prefix.</summary>
    [JsonProperty("upgrade", Required = Required.Always)]
    public required string Upgrade { get; init; }
}

public sealed class BoneCharmGrant : Grant
{
    /// <summary>The charm's number, as in <see cref="BoneCharm.Index"/>. Its level is not part of the grant.</summary>
    [JsonProperty("index", Required = Required.Always)]
    public required int Index { get; init; }
}

public sealed class MissionGrant : Grant
{
    /// <summary>The mission number, 1 to 8.</summary>
    [JsonProperty("mission", Required = Required.Always)]
    public required int Mission { get; init; }
}
