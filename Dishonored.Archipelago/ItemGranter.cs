using Archipelago.MultiClient.Net.Models;
using Dishonored.Modding;

namespace Dishonored.Archipelago;

public class ItemGranter(DishonoredGame dishonoredGame, ItemTable itemTable)
{
    private readonly DishonoredGame _dishonoredGame = dishonoredGame;
    private readonly Dictionary<long, ContractItem> _itemsById = itemTable.Items.ToDictionary(item => item.Id);

    public async Task GrantAsync(ItemInfo itemInfo)
    {
        _itemsById.TryGetValue(itemInfo.ItemId, out ContractItem? contractItem);
        if (contractItem is null)
        {
            Console.WriteLine($"Item {itemInfo.ItemName} (ID: {itemInfo.ItemId}) is not in items.json, skipping");
            return;
        }
        switch (contractItem.Grant)
        {
            case AmmoGrant ammo:
                Console.WriteLine($"Would give {ammo.Amount} {ammo.Type} ammo");
                break;
            case ElixirGrant elixir:
                Console.WriteLine($"Would give {elixir.Amount} {elixir.Type} elixir");
                break;
            case CoinsGrant coins:
                await _dishonoredGame.Grants.GiveCoinsAsync(coins.Amount);
                Console.WriteLine($"Gave {coins.Amount} coins");
                break;
            case RunesGrant runes:
                await _dishonoredGame.Grants.GiveRunesAsync(runes.Amount);
                Console.WriteLine($"Gave {runes.Amount} rune{(runes.Amount > 1 ? "s" : "")}");
                break;
            case ItemGrant gameItem:
                Console.WriteLine($"Would give {gameItem.Amount} of item {gameItem.Item}");
                break;
            case PowerGrant power:
                Console.WriteLine($"Would give power {power.Power}");
                break;
            case WeaponGrant weapon:
                Console.WriteLine($"Would give weapon {weapon.Weapon}");
                break;
            case UpgradeGrant upgrade:
                Console.WriteLine($"Would give upgrade {upgrade.Upgrade}");
                break;
            case BoneCharmGrant:
                Console.WriteLine("Would give a random bone charm");
                break;
            case MissionGrant mission:
                Console.WriteLine($"Would unlock mission {mission.Mission}");
                break;
            default:
                Console.WriteLine($"Unknown grant for item {contractItem.Name}");
                break;
        }
    }
}
