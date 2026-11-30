using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Dishonored.Archipelago;

public sealed class GrantConverter : JsonConverter<Grant>
{
    public override Grant? ReadJson(
        JsonReader reader,
        Type objectType,
        Grant? existingValue,
        bool hasExistingValue,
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
            "GiveRandomBoneCharm" => obj.ToObject<BoneCharmGrant>(serializer),
            "UnlockMission" => obj.ToObject<MissionGrant>(serializer),
            _ => throw new JsonSerializationException($"Invalid call type {callType}"),
        } ?? throw new JsonSerializationException($"Unable to convert call type {callType}");
        return converted;
    }

    public override bool CanWrite => false;

    public override void WriteJson(JsonWriter writer, Grant? value, JsonSerializer serializer)
    {
        throw new NotSupportedException("GrantConverter does not support JSON writes");
    }
}
