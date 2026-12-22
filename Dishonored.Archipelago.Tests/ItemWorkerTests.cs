using System.Threading.Channels;
using Dishonored.Modding;
using Dishonored.Modding.Bridge;
using Microsoft.Extensions.Time.Testing;

namespace Dishonored.Archipelago.Tests;

/// <summary>
/// <see cref="ItemWorker"/> with the real granter and item history and a <see cref="FakeItemGame"/>. Most tests run one
/// check: they queue items, complete the channel and run the worker, which gives what it can and ends. Tests that need a
/// later check start the worker under a manual context and move the fake clock instead.
/// </summary>
public sealed class ItemWorkerTests : IDisposable
{
    private const long CoinsId = 1;
    private const long RunesId = 2;
    private const long CrossbowId = 3;
    private const long PistolId = 4;
    private const long UpgradeId = 5;
    private const long MissionId = 6;
    private const long UnknownId = 999;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan GameWaitInterval = TimeSpan.FromMilliseconds(250);

    private static readonly ItemTable Table = TestItems.Parse(
        TestItems.Coins(CoinsId, 25),
        TestItems.Runes(RunesId, 1),
        TestItems.Weapon(CrossbowId, "Crossbow"),
        TestItems.Weapon(PistolId, "Pistol"),
        TestItems.Upgrade(UpgradeId, "Armor"),
        TestItems.Mission(MissionId, 3)
    );

    private readonly TestFiles _files = new();
    private readonly FakeItemGame _game = new();
    private readonly FakeTimeProvider _clock = new();
    private readonly ManualSynchronizationContext _context = new();
    private readonly Channel<ReceivedItem> _channel = Channel.CreateUnbounded<ReceivedItem>();
    private readonly GrantedPositions _positions;
    private readonly ItemWorker _worker;

    public ItemWorkerTests()
    {
        _positions = _files.LoadHistory();
        _worker = new ItemWorker(_game, new ItemGranter(_game, Table), Table, _positions, _channel.Reader, _clock);
    }

    public void Dispose() => _files.Dispose();

