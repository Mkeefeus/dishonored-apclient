using Newtonsoft.Json;

namespace Dishonored.Archipelago.Tests;

/// <summary>The item table built into the client from contract/items.json, and reading one from text.</summary>
public sealed class ItemTableTests
{
    // Fails when a copied contract uses a call, an enum name or a field the client does not know yet.
    [Fact]
    public void The_built_in_table_loads()
    {
        ItemTable table = ItemTable.Load();

        Assert.Equal(1, table.Format);
        Assert.NotEmpty(table.Items);
        Assert.All(table.Items, item => Assert.Same(item, table.ItemsById[item.Id]));
    }

    [Fact]
    public void A_parsed_table_finds_its_items_by_ID()
    {
        ItemTable table = ItemTable.Parse(TestItems.Table(TestItems.Coins(7, 5), TestItems.Runes(9, 1)));

        Assert.Equal("Coins 7", table.ItemsById[7].Name);
        Assert.IsType<RunesGrant>(table.ItemsById[9].Grant);
    }

    [Fact]
    public void Another_format_version_is_rejected()
    {
        string json = TestItems.Table(TestItems.Coins(7, 5)).Replace("\"format\": 1", "\"format\": 2");

        Assert.Throws<NotSupportedException>(() => ItemTable.Parse(json));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"format": 1}""")]
    [InlineData("""{"items": []}""")]
    public void Text_that_is_not_a_table_is_rejected(string json)
    {
        Assert.ThrowsAny<JsonException>(() => ItemTable.Parse(json));
    }

    [Fact]
    public void Two_items_with_one_ID_are_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            ItemTable.Parse(TestItems.Table(TestItems.Coins(7, 5), TestItems.Coins(7, 9)))
        );
    }
}
