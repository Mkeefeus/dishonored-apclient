using Dishonored.Modding;

namespace Dishonored.Archipelago;

public static class ReplayOutcome
{
    public static PlayerSnapshot From(
        PlayerSnapshot hubSnapshot,
        PlayerSnapshot? startSnapshotNullable,
        PlayerSnapshot endSnapshot
    )
    {
        if (startSnapshotNullable is not PlayerSnapshot startSnapshot)
        {
            Log.Warning("Replay Outcome: Unable to determine expended items from replay");
            return endSnapshot;
        }
        List<InventoryItem> zeros = [];
        foreach (InventoryItem hubItem in hubSnapshot.Inventory.Items)
        {
            bool hadAtStart = startSnapshot.Inventory.Items.Any(startItem =>
                startItem.Item == hubItem.Item && startItem.Quantity > 0
            );
            bool hasAtEnd = endSnapshot.Inventory.Items.Any(endItem => endItem.Item == hubItem.Item);
            if (hadAtStart && !hasAtEnd)
            {
                zeros.Add(hubItem with { Quantity = 0 });
            }
        }
        return endSnapshot with
        {
            Inventory = endSnapshot.Inventory with { Items = [.. endSnapshot.Inventory.Items, .. zeros] },
        };
    }
}
