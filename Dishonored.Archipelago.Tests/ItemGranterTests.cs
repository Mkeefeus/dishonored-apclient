using Dishonored.Modding;
using Dishonored.Modding.Bridge;

namespace Dishonored.Archipelago.Tests;

/// <summary>
/// <see cref="ItemGranter"/>'s decisions: which game call an item makes, what it reads from the game first, and when it
/// gives nothing. The game is a <see cref="FakeItemGame"/>, so "given" means the fake recorded the grant.
/// </summary>
public sealed class ItemGranterTests
{
    private const long CoinsId = 1;
    private const long RunesId = 2;
    private const long BoltsId = 3;
    private const long HealthElixirId = 4;
    private const long ManaElixirId = 5;
    private const long BlueprintId = 6;
    private const long BlinkId = 7;
    private const long CrossbowId = 8;
    private const long SwordId = 9;
    private const long UpgradeId = 10;
    private const long CharmId = 11;
    private const long MissionId = 12;

    private const string BlueprintPath = "Blueprints.Some_Blueprint";
    private const int CharmIndex = 2;

    private static readonly ItemTable Table = TestItems.Parse(
        TestItems.Coins(CoinsId, 25),
        TestItems.Runes(RunesId, 1),
        TestItems.Ammo(BoltsId, "Bolt", 4),
        TestItems.Elixir(HealthElixirId, "Health", 1),
        TestItems.Elixir(ManaElixirId, "Mana", 2),
        TestItems.Blueprint(BlueprintId, BlueprintPath),
        TestItems.Power(BlinkId, "Blink", maxCount: 2),
        TestItems.Weapon(CrossbowId, "Crossbow"),
        TestItems.Weapon(SwordId, "Sword"),
        TestItems.Upgrade(UpgradeId, "Armor"),
        TestItems.Charm(CharmId, CharmIndex, maxCount: 2),
        TestItems.Mission(MissionId, 3)
    );

    private readonly FakeItemGame _game = new();
    private readonly ItemGranter _granter;
    private readonly SaveMarkerChange _change = new("SF_Test", null, Guid.NewGuid());

    public ItemGranterTests()
    {
        _granter = new ItemGranter(_game, Table);
    }

    [Fact]
    public async Task An_item_missing_from_the_table_is_not_given()
    {
        GrantResult result = await Grant(999);

        Assert.Equal(GrantResult.NotInJson, result);
        Assert.Empty(_game.Calls);
    }

    // Each grant carries the marker change, so the game moves to the new marker in the same step.
    [Theory]
    [InlineData(CoinsId, "Coins 25")]
    [InlineData(RunesId, "Runes 1")]
    [InlineData(BoltsId, "Ammo Bolt 4")]
    [InlineData(HealthElixirId, "Elixir Health 1")]
    [InlineData(ManaElixirId, "Elixir Mana 2")]
    public async Task A_counted_item_is_given_with_the_marker_change(long id, string given)
    {
        GrantResult result = await Grant(id);

        Assert.Equal(GrantResult.Granted, result);
        Assert.Equal([(given, _change)], _game.Given);
        Assert.Equal(_change.To, _game.Marker);
    }

    [Fact]
    public async Task A_blueprint_the_player_lacks_is_given()
    {
        GrantResult result = await Grant(BlueprintId);

        Assert.Equal(GrantResult.Granted, result);
        Assert.Equal([($"Item {BlueprintPath} 1", _change)], _game.Given);
    }

    // A unique item is read from the game, so an older save that lacks it still gets it, and one that has it does not.
    [Fact]
    public async Task A_blueprint_the_player_has_is_not_given_again()
    {
        _game.Inventory = TestData.Snapshot((BlueprintPath, 1)).Inventory;

        GrantResult result = await Grant(BlueprintId);

        Assert.Equal(GrantResult.AlreadyHad, result);
        Assert.Empty(_game.Given);
        Assert.Null(_game.Marker);
    }

    [Fact]
    public async Task A_blueprint_listed_with_none_left_is_given()
    {
        _game.Inventory = TestData.Snapshot((BlueprintPath, 0)).Inventory;

        GrantResult result = await Grant(BlueprintId);

        Assert.Equal(GrantResult.Granted, result);
        Assert.Single(_game.Given);
    }

    // Powers are progressive: one level more than the player has, read from the game, until the item's max count.
    [Theory]
    [InlineData(0, "Power Blink 1")]
    [InlineData(-1, "Power Blink 1")]
    [InlineData(1, "Power Blink 2")]
    public async Task A_power_goes_up_one_level(int owned, string given)
    {
        HavePower(Power.Blink, owned);

        GrantResult result = await Grant(BlinkId);

        Assert.Equal(GrantResult.Granted, result);
        Assert.Equal([(given, _change)], _game.Given);
    }

