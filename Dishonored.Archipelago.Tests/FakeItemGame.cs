using Dishonored.Modding;

namespace Dishonored.Archipelago.Tests;

/// <summary>
/// An <see cref="IItemGame"/> held in memory. It records every call, can fail any call on demand, and decides nothing: a
/// grant with a marker change checks and moves <see cref="Marker"/> the way the real game does, and powers, upgrades,
/// charms and items are added to the player so a later read sees them.
/// </summary>
public sealed class FakeItemGame : IItemGame
{
    private readonly Dictionary<string, Queue<Exception>> _failures = [];
    private readonly Dictionary<string, Queue<Exception>> _failuresAfter = [];

    /// <summary>The marker name the fake reports. Only grants' marker changes carry it; the fake checks their IDs.</summary>
    public string MarkerName => "SF_Test";

    /// <summary>The marker the game holds. Null for none.</summary>
    public Guid? Marker { get; set; }

    /// <summary>False while the game is loading or on a menu.</summary>
    public bool IsDrawingFrames { get; set; } = true;

    /// <summary>True while the game holds a backup of the stripped gear.</summary>
    public bool HasInventoryBackup { get; set; }

    public PlayerInventory Inventory { get; set; } = TestData.Snapshot().Inventory;

    public PlayerAbilities Abilities { get; set; } = TestData.Snapshot().Abilities;

    /// <summary>Every call made, by member name, in order. Failed calls are listed too.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>
    /// Every grant that happened, in order, as text such as "Coins 5" or "Power Blink 2", with the marker change it came
    /// with. A grant that failed before it ran is not here.
    /// </summary>
    public List<(string What, SaveMarkerChange? Marker)> Given { get; } = [];

    /// <summary>The text of every popup shown, in order.</summary>
    public List<string> Popups { get; } = [];

    /// <summary>
    /// Runs at the start of every call, before any failure, with the member's name. Use it to change the game behind the
    /// caller's back, for example to load another save.
    /// </summary>
    public Action<string>? BeforeCall { get; set; }

    /// <summary>Makes the next call to <paramref name="member"/> throw <paramref name="exception"/> without doing anything.</summary>
    public void FailNext(string member, Exception exception) => Enqueue(_failures, member, exception);

    /// <summary>
    /// Makes the next call to <paramref name="member"/> do its work and then throw <paramref name="exception"/>, like a
    /// grant that ran in the game but whose answer was lost.
    /// </summary>
    public void FailAfterNext(string member, Exception exception) => Enqueue(_failuresAfter, member, exception);

    /// <summary>How many times <paramref name="member"/> was called.</summary>
    public int CallCount(string member) => Calls.Count(c => c == member);

    public Task<bool> IsDrawingFramesAsync(CancellationToken cancellation = default) =>
        Run(nameof(IsDrawingFramesAsync), () => IsDrawingFrames);

    public Task<Guid?> ReadMarkerAsync() => Run(nameof(ReadMarkerAsync), () => Marker);

    public Task UpdateMarkerGuidAsync(Guid? from, Guid to) => Run(nameof(UpdateMarkerGuidAsync), () => Move(from, to));

    public Task<bool> HasInventoryBackupAsync() => Run(nameof(HasInventoryBackupAsync), () => HasInventoryBackup);

    public Task<PlayerInventory> ReadInventoryAsync() => Run(nameof(ReadInventoryAsync), () => Inventory);

    public Task<PlayerAbilities> ReadAbilitiesAsync() => Run(nameof(ReadAbilitiesAsync), () => Abilities);

    public Task GiveAmmoAsync(AmmoType type, int amount, SaveMarkerChange? marker) =>
        Grant(nameof(GiveAmmoAsync), $"Ammo {type} {amount}", marker, () => { });

    public Task GiveElixirAsync(ElixirType type, int amount, SaveMarkerChange marker) =>
        Grant(nameof(GiveElixirAsync), $"Elixir {type} {amount}", marker, () => { });

