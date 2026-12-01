using Archipelago.MultiClient.Net.Models;
using Dishonored.Modding;

namespace Dishonored.Archipelago;

public class ItemGranter(DishonoredGame dishonoredGame, ItemTable itemTable)
{
    private readonly DishonoredGame _dishonoredGame = dishonoredGame;
    private readonly Dictionary<long, ContractItem> _itemsById = itemTable.Items.ToDictionary(item => item.Id);

    public async Task<bool> GrantAsync(ItemInfo itemInfo)
    {
        _itemsById.TryGetValue(itemInfo.ItemId, out ContractItem? contractItem);
        if (contractItem is null)
        {
            Console.WriteLine($"Item {itemInfo.ItemName} (ID: {itemInfo.ItemId}) is not in items.json, skipping");
            return false;
        }
        bool retVal = false;
        switch (contractItem.Grant)
        {
            case AmmoGrant ammo:
                Console.WriteLine($"Would give {ammo.Amount} {ammo.Type} ammo");
                break;
            case ElixirGrant elixir:
                Console.WriteLine($"Would give {elixir.Amount} {elixir.Type} elixir");
                break;
            case CoinsGrant coins:
                await _dishonoredGame.Grants.GiveCoinsAsync(coins.Amount, false);
                Console.WriteLine($"Gave {coins.Amount} coins");
                retVal = true;
                break;
            case RunesGrant runes:
                await _dishonoredGame.Grants.GiveRunesAsync(runes.Amount, false);
                Console.WriteLine($"Gave {runes.Amount} rune{(runes.Amount > 1 ? "s" : "")}");
                retVal = true;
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
            case BoneCharmGrant charmData:
                int level = await NextCharmLevelAsync(charmData.Index, contractItem.MaxCount ?? 1);
                BoneCharm boneCharm = new(charmData.Index, level);
                bool isNew = await _dishonoredGame.Grants.GiveBoneCharmAsync(boneCharm, false);
                Console.WriteLine($"{(isNew ? "Gave" : "Already had")} bone charm {contractItem.Name} (level {level})");
                retVal = true;
                break;
            case MissionGrant mission:
                Console.WriteLine($"Would unlock mission {mission.Mission}");
                break;
            default:
                Console.WriteLine($"Unknown grant for item {contractItem.Name}");
                break;
        }
        return retVal;
    }

    /// <summary>
    /// The level the next copy of a charm gives: one more than the player has, up to its highest level. It is read from
    /// the game, so it is still right after an older save is loaded.
    /// </summary>
    private async Task<int> NextCharmLevelAsync(int index, int maxLevel)
    {
        PlayerAbilities abilities = await _dishonoredGame.Abilities.ReadAsync();
        int currentLevel = abilities
            .Charms.Where(charm => charm.Index == index)
            .Select(charm => charm.Level)
            .DefaultIfEmpty(0)
            .Max();
        return Math.Min(currentLevel + 1, maxLevel);
    }

    public async Task NotifyAsync(ItemInfo itemInfo)
    {
        if (!_itemsById.TryGetValue(itemInfo.ItemId, out ContractItem? contractItem))
        {
            return;
        }
        (string icon, string sound) = contractItem.Grant switch
        {
            AmmoGrant ammo => (AmmoIcon(ammo.Type), GameSounds.Ammo),
            ElixirGrant { Type: ElixirType.Health } => (GameIcons.HealthElixir, GameSounds.Elixir),
            ElixirGrant => (GameIcons.ManaElixir, GameSounds.Elixir),
            CoinsGrant => (GameIcons.Coin, GameSounds.Coin),
            RunesGrant => (GameIcons.Rune, GameSounds.Rune),
            ItemGrant gameItem when gameItem.Item.Contains("RewireTool") => (GameIcons.RewireTool, GameSounds.Generic),
            ItemGrant => (GameIcons.Blueprint, GameSounds.Generic),
            PowerGrant power => (GameIcons.ForPower(power.Power), GameSounds.Rune),
            WeaponGrant weapon => (WeaponIcon(weapon.Weapon), GameSounds.Generic),
            UpgradeGrant upgrade => (UpgradeIcon(upgrade.Upgrade), GameSounds.Confirmation),
            BoneCharmGrant => (GameIcons.BoneCharm, GameSounds.BoneCharm),
            MissionGrant => (GameIcons.Key, GameSounds.NewObjective),
            _ => (GameIcons.Coin, GameSounds.Notification),
        };
        await _dishonoredGame.PickupDisplays.ShowPopupAsync(itemInfo.ItemName, icon, sound);
    }

