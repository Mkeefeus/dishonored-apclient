using Dishonored.Modding;

namespace Dishonored.Archipelago;

public enum GrantResult
{
    NotGranted,
    NotInJson,
    NotImplemented,
    AlreadyHad,
    Granted,

    /// <summary>Client state only, such as mission access: nothing changed in the game, but the player gets a popup.</summary>
    ClientOnly,
}

public class ItemGranter(IItemGame game, ItemTable itemTable)
{
    public async Task<GrantResult> GrantAsync(ReceivedItem item, SaveMarkerChange saveMarker)
    {
        itemTable.ItemsById.TryGetValue(item.ItemId, out ContractItem? contractItem);
        if (contractItem is null)
        {
            Log.Warning($"{item.ItemName} (ID {item.ItemId}) is not in items.json");
            return GrantResult.NotInJson;
        }
        switch (contractItem.Grant)
        {
            case AmmoGrant ammo:
                await game.GiveAmmoAsync(ammo.Type, ammo.Amount, saveMarker);
                Log.Info($"Gave {ammo.Amount} {ammo.Type}");
                return GrantResult.Granted;
            case ElixirGrant elixir:
                await game.GiveElixirAsync(elixir.Type, elixir.Amount, saveMarker);
                Log.Info($"Gave {elixir.Amount} {elixir.Type} elixir{(elixir.Amount > 1 ? "s" : "")}");
                return GrantResult.Granted;
            case CoinsGrant coins:
                await game.GiveCoinsAsync(coins.Amount, saveMarker);
                Log.Info($"Gave {coins.Amount} coins");
                return GrantResult.Granted;
            case RunesGrant runes:
                await game.GiveRunesAsync(runes.Amount, saveMarker);
                Log.Info($"Gave {runes.Amount} rune{(runes.Amount > 1 ? "s" : "")}");
                return GrantResult.Granted;
            case ItemGrant gameItem:
                // A unique item (a blueprint) is read from the game, so a save from before it still gets it.
                if (contractItem.Unique && await HasJournalItemAsync(gameItem.Item))
                {
                    Log.Info($"Already had {contractItem.Name}");
                    return GrantResult.AlreadyHad;
                }
                // Throws a BridgeException if the item's package is not loaded here; the worker tries again later.
                await game.GiveItemAsync(gameItem.Item, gameItem.Amount, saveMarker);
                Log.Info($"Gave {gameItem.Amount} x {contractItem.Name}");
                return GrantResult.Granted;
            case PowerGrant power:
                // Progressive: one level more than the player has, read from the game like charms.
                int maxPowerLevel = contractItem.MaxCount ?? 1;
                PlayerAbilities abilities = await game.ReadAbilitiesAsync();
                int powerLevel = abilities.Powers.GetValueOrDefault(power.Power);
                if (powerLevel >= maxPowerLevel)
                {
                    Log.Info($"Already had {power.Power} at level {powerLevel}");
                    return GrantResult.AlreadyHad;
                }
                int nextPowerLevel = Math.Max(powerLevel, 0) + 1;
                await game.GivePowerAsync(power.Power, nextPowerLevel, saveMarker);
                Log.Info($"Gave {power.Power} level {nextPowerLevel}");
                return GrantResult.Granted;
            case WeaponGrant weapon:
                // The library's weapon grant has no popup; NotifyAsync shows one.
                await game.GiveWeaponAsync(weapon.Weapon, saveMarker);
                // Grant 1 ammo for weapon when applicable
                if (WeaponAmmo(weapon.Weapon) is AmmoType ammoType)
                {
                    try
                    {
                        await game.GiveAmmoAsync(ammoType, 1, null);
                    }
                    catch
                    {
                        Log.Warning($"Failed to give ammo for {weapon.Weapon}");
                    }
                }

                Log.Info($"Gave weapon {weapon.Weapon}");
                return GrantResult.Granted;
            case UpgradeGrant upgrade:
                // Read from the game, so a save loaded from before the upgrade still gets it.
                PlayerAbilities owned = await game.ReadAbilitiesAsync();
                if (owned.Upgrades.Contains(upgrade.Upgrade))
                {
                    Log.Info($"Already had upgrade {upgrade.Upgrade}");
                    return GrantResult.AlreadyHad;
                }
                await game.GiveUpgradeAsync(upgrade.Upgrade, saveMarker);
                Log.Info($"Gave upgrade {upgrade.Upgrade}");
                return GrantResult.Granted;
            case BoneCharmGrant charmData:
                int level = await NextCharmLevelAsync(charmData.Index, contractItem.MaxCount ?? 1);
                BoneCharm boneCharm = new(charmData.Index, level);
                bool isNew = await game.GiveBoneCharmAsync(boneCharm, saveMarker);
                Log.Info($"{(isNew ? "Gave" : "Already had")} bone charm {contractItem.Name} (level {level})");
                return isNew ? GrantResult.Granted : GrantResult.AlreadyHad;
            case MissionGrant mission:
                // Mission access is the client's own state, not the game's: it is whether the server's received items
                // include this one, so it never rewinds with a save. Nothing changes in the game.
                Log.Info($"Mission {mission.Mission} unlocked");
                return GrantResult.ClientOnly;
            default:
                Log.Error(
                    $"No grant handler for {contractItem.Name} ({contractItem.Grant?.GetType().Name ?? "no grant"})"
                );
                return GrantResult.NotGranted;
        }
    }

    public async Task NotifyAsync(ReceivedItem item)
    {
        if (!itemTable.ItemsById.TryGetValue(item.ItemId, out ContractItem? contractItem))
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
        await game.ShowPopupAsync(item.ItemName, icon, sound);
    }

    private async Task<bool> HasJournalItemAsync(string itemPath)
    {
        PlayerInventory inventory = await game.ReadInventoryAsync();
        return inventory.Items.Any(item => item.Item == itemPath && item.Quantity > 0);
    }

    private static AmmoType? WeaponAmmo(Weapon weapon) =>
        weapon switch
        {
            Weapon.Crossbow => AmmoType.Bolt,
            Weapon.Pistol => AmmoType.Bullet,
            Weapon.Grenade => AmmoType.Grenade,
            Weapon.SpringRazor => AmmoType.SpringRazor,
            _ => null,
        };

    /// <summary>
    /// The level the next copy of a charm gives: one more than the player has, up to its highest level. It is read from
    /// the game, so it is still right after an older save is loaded.
    /// </summary>
    private async Task<int> NextCharmLevelAsync(int index, int maxLevel)
    {
        PlayerAbilities abilities = await game.ReadAbilitiesAsync();
        int currentLevel = abilities
            .Charms.Where(charm => charm.Index == index)
            .Select(charm => charm.Level)
            .DefaultIfEmpty(0)
            .Max();
        return Math.Min(currentLevel + 1, maxLevel);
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
