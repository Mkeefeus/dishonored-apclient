namespace Dishonored.Archipelago;

/// <summary>
/// An item the server sent to this slot. Plain values copied from the server's item info, so offline checks can make one.
/// </summary>
/// <param name="Index">Its place in the slot's list of received items. Unique per item, and the key of the item history.</param>
/// <param name="ItemId">Its ID in contract/items.json.</param>
/// <param name="ItemName">Its name, for the log and the popup.</param>
public record ReceivedItem(long Index, long ItemId, string ItemName);