    public Task GiveCoinsAsync(int amount, SaveMarkerChange marker) =>
        Grant(nameof(GiveCoinsAsync), $"Coins {amount}", marker, () => { });

    public Task GiveRunesAsync(int amount, SaveMarkerChange marker) =>
        Grant(nameof(GiveRunesAsync), $"Runes {amount}", marker, () => { });

    public Task GiveItemAsync(string itemPath, int amount, SaveMarkerChange marker) =>
        Grant(nameof(GiveItemAsync), $"Item {itemPath} {amount}", marker, () =>
            Inventory = Inventory with { Items = [.. Inventory.Items, new InventoryItem(itemPath, amount)] }
        );

    public Task GivePowerAsync(Power power, int level, SaveMarkerChange marker) =>
        Grant(nameof(GivePowerAsync), $"Power {power} {level}", marker, () =>
            Abilities = Abilities with { Powers = new Dictionary<Power, int>(Abilities.Powers) { [power] = level } }
        );

    public Task GiveWeaponAsync(Weapon weapon, SaveMarkerChange marker) =>
        Grant(nameof(GiveWeaponAsync), $"Weapon {weapon}", marker, () => { });

    public Task GiveUpgradeAsync(string upgrade, SaveMarkerChange marker) =>
        Grant(nameof(GiveUpgradeAsync), $"Upgrade {upgrade}", marker, () =>
            Abilities = Abilities with { Upgrades = [.. Abilities.Upgrades, upgrade] }
        );

    // Like the library: a charm already owned at this level or higher gives nothing and leaves the marker alone.
    public async Task<bool> GiveBoneCharmAsync(BoneCharm charm, SaveMarkerChange marker)
    {
        if (Abilities.Charms.Any(have => have.Index == charm.Index && have.Level >= charm.Level))
        {
            await Run(nameof(GiveBoneCharmAsync), () => { });
            return false;
        }
        await Grant(nameof(GiveBoneCharmAsync), $"Charm {charm.Index} {charm.Level}", marker, () =>
            Abilities = Abilities with { Charms = [.. Abilities.Charms.Where(c => c.Index != charm.Index), charm] }
        );
        return true;
    }

    public Task ShowPopupAsync(string text, string icon, string sound) =>
        Run(nameof(ShowPopupAsync), () => Popups.Add(text));

    private static void Enqueue(Dictionary<string, Queue<Exception>> failures, string member, Exception exception)
    {
        if (!failures.TryGetValue(member, out Queue<Exception>? queue))
        {
            queue = new Queue<Exception>();
            failures[member] = queue;
        }
        queue.Enqueue(exception);
    }

    // Records the call, runs the hook, then fails if asked to. Failures come back as a faulted task, like a real async
    // method.
    private Task<T> Run<T>(string member, Func<T> action)
    {
        Calls.Add(member);
        try
        {
            BeforeCall?.Invoke(member);
            if (_failures.TryGetValue(member, out Queue<Exception>? queue) && queue.TryDequeue(out Exception? failure))
            {
                throw failure;
            }
            T result = action();
            if (_failuresAfter.TryGetValue(member, out queue) && queue.TryDequeue(out failure))
            {
                throw failure;
            }
            return Task.FromResult(result);
        }
        catch (Exception exception)
        {
            return Task.FromException<T>(exception);
        }
    }

    private Task Run(string member, Action action) => Run(member, () =>
        {
            action();
            return true;
        });

    // Moves the marker only if it still holds the expected one, in the same step as the grant, as the real game does.
    private void Move(Guid? from, Guid to)
    {
        if (Marker != from)
        {
            throw new SaveMarkerChangedException(from, Marker);
        }
        Marker = to;
    }

    private Task Grant(string member, string what, SaveMarkerChange? marker, Action apply) => Run(member, () =>
        {
            if (marker is not null && Marker != marker.From)
            {
                throw new SaveMarkerChangedException(marker.From, Marker);
            }
            apply();
            Given.Add((what, marker));
            if (marker is not null)
            {
                Marker = marker.To;
            }
        });
}
