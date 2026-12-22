using Dishonored.Modding;
using Dishonored.Modding.Bridge;

namespace Dishonored.Archipelago;

/// <summary>
/// The game actions that giving items needs, one per member. Each does one thing and decides nothing: the granter and the
/// item worker judge the answers. They talk to this interface, so offline checks can give them a fake game.
/// </summary>
/// <remarks>
/// Any member can throw <see cref="BridgeException"/> when the game does not answer. A member that takes a
/// <see cref="SaveMarkerChange"/> throws <see cref="SaveMarkerChangedException"/>, which derives from it, when the game
/// holds another marker; then nothing was given. Every grant is silent: <see cref="ShowPopupAsync"/> is called separately.
/// </remarks>
public interface IItemGame
{
    /// <summary>The name of the save marker the game reads and changes, for building a <see cref="SaveMarkerChange"/>.</summary>
    string MarkerName { get; }

    /// <summary>True when the game is drawing frames, so it is not loading or stuck on a menu.</summary>
    Task<bool> IsDrawingFramesAsync(CancellationToken cancellation = default);

    /// <summary>Reads the marker the game holds now.</summary>
    /// <returns>The marker, or null if the game has none, as in a save made before the mod.</returns>
    Task<Guid?> ReadMarkerAsync();

    /// <summary>Changes the marker to <paramref name="to"/>, but only if it still holds <paramref name="from"/>.</summary>
    /// <exception cref="SaveMarkerChangedException">The game held another marker. Nothing was changed.</exception>
    Task UpdateMarkerGuidAsync(Guid? from, Guid to);

    /// <summary>True while the game holds a backup of the player's gear, as in Flooded District and the Outsider dream.</summary>
    Task<bool> HasInventoryBackupAsync();

    /// <summary>Reads what the player is carrying.</summary>
    Task<PlayerInventory> ReadInventoryAsync();

    /// <summary>Reads the player's powers, upgrades and bone charms.</summary>
    Task<PlayerAbilities> ReadAbilitiesAsync();

    /// <summary>Gives ammo. Without a marker change it is given whatever the marker holds.</summary>
    Task GiveAmmoAsync(AmmoType type, int amount, SaveMarkerChange? marker);

    Task GiveElixirAsync(ElixirType type, int amount, SaveMarkerChange marker);

    Task GiveCoinsAsync(int amount, SaveMarkerChange marker);

    Task GiveRunesAsync(int amount, SaveMarkerChange marker);

    /// <summary>Gives an item by its tweak path, loading its package first if needed.</summary>
    /// <exception cref="BridgeException">The item's package cannot be loaded here.</exception>
    Task GiveItemAsync(string itemPath, int amount, SaveMarkerChange marker);

    /// <summary>Sets a power to <paramref name="level"/>.</summary>
    Task GivePowerAsync(Power power, int level, SaveMarkerChange marker);

    Task GiveWeaponAsync(Weapon weapon, SaveMarkerChange marker);

    /// <summary>Gives an upgrade by its name without the <c>Twk_Upgrade_</c> prefix.</summary>
    Task GiveUpgradeAsync(string upgrade, SaveMarkerChange marker);

    /// <summary>Gives a bone charm at the charm's level.</summary>
    /// <returns>True if the player did not have it at that level before.</returns>
    Task<bool> GiveBoneCharmAsync(BoneCharm charm, SaveMarkerChange marker);

    /// <summary>Shows the pickup popup with a text, an icon from <see cref="GameIcons"/> and a sound from <see cref="GameSounds"/>.</summary>
    Task ShowPopupAsync(string text, string icon, string sound);
}

public class ItemGame(DishonoredGame dishonoredGame, SaveMarker saveMarker) : IItemGame
{
    public string MarkerName => saveMarker.Name;

    public async Task<bool> IsDrawingFramesAsync(CancellationToken cancellation = default)
    {
        return await dishonoredGame.IsDrawingFramesAsync(cancellation);
    }

    public async Task<Guid?> ReadMarkerAsync()
    {
        return await saveMarker.ReadAsync();
    }

    public async Task UpdateMarkerGuidAsync(Guid? from, Guid to)
    {
        await saveMarker.ChangeAsync(from, to);
    }

    public async Task<bool> HasInventoryBackupAsync()
    {
        return await dishonoredGame.Inventory.HasBackupAsync();
    }

    public async Task<PlayerInventory> ReadInventoryAsync()
    {
        return await dishonoredGame.Inventory.ReadAsync();
    }

    public async Task<PlayerAbilities> ReadAbilitiesAsync()
    {
        return await dishonoredGame.Abilities.ReadAsync();
    }

    public async Task GiveAmmoAsync(AmmoType type, int amount, SaveMarkerChange? marker)
    {
        await dishonoredGame.Grants.GiveAmmoAsync(type, amount, false, marker);
    }

    public async Task GiveElixirAsync(ElixirType type, int amount, SaveMarkerChange marker)
    {
        await dishonoredGame.Grants.GiveElixirAsync(type, amount, false, marker);
    }

    public async Task GiveCoinsAsync(int amount, SaveMarkerChange marker)
    {
        await dishonoredGame.Grants.GiveCoinsAsync(amount, false, marker);
    }

    public async Task GiveRunesAsync(int amount, SaveMarkerChange marker)
    {
        await dishonoredGame.Grants.GiveRunesAsync(amount, false, marker);
    }

    public async Task GiveItemAsync(string itemPath, int amount, SaveMarkerChange marker)
    {
        await dishonoredGame.Grants.GiveItemAsync(itemPath, amount, marker, loadPackage: true);
    }

    public async Task GivePowerAsync(Power power, int level, SaveMarkerChange marker)
    {
        await dishonoredGame.Grants.GivePowerAsync(power, level, marker);
    }

    public async Task GiveWeaponAsync(Weapon weapon, SaveMarkerChange marker)
    {
        await dishonoredGame.Grants.GiveWeaponAsync(weapon, marker);
    }

    public async Task GiveUpgradeAsync(string upgrade, SaveMarkerChange marker)
    {
        await dishonoredGame.Grants.GiveUpgradeAsync(upgrade, marker);
    }

    public async Task<bool> GiveBoneCharmAsync(BoneCharm charm, SaveMarkerChange marker)
    {
        return await dishonoredGame.Grants.GiveBoneCharmAsync(charm, false, marker);
    }

    public async Task ShowPopupAsync(string text, string icon, string sound)
    {
        await dishonoredGame.PickupDisplays.ShowPopupAsync(text, icon, sound);
    }
}
