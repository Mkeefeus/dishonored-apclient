namespace Dishonored.Archipelago.Tests;

/// <summary>The item table built into the client from contract/items.json.</summary>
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
}