    private static string AmmoIcon(AmmoType type) =>
        type switch
        {
            AmmoType.Bullet => GameIcons.Bullets,
            AmmoType.ExplosiveBullet => GameIcons.ExplosiveBullets,
            AmmoType.Bolt => GameIcons.Bolts,
            AmmoType.SleepDart => GameIcons.SleepDarts,
            AmmoType.IncendiaryBolt => GameIcons.IncendiaryBolts,
            AmmoType.SpringRazor => GameIcons.SpringRazor,
            AmmoType.Grenade => GameIcons.Grenade,
            AmmoType.StickyGrenade => GameIcons.StickyGrenade,
            _ => GameIcons.Bullets,
        };

    private static string WeaponIcon(Weapon weapon) =>
        weapon switch
        {
            Weapon.Sword => GameIcons.Sword,
            Weapon.Crossbow => GameIcons.Crossbow,
            Weapon.Pistol => GameIcons.Pistol,
            Weapon.Grenade => GameIcons.Grenade,
            Weapon.SpringRazor => GameIcons.SpringRazor,
            _ => GameIcons.Sword,
        };

    private static string UpgradeIcon(string upgrade) =>
        upgrade switch
        {
            "AmmoPouch2" => GameIcons.UpgradeBulletCapacity1,
            "AmmoPouch4" => GameIcons.UpgradeBulletCapacity2,
            "Armor" => GameIcons.UpgradeArmor,
            "BoneCharms" => GameIcons.UpgradeBoneCharmCapacity1,
            "BoneCharms2" => GameIcons.UpgradeBoneCharmCapacity2,
            "Crossbow_Accuracy" => GameIcons.UpgradeCrossbowAccuracy,
            "Crossbow_Range" => GameIcons.UpgradeCrossbowRange,
            "Crossbow_ReloadSpeed" => GameIcons.UpgradeCrossbowReload,
            "GrenadeBelt" => GameIcons.UpgradeGrenadeCapacity,
            "Gun_Explosive" => GameIcons.UpgradePistolExplosiveBullets,
            "InstantSleepArrow" => GameIcons.UpgradeInstantSleepDart,
            "Pistol" => GameIcons.UpgradePistol,
            "PistolMagazine1" => GameIcons.UpgradePistolMagazine1,
            "PistolMagazine2" => GameIcons.UpgradePistolMagazine2,
            "PistolMagazine3" => GameIcons.UpgradePistolMagazine3,
            "PistolReloadSpeed1" => GameIcons.UpgradePistolReload1,
            "PistolReloadSpeed2" => GameIcons.UpgradePistolReload2,
            "Pistol_Accuracy1" => GameIcons.UpgradePistolAccuracy1,
            "Pistol_Accuracy2" => GameIcons.UpgradePistolAccuracy2,
            "QuiverCapacity2" => GameIcons.UpgradeBoltCapacity1,
            "QuiverCapacity4" => GameIcons.UpgradeBoltCapacity2,
            "SilentRunning" => GameIcons.UpgradeBootStealth1,
            "SilentSprinting" => GameIcons.UpgradeBootStealth2,
            "SpringRazor" => GameIcons.UpgradeSpringRazorRadius,
            "SpringRazorPouch" => GameIcons.UpgradeSpringRazorQuantity,
            "Spyglass1" => GameIcons.UpgradeOptics1,
            "Spyglass2" => GameIcons.UpgradeOptics2,
            "StickyGrenade" => GameIcons.UpgradeStickyGrenades,
            "Sword" => GameIcons.UpgradeSwordCrossing,
            _ => GameIcons.Blueprint,
        };
}
