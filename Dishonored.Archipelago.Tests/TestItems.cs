namespace Dishonored.Archipelago.Tests;

/// <summary>
/// Small item tables written as items.json text, read with <see cref="ItemTable.Parse"/>. Each item gets a name made from
/// its kind and ID, such as "Coins 7", so a test can find it in the log or a popup.
/// </summary>
internal static class TestItems
{
    public static string Table(params string[] items) => $$"""{"format": 1, "items": [{{string.Join(", ", items)}}]}""";

    public static ItemTable Parse(params string[] items) => ItemTable.Parse(Table(items));

    public static string Coins(long id, int amount) =>
        Item(id, "Coins", "coins", $$"""{"call": "GiveCoins", "amount": {{amount}}}""");

    public static string Runes(long id, int amount) =>
        Item(id, "Runes", "runes", $$"""{"call": "GiveRunes", "amount": {{amount}}}""");

    public static string Ammo(long id, string type, int amount) =>
        Item(id, "Ammo", "ammo", $$"""{"call": "GiveAmmo", "type": "{{type}}", "amount": {{amount}}}""");

    public static string Elixir(long id, string type, int amount) =>
        Item(id, "Elixir", "elixirs", $$"""{"call": "GiveElixir", "type": "{{type}}", "amount": {{amount}}}""");

    public static string Blueprint(long id, string path) =>
        Item(
            id,
            "Blueprint",
            "blueprints",
            $$"""{"call": "GiveItem", "item": "{{path}}", "amount": 1}""",
            unique: true
        );

    public static string Power(long id, string power, int maxCount) =>
        Item(id, "Power", "powers", $$"""{"call": "GivePower", "power": "{{power}}"}""", maxCount);

    public static string Weapon(long id, string weapon) =>
        Item(id, "Weapon", "weapons", $$"""{"call": "GiveWeapon", "weapon": "{{weapon}}"}""");

    public static string Upgrade(long id, string upgrade) =>
        Item(id, "Upgrade", "upgrades", $$"""{"call": "GiveUpgrade", "upgrade": "{{upgrade}}"}""");

    public static string Charm(long id, int index, int maxCount) =>
        Item(id, "Charm", "charms", $$"""{"call": "GiveBoneCharm", "index": {{index}}}""", maxCount);

    public static string Mission(long id, int mission) =>
        Item(id, "Mission", "missions", $$"""{"call": "UnlockMission", "mission": {{mission}}}""");

    private static string Item(
        long id,
        string kind,
        string group,
        string grant,
        int? maxCount = null,
        bool unique = false
    )
    {
        string maxCountField = maxCount is int max ? $", \"max_count\": {max}" : "";
        string uniqueField = unique ? ", \"unique\": true" : "";
        return $$"""
            {"id": {{id}}, "name": "{{kind}} {{id}}", "key": "{{group}}_{{id}}", "group": "{{group}}", "class": "filler", "grant": {{grant}}{{maxCountField}}{{uniqueField}}}
            """;
    }
}