    // The write-ahead rule: the history file names the new marker before the game is asked to move to it.
    [Fact]
    public async Task A_new_item_is_given_on_a_marker_the_history_already_has_on_disk()
    {
        Receive((0, CoinsId));
        List<Guid>? markersOnDiskAtGrant = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IItemGame.GiveCoinsAsync))
            {
                markersOnDiskAtGrant = _files.HistoryMarkersOnDisk();
            }
        };

        await RunOneCheckAsync();

        (string what, SaveMarkerChange? change) = Assert.Single(_game.Given);
        Assert.Equal("Coins 25", what);
        Assert.Equal(_game.MarkerName, change!.MarkerName);
        Assert.Null(change.From);
        Assert.Equal([change.To], markersOnDiskAtGrant);
        Assert.Equal(change.To, _game.Marker);
        GrantedPositions history = _files.LoadHistory();
        Assert.True(history.MarkerContains(change.To, 0));
        Assert.True(history.WasEverGranted(0));
        Assert.Equal(["Received 0"], _game.Popups);
    }

    [Fact]
    public async Task Each_grant_starts_from_the_marker_the_one_before_made()
    {
        Receive((0, CoinsId), (1, RunesId));

        await RunOneCheckAsync();

        Assert.Equal(2, _game.Given.Count);
        SaveMarkerChange first = _game.Given[0].Marker!;
        SaveMarkerChange second = _game.Given[1].Marker!;
        Assert.Equal(first.To, second.From);
        Assert.Equal(second.To, _game.Marker);
        Assert.True(_files.LoadHistory().MarkerContains(second.To, 0));
        Assert.True(_files.LoadHistory().MarkerContains(second.To, 1));
    }

    [Fact]
    public async Task Items_the_save_already_has_are_not_given_again()
    {
        Guid hub = _positions.Branch(null, 0);
        _game.Marker = hub;
        Receive((0, CoinsId), (1, RunesId));

        await RunOneCheckAsync();

        (string what, SaveMarkerChange? change) = Assert.Single(_game.Given);
        Assert.Equal("Runes 1", what);
        Assert.Equal(hub, change!.From);
    }

    [Fact]
    public async Task A_save_with_a_marker_the_history_does_not_know_gets_nothing()
    {
        Guid foreign = Guid.NewGuid();
        _game.Marker = foreign;
        Receive((0, CoinsId));

        // Started rather than run once, so a worker that crashed on the marker instead of refusing it would show.
        Task worker = StartWorker();
        NextCheck();

        Assert.Empty(_game.Given);
        Assert.Equal(foreign, _game.Marker);
        await StopWorkerAsync(worker);
    }

    // Without the new marker on disk the game must not get it, so nothing is given and the rest wait for a later check.
    [Fact]
    public async Task A_failed_history_write_gives_nothing()
    {
        Receive((0, CoinsId), (1, RunesId));

        using (TestFiles.HoldOpen(_files.HistoryPath))
        {
            await RunOneCheckAsync();
        }

        Assert.Empty(_game.Given);
        Assert.Null(_game.Marker);
        Assert.False(File.Exists(_files.HistoryPath));
    }

    // Item 0 reached another save before, so this older save is topped up silently.
    [Fact]
    public async Task A_top_up_of_an_item_given_before_has_no_popup()
    {
        _positions.Branch(null, 0);
        _positions.RecordGranted(0);
        Receive((0, CoinsId));

        await RunOneCheckAsync();

        Assert.Single(_game.Given);
        Assert.Empty(_game.Popups);
    }

    // A save was loaded between the read and the grant. The game refused the grant, so nothing is recorded.
    [Fact]
    public async Task A_save_loaded_before_the_grant_gets_nothing_from_it()
    {
        Guid loaded = _positions.Branch(null, 7);
        Receive((0, CoinsId));
        _game.BeforeCall = member =>
        {
            if (member == nameof(IItemGame.GiveCoinsAsync))
            {
                _game.Marker = loaded;
            }
        };

        await RunOneCheckAsync();

        Assert.Empty(_game.Given);
        Assert.Equal(loaded, _game.Marker);
        Assert.False(_files.LoadHistory().WasEverGranted(0));
        Assert.Empty(_game.Popups);
    }

    // The answer was lost but the marker moved, so the grant ran: it is counted, and the next item builds on it.
    [Fact]
    public async Task A_grant_error_with_the_marker_moved_counts_as_given()
    {
        Receive((0, CoinsId), (1, RunesId));
        _game.FailAfterNext(nameof(IItemGame.GiveCoinsAsync), new BridgeException("timed out"));

        await RunOneCheckAsync();

        Assert.Equal(["Coins 25", "Runes 1"], _game.Given.Select(g => g.What));
        Assert.Equal(_game.Given[0].Marker!.To, _game.Given[1].Marker!.From);
        Assert.True(_files.LoadHistory().WasEverGranted(0));
        Assert.Equal(["Received 0", "Received 1"], _game.Popups);
    }

    // The marker did not move, so the grant did not run. The check stops and the next one tries again.
    [Fact]
    public async Task A_grant_error_with_the_marker_unchanged_is_tried_again_at_the_next_check()
    {
        Receive((0, CoinsId), (1, RunesId));
        _game.FailNext(nameof(IItemGame.GiveCoinsAsync), new BridgeException("no answer"));

        Task worker = StartWorker();

        Assert.Empty(_game.Given);
        Assert.Null(_game.Marker);
        Assert.Equal(0, _game.CallCount(nameof(IItemGame.GiveRunesAsync)));
        Assert.False(_positions.WasEverGranted(0));

        NextCheck();

        Assert.Equal(["Coins 25", "Runes 1"], _game.Given.Select(g => g.What));
        Assert.Null(_game.Given[0].Marker!.From);
        await StopWorkerAsync(worker);
    }

    // The marker is neither the old one nor the new one: another save was loaded during the grant.
    [Fact]
    public async Task A_grant_error_with_another_save_loaded_gives_nothing()
    {
        Guid loaded = _positions.Branch(null, 7);
        Receive((0, CoinsId));
        _game.BeforeCall = member =>
        {
            if (member == nameof(IItemGame.GiveCoinsAsync))
            {
                _game.Marker = loaded;
            }
        };
        _game.FailNext(nameof(IItemGame.GiveCoinsAsync), new BridgeException("no answer"));

        await RunOneCheckAsync();

        Assert.Empty(_game.Given);
        Assert.Equal(loaded, _game.Marker);
        Assert.False(_files.LoadHistory().WasEverGranted(0));
    }

    // Nothing was given, so the worker moves the marker itself: the save then counts the item as received.
    [Fact]
    public async Task An_item_the_player_already_has_is_still_counted_in_the_save()
    {
        _game.Abilities = _game.Abilities with { Upgrades = ["Armor"] };
        Receive((0, UpgradeId));

        await RunOneCheckAsync();

        Assert.Empty(_game.Given);
        Assert.Equal(1, _game.CallCount(nameof(IItemGame.UpdateMarkerGuidAsync)));
        Assert.True(_files.LoadHistory().MarkerContains(_game.Marker, 0));
        Assert.Empty(_game.Popups);
    }

    [Fact]
    public async Task A_mission_is_counted_in_the_save_and_announced()
    {
        Receive((0, MissionId));

        await RunOneCheckAsync();

        Assert.Equal(1, _game.CallCount(nameof(IItemGame.UpdateMarkerGuidAsync)));
        Assert.True(_files.LoadHistory().MarkerContains(_game.Marker, 0));
        Assert.Equal(["Received 0"], _game.Popups);
    }

    // An item the client cannot give is left out until the client restarts, and does not hold up the others.
    [Fact]
    public async Task An_item_missing_from_the_table_is_skipped_and_not_tried_again()
    {
        Receive((0, UnknownId), (1, CoinsId));

        Task worker = StartWorker();
        NextCheck();
        await StopWorkerAsync(worker);

        (string what, SaveMarkerChange? change) = Assert.Single(_game.Given);
        Assert.Equal("Coins 25", what);
        Assert.Null(change!.From);
        Assert.Equal(["Received 1"], _game.Popups);
        Assert.False(_positions.MarkerContains(_game.Marker, 0));
        Assert.Equal(1, _game.CallCount(nameof(IItemGame.GiveCoinsAsync)));
        // The skipped item asks the game nothing, so a retry would only show as another unused branch in the history:
        // one for the skipped item and one for the coins.
        Assert.Equal(2, _files.HistoryMarkersOnDisk().Count);
    }

    // While the game holds the stripped gear, weapons wait; other items do not. The game is asked once per check.
    [Fact]
    public async Task Weapons_wait_until_the_stripped_gear_is_restored()
    {
        _game.HasInventoryBackup = true;
        Receive((0, CrossbowId), (1, CoinsId), (2, PistolId));

        Task worker = StartWorker();

        Assert.Equal(["Coins 25"], _game.Given.Select(g => g.What));
        Assert.Equal(1, _game.CallCount(nameof(IItemGame.HasInventoryBackupAsync)));

        _game.HasInventoryBackup = false;
        NextCheck();

        Assert.Equal(
            ["Coins 25", "Weapon Crossbow", "Ammo Bolt 1", "Weapon Pistol", "Ammo Bullet 1"],
            _game.Given.Select(g => g.What)
        );
        await StopWorkerAsync(worker);
    }

    // The game cannot say whether it holds the gear, so the weapon waits for the next check.
    [Fact]
    public async Task A_weapon_waits_when_the_game_cannot_say_whether_gear_is_stripped()
    {
        _game.FailNext(nameof(IItemGame.HasInventoryBackupAsync), new BridgeException("no answer"));
        Receive((0, CrossbowId));

        Task worker = StartWorker();

        Assert.Empty(_game.Given);

        NextCheck();

        Assert.Equal(["Weapon Crossbow", "Ammo Bolt 1"], _game.Given.Select(g => g.What));
        await StopWorkerAsync(worker);
    }

    // An older save without the item is loaded: the next check sees its marker and gives the item again, silently.
    [Fact]
    public async Task A_loaded_save_is_topped_up_at_the_next_check()
    {
        Receive((0, CoinsId));

        Task worker = StartWorker();
        Guid afterGrant = _game.Marker!.Value;
        _game.Marker = null;
        NextCheck();

        Assert.Equal(2, _game.Given.Count);
        Assert.Null(_game.Given[1].Marker!.From);
        Assert.NotEqual(afterGrant, _game.Marker);
        Assert.Equal(["Received 0"], _game.Popups);
        await StopWorkerAsync(worker);
    }

    // A save is loaded, and while the worker waits for it another is loaded. The marker is read again once the game runs,
    // so the item goes to the save the player ends up in.
    [Fact]
    public async Task A_second_load_during_the_wait_for_the_game_is_noticed()
    {
        Guid secondSave = _positions.Branch(null, 7);
        Receive((0, CoinsId));

        Task worker = StartWorker();
        _game.Marker = null;
        _game.BeforeCall = member =>
        {
            if (member == nameof(IItemGame.IsDrawingFramesAsync))
            {
                _game.Marker = secondSave;
            }
        };
        NextCheck();

        Assert.Equal(2, _game.Given.Count);
        Assert.Equal(secondSave, _game.Given[1].Marker!.From);
        await StopWorkerAsync(worker);
    }

    // The marker cannot be read (paused or loading), so the check gives nothing and the next one tries again.
    [Fact]
    public async Task An_unreadable_marker_gives_nothing_until_it_can_be_read()
    {
        Receive((0, CoinsId));
        _game.BeforeCall = member =>
        {
            // The first read is the start's wait for the game; the second is the check's.
            if (member == nameof(IItemGame.ReadMarkerAsync) && _game.CallCount(member) == 2)
            {
                _game.FailNext(member, new BridgeException("loading"));
            }
        };

        Task worker = StartWorker();

        Assert.Empty(_game.Given);

        NextCheck();

        Assert.Single(_game.Given);
        await StopWorkerAsync(worker);
    }

    // At the main menu the worker waits, checking every quarter second by the clock, and starts once the game runs.
    [Fact]
    public async Task The_worker_waits_for_the_game_before_the_first_check()
    {
        _game.IsDrawingFrames = false;
        Receive((0, CoinsId));

        Task worker = StartWorker();

        Assert.Equal(1, _game.CallCount(nameof(IItemGame.IsDrawingFramesAsync)));
        Advance(GameWaitInterval - TimeSpan.FromTicks(1));
        Assert.Equal(1, _game.CallCount(nameof(IItemGame.IsDrawingFramesAsync)));
        Advance(TimeSpan.FromTicks(1));
        Assert.Equal(2, _game.CallCount(nameof(IItemGame.IsDrawingFramesAsync)));
        Assert.Empty(_game.Given);

        _game.IsDrawingFrames = true;
        Advance(GameWaitInterval);

        Assert.Single(_game.Given);
        await StopWorkerAsync(worker);
    }

    // Exit while waiting for the game ends the worker quietly.
    [Fact]
    public void Cancelling_while_waiting_for_the_game_ends_the_worker()
    {
        _game.IsDrawingFrames = false;
        using CancellationTokenSource shutdown = new();

        Task worker = _context.Run(() => _worker.RunAsync(shutdown.Token));
        Assert.False(worker.IsCompleted);

        shutdown.Cancel();
        _context.RunPending();

        Assert.True(worker.IsCompletedSuccessfully);
    }

    private void Receive(params (long Index, long ItemId)[] items)
    {
        foreach ((long index, long itemId) in items)
        {
            _channel.Writer.TryWrite(new ReceivedItem(index, itemId, $"Received {index}"));
        }
    }

    // With the channel completed, the worker reads what is queued, makes one check and ends.
    private async Task RunOneCheckAsync()
    {
        _channel.Writer.Complete();
        await _worker.RunAsync(CancellationToken.None);
    }

    // The fake game answers at once, so the worker runs its first check straight through and stops at its wait for the
    // next one. Its continuations are queued on _context until the test runs them.
    private Task StartWorker()
    {
        Task worker = _context.Run(() => _worker.RunAsync(CancellationToken.None));
        Assert.False(worker.IsCompleted);
        return worker;
    }

    private void NextCheck() => Advance(CheckInterval);

    private void Advance(TimeSpan by)
    {
        _clock.Advance(by);
        _context.RunPending();
    }

    private async Task StopWorkerAsync(Task worker)
    {
        _channel.Writer.Complete();
        _context.RunPending();
        Assert.True(worker.IsCompleted);
        await worker;
    }
}
