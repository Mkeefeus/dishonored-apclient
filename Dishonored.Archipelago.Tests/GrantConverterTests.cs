using Newtonsoft.Json;

namespace Dishonored.Archipelago.Tests;

/// <summary>
/// Reading an item's grant by its "call". Most tests read grants inside a <see cref="ContractItem"/>, whose property
/// carries the converter, as the client reads them.
/// </summary>
public sealed class GrantConverterTests
{
    [Theory]
    [InlineData("""{"call": "GiveAmmo", "type": "Bolt", "amount": 1}""", typeof(AmmoGrant))]
    [InlineData("""{"call": "GiveElixir", "type": "Health", "amount": 1}""", typeof(ElixirGrant))]
    [InlineData("""{"call": "GiveCoins", "amount": 10}""", typeof(CoinsGrant))]
    [InlineData("""{"call": "GiveRunes", "amount": 1}""", typeof(RunesGrant))]
    [InlineData("""{"call": "GiveItem", "item": "Some.Item", "amount": 1}""", typeof(ItemGrant))]
    [InlineData("""{"call": "GivePower", "power": "Agility"}""", typeof(PowerGrant))]
    [InlineData("""{"call": "GiveWeapon", "weapon": "Crossbow"}""", typeof(WeaponGrant))]
    [InlineData("""{"call": "GiveUpgrade", "upgrade": "AmmoPouch2"}""", typeof(UpgradeGrant))]
    [InlineData("""{"call": "GiveBoneCharm", "index": 0}""", typeof(BoneCharmGrant))]
    [InlineData("""{"call": "UnlockMission", "mission": 1}""", typeof(MissionGrant))]
    public void Each_call_becomes_its_grant(string grant, Type expected)
    {
        Assert.IsType(expected, ReadGrant(grant));
    }

    [Theory]
    [InlineData("""{"call": "GiveCake", "amount": 1}""")]
    [InlineData("""{"amount": 1}""")]
    [InlineData("""{"call": "GiveAmmo", "type": "Bolt"}""")]
    public void A_grant_that_does_not_fit_its_call_is_rejected(string grant)
    {
        Assert.ThrowsAny<JsonException>(() => ReadGrant(grant));
    }

    // It reads the subclass with the same serializer, so claiming the subclasses too would make it call itself.
    [Fact]
    public void Only_the_base_grant_is_claimed()
    {
        GrantConverter converter = new();

        Assert.True(converter.CanConvert(typeof(Grant)));
        Assert.False(converter.CanConvert(typeof(AmmoGrant)));
    }

    [Fact]
    public void The_converter_also_works_when_given_to_the_serializer()
    {
        Grant? grant = JsonConvert.DeserializeObject<Grant>(
            """{"call": "GiveAmmo", "type": "Bolt", "amount": 3}""",
            new GrantConverter()
        );

        AmmoGrant ammo = Assert.IsType<AmmoGrant>(grant);
        Assert.Equal(Dishonored.Modding.AmmoType.Bolt, ammo.Type);
        Assert.Equal(3, ammo.Amount);
    }

    private static Grant ReadGrant(string grant) =>
        JsonConvert
            .DeserializeObject<ContractItem>(
                $$"""{"id": 1, "name": "Test", "key": "test", "group": "test", "class": "filler", "grant": {{grant}} }"""
            )!
            .Grant;
}
