using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Dishonored.Archipelago;

/// <summary>Reads a <see cref="Grant"/> as the subclass its "call" names.</summary>
/// <remarks>
/// It claims <see cref="Grant"/> only, not its subclasses, so it can read a subclass with the same serializer without
/// calling itself. That also makes it safe to add to a serializer's converters instead of the property.
/// </remarks>
public sealed class GrantConverter : JsonConverter
{
    public override bool CanWrite => false;

    public override bool CanConvert(Type objectType) => objectType == typeof(Grant);

    public override object? ReadJson(
        JsonReader reader,
        Type objectType,
        object? existingValue,
        JsonSerializer serializer
    )
    {
        JObject obj = JObject.Load(reader);
        string callType = (string?)obj["call"] ?? throw new JsonSerializationException("Call type not found");
        Grant converted = callType switch
        {
            "GiveAmmo" => (Grant?)obj.ToObject<AmmoGrant>(serializer),
            "GiveElixir" => obj.ToObject<ElixirGrant>(serializer),
            "GiveCoins" => obj.ToObject<CoinsGrant>(serializer),
            "GiveRunes" => obj.ToObject<RunesGrant>(serializer),
            "GiveItem" => obj.ToObject<ItemGrant>(serializer),
            "GivePower" => obj.ToObject<PowerGrant>(serializer),
            "GiveWeapon" => obj.ToObject<WeaponGrant>(serializer),
            "GiveUpgrade" => obj.ToObject<UpgradeGrant>(serializer),
            "GiveBoneCharm" => obj.ToObject<BoneCharmGrant>(serializer),
            "UnlockMission" => obj.ToObject<MissionGrant>(serializer),
            _ => throw new JsonSerializationException($"Invalid call type {callType}"),
        } ?? throw new JsonSerializationException($"Unable to convert call type {callType}");
        return converted;
    }

    public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
    {
        throw new NotSupportedException("GrantConverter does not support JSON writes");
    }
}