    [Fact]
    public async Task A_power_at_its_max_count_is_not_given()
    {
        HavePower(Power.Blink, 2);

        GrantResult result = await Grant(BlinkId);

        Assert.Equal(GrantResult.AlreadyHad, result);
        Assert.Empty(_game.Given);
        Assert.Null(_game.Marker);
    }

    // A weapon that fires something comes with one round of it, given apart from the marker change.
    [Fact]
    public async Task A_crossbow_comes_with_one_bolt()
    {
        GrantResult result = await Grant(CrossbowId);

        Assert.Equal(GrantResult.Granted, result);
        Assert.Equal([("Weapon Crossbow", _change), ("Ammo Bolt 1", null)], _game.Given);
    }

    [Fact]
    public async Task A_sword_comes_with_no_ammo()
    {
        await Grant(SwordId);

        Assert.Equal([("Weapon Sword", _change)], _game.Given);
    }

    // The weapon is in the game by then, so failing to add its ammo does not undo the grant.
    [Fact]
    public async Task A_weapon_whose_ammo_fails_still_counts_as_given()
    {
        _game.BeforeCall = member =>
        {
            if (member == nameof(IItemGame.GiveWeaponAsync))
            {
                _game.FailNext(nameof(IItemGame.GiveAmmoAsync), new BridgeException("no answer"));
            }
        };

        GrantResult result = await Grant(CrossbowId);

        Assert.Equal(GrantResult.Granted, result);
        Assert.Equal([("Weapon Crossbow", _change)], _game.Given);
        Assert.Equal(_change.To, _game.Marker);
    }

    [Fact]
    public async Task An_upgrade_the_player_lacks_is_given()
    {
        GrantResult result = await Grant(UpgradeId);

        Assert.Equal(GrantResult.Granted, result);
        Assert.Equal([("Upgrade Armor", _change)], _game.Given);
    }

    [Fact]
    public async Task An_upgrade_the_player_has_is_not_given_again()
    {
        _game.Abilities = _game.Abilities with { Upgrades = ["Armor"] };

        GrantResult result = await Grant(UpgradeId);

        Assert.Equal(GrantResult.AlreadyHad, result);
        Assert.Empty(_game.Given);
    }

    // Like powers, each copy of a charm gives one level more than the player has, up to the item's max count.
    [Theory]
    [InlineData(0, "Charm 2 1")]
    [InlineData(1, "Charm 2 2")]
    public async Task A_charm_goes_up_one_level(int owned, string given)
    {
        if (owned > 0)
        {
            HaveCharm(owned);
        }

        GrantResult result = await Grant(CharmId);

        Assert.Equal(GrantResult.Granted, result);
        Assert.Equal([(given, _change)], _game.Given);
    }

    // The level is capped, so the game is asked for the top level again and reports that the player has it.
    [Fact]
    public async Task A_charm_at_its_max_count_is_not_given()
    {
        HaveCharm(2);

        GrantResult result = await Grant(CharmId);

        Assert.Equal(GrantResult.AlreadyHad, result);
        Assert.Empty(_game.Given);
        Assert.Null(_game.Marker);
    }

    // Mission access is the client's own state: nothing is asked of the game.
    [Fact]
    public async Task A_mission_changes_nothing_in_the_game()
    {
        GrantResult result = await Grant(MissionId);

        Assert.Equal(GrantResult.ClientOnly, result);
        Assert.Empty(_game.Calls);
    }

    // The game held another marker (a save was loaded), so nothing was given. The worker decides what to do.
    [Fact]
    public async Task A_marker_mismatch_is_passed_up_with_nothing_given()
    {
        _game.Marker = Guid.NewGuid();

        await Assert.ThrowsAsync<SaveMarkerChangedException>(() => Grant(CoinsId));

        Assert.Empty(_game.Given);
    }

    [Fact]
    public async Task A_popup_shows_the_item_name()
    {
        await _granter.NotifyAsync(new ReceivedItem(0, CoinsId, "Pile of coins"));

        Assert.Equal(["Pile of coins"], _game.Popups);
    }

    [Fact]
    public async Task An_item_missing_from_the_table_gets_no_popup()
    {
        await _granter.NotifyAsync(new ReceivedItem(0, 999, "Mystery"));

        Assert.Empty(_game.Calls);
    }

    private Task<GrantResult> Grant(long id) => _granter.GrantAsync(new ReceivedItem(0, id, $"Item {id}"), _change);

    private void HavePower(Power power, int level) =>
        _game.Abilities = _game.Abilities with { Powers = new Dictionary<Power, int> { [power] = level } };

    private void HaveCharm(int level) =>
        _game.Abilities = _game.Abilities with { Charms = [new BoneCharm(CharmIndex, level)] };
}
