using Dishonored.Modding;
using Dishonored.Modding.Bridge;

namespace Dishonored.Archipelago;

/// <summary>The game did not write the return save before the timeout, usually because it kept refusing saves.</summary>
public sealed class ReturnSaveException(string message) : Exception(message);

/// <summary>The return save did not finish loading before the timeout.</summary>
public sealed class ReturnLoadException(string message) : Exception(message);

/// <summary>
/// The game actions a replay needs, one per member. Each does one thing and decides nothing: failures are passed up for
/// the session to judge. The session talks to this interface, so offline checks can give it a fake game.
/// </summary>
/// <remarks>
/// Any member can also throw <see cref="BridgeException"/> when the game does not answer. Note that
/// <see cref="SaveMarkerChangedException"/> derives from it, so catch the marker exception first.
/// </remarks>
public interface IReplayGame
{
    /// <summary>Reads the marker the game holds now: the item history's current position.</summary>
    /// <returns>The marker, or null if the game has none, as in a save made before the mod.</returns>
    Task<Guid?> ReadMarkerAsync();

    /// <summary>
    /// Changes the marker to <paramref name="to"/>, but only if it still holds <paramref name="from"/>. Add the new marker to
    /// the journal and the item history first.
    /// </summary>
    /// <param name="from">The marker the game is expected to hold, or null for none.</param>
    /// <param name="to">The new marker.</param>
    /// <exception cref="SaveMarkerChangedException">The game held another marker, usually because a save was loaded.</exception>
    Task UpdateMarkerGuidAsync(Guid? from, Guid to);

    /// <summary>
    /// Creates the save to return to after the replay is complete, trying again while the game refuses saves.
    /// The save is only written while the game holds <paramref name="returnMarker"/>, so it always holds that marker.
    /// </summary>
    /// <param name="returnMarker">The marker the return save must hold.</param>
    /// <exception cref="SaveMarkerChangedException">The marker changed while waiting, so nothing was saved.</exception>
    /// <exception cref="ReturnSaveException">The game refused saves until the timeout ran out.</exception>
    Task CreateReturnSaveAsync(Guid returnMarker);

    /// <summary>
    /// Loads the return save and waits until the player can be read and changed. The load counts as done when the game
    /// holds <paramref name="returnMarker"/>.
    /// </summary>
    /// <remarks>
    /// The wait includes the "Press any key" screen, so it has no practical limit once the load has started. Only a load that
    /// never starts fails.
    /// </remarks>
    /// <param name="returnMarker">The marker the return save holds.</param>
    /// <param name="cancellation">Stops waiting. A load already asked for still happens.</param>
    /// <exception cref="ReturnLoadException">The load did not start in time.</exception>
    Task LoadReturnSaveAsync(Guid returnMarker, CancellationToken cancellation = default);

    /// <summary>
    /// Starts a mission the way the game does, with its story flags, dialogue history and objectives reset, and waits until
    /// its first level is in play. The inventory is not touched.
    /// </summary>
    /// <remarks>
    /// Like <see cref="LoadReturnSaveAsync"/>, the wait includes "Press any key" and fails only if the load never starts.
    /// </remarks>
    /// <param name="mission">The mission.</param>
    /// <param name="cancellation">Stops waiting.</param>
    /// <exception cref="BridgeException">The mission's level did not start loading in time.</exception>
    Task StartMissionAsync(Mission mission, CancellationToken cancellation = default);

    /// <summary>
    /// Waits until the mission's end screen has been shown and closed, keeping the travel after it cut, so the player is
    /// still in the mission when this returns. Returns at once if that already happened since the level loaded.
    /// </summary>
    /// <param name="mission">The mission being replayed.</param>
    /// <param name="cancellation">Stops waiting.</param>
    Task WaitForMissionEndAsync(Mission mission, CancellationToken cancellation = default);

    /// <summary>Reads the player's inventory and abilities.</summary>
    Task<PlayerSnapshot> ReadPlayerSnapshotAsync();

