using Dishonored.Modding;

namespace Dishonored.Archipelago.Tests;

/// <summary>Small snapshots for tests. Only journal items differ between them unless a test sets more.</summary>
internal static class TestData
{
    public static PlayerSnapshot Snapshot(params (string Item, int Quantity)[] items) =>
        new(
            new PlayerInventory(0, 0, 0, 0, [], [], [], [.. items.Select(i => new InventoryItem(i.Item, i.Quantity))]),
            new PlayerAbilities(new Dictionary<Power, int>(), [], [], [])
        );

    /// <summary>A snapshot with every field filled, for round trips.</summary>
    public static PlayerSnapshot FullSnapshot() =>
        new(
            new PlayerInventory(500, 3, 2, 1, [10, 5, 0, 7], ["Sword", "Crossbow"], ["Key A"], [new("Some.Item", 2)]),
            new PlayerAbilities(
                new Dictionary<Power, int> { [Power.Blink] = 2, [Power.Vitality] = 1 },
                ["Upgrade A"],
                [4, 12],
                [new BoneCharm(4, 1), new BoneCharm(12, 3)]
            )
        );

    /// <summary>The journal items as "Item×Quantity" in order, so two snapshots' items can be compared as text.</summary>
    public static string Items(PlayerSnapshot snapshot) =>
        string.Join(", ", snapshot.Inventory.Items.Select(i => $"{i.Item}×{i.Quantity}"));

    /// <summary>True if <see cref="PlayerSnapshots.Compare"/> finds no difference.</summary>
    public static bool Same(PlayerSnapshot expected, PlayerSnapshot actual) =>
        PlayerSnapshots.Compare(expected, actual) is
        {
            Counts.Count: 0,
            Abilities.Count: 0,
            Equipment.Count: 0,
            Items.Count: 0,
        };
}

/// <summary>
/// A seed of its own for one test, so tests running at the same time never share a file. The journal and the item history
/// always write to the client's real folder in LocalAppData, so this deletes this seed's files there when the test ends.
/// </summary>
internal sealed class TestFiles : IDisposable
{
    public const int Slot = 0;

    public string Seed { get; } = "test-" + Guid.NewGuid().ToString("N");

    public string JournalPath => Path.Combine(Folder, $"replay_{Seed}_{Slot}.json");

    public string HistoryPath => Path.Combine(Folder, $"history_{Seed}_{Slot}.json");

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dishonored.Archipelago");

    public ReplayJournal LoadJournal() => ReplayJournal.Load(Seed, Slot);

    public GrantedPositions LoadHistory() => GrantedPositions.Load(Seed, Slot);

    public void Dispose()
    {
        foreach (string path in new[] { JournalPath, HistoryPath })
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }
}