    /// <summary>
    /// Makes the player match <paramref name="target"/> as far as the game allows. Read a snapshot afterwards and compare
    /// to see whether it worked.
    /// </summary>
    /// <param name="target">The inventory and abilities to end up with.</param>
    /// <returns>What could not be given.</returns>
    Task<IReadOnlyList<string>> ApplyPlayerSnapshotAsync(PlayerSnapshot target);

    /// <summary>Fades the screen to black and keeps it black, also through level loads, until <see cref="FadeInAsync"/>.</summary>
    Task FadeOutAsync();

    /// <summary>Fades the screen back in from black.</summary>
    Task FadeInAsync();
}

public class ReplayGame(DishonoredGame dishonoredGame, SaveMarker saveMarker) : IReplayGame
{
    private const int ReturnSlot = 99;
    private static readonly TimeSpan SaveTimeout = TimeSpan.FromMinutes(3);

    // A load that never starts fails after LoadStartTimeout. Once it has started, the wait includes "Press any key",
    // which lasts until the player presses a key, so the only limit left is one no player reaches; cancel to stop sooner.
    private static readonly TimeSpan LoadStartTimeout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan PlayerWaitTimeout = TimeSpan.FromHours(12);

    private static readonly TimeSpan FadeOutDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FadeInDuration = TimeSpan.FromSeconds(1);

    public async Task<Guid?> ReadMarkerAsync()
    {
        return await saveMarker.ReadAsync();
    }

    public async Task UpdateMarkerGuidAsync(Guid? from, Guid to)
    {
        await saveMarker.ChangeAsync(from, to);
    }

    public async Task CreateReturnSaveAsync(Guid returnMarker)
    {
        string? result = await dishonoredGame.Saves.SaveWhenAllowedAsync(ReturnSlot, SaveTimeout, async () =>
            await ReadMarkerAsync() == returnMarker
        );
        if (result is not null)
        {
            return;
        }
        Guid? readMarker = await ReadMarkerAsync();
        if (readMarker != returnMarker)
        {
            throw new SaveMarkerChangedException(returnMarker, readMarker);
        }
        throw new ReturnSaveException($"Game refused to create save within {SaveTimeout.TotalMinutes} minutes");
    }

    public async Task LoadReturnSaveAsync(Guid returnMarker, CancellationToken cancellation = default)
    {
        LoadWaitOptions loadOptions = new()
        {
            HasLoaded = async () => await ReadMarkerAsync() == returnMarker,
            StartTimeout = LoadStartTimeout,
            Timeout = PlayerWaitTimeout,
        };
        bool result = await dishonoredGame.Saves.LoadAndWaitAsync(ReturnSlot, loadOptions, cancellation);
        if (result)
        {
            return;
        }
        throw new ReturnLoadException(
            $"The return save did not start loading within {LoadStartTimeout.TotalSeconds} seconds"
        );
    }

    public async Task StartMissionAsync(Mission mission, CancellationToken cancellation = default)
    {
        await dishonoredGame.Missions.StartAsync(mission);
        await dishonoredGame.Missions.WaitUntilLoadedAsync(mission, PlayerWaitTimeout, LoadStartTimeout, cancellation);
    }

    public async Task WaitForMissionEndAsync(Mission mission, CancellationToken cancellation = default)
    {
        await dishonoredGame.EndScreen.WaitForCloseAsync(mission, holdTravel: true, cancellation);
    }

    public async Task<PlayerSnapshot> ReadPlayerSnapshotAsync()
    {
        return await dishonoredGame.Snapshots.ReadAsync();
    }

    public async Task<IReadOnlyList<string>> ApplyPlayerSnapshotAsync(PlayerSnapshot target)
    {
        return await dishonoredGame.Snapshots.ApplyAsync(target);
    }

    public async Task FadeOutAsync()
    {
        await dishonoredGame.Overlay.FadeOutAsync(FadeOutDuration);
    }

    public async Task FadeInAsync()
    {
        await dishonoredGame.Overlay.FadeInAsync(FadeInDuration);
    }
}
