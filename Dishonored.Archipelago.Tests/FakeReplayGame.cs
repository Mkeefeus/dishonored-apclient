using Dishonored.Modding;

namespace Dishonored.Archipelago.Tests;

/// <summary>
/// An <see cref="IReplayGame"/> held in memory. It records every call, can fail any call on demand, and decides nothing:
/// it only moves the marker, slot 99 and the player around the way the real game would.
/// </summary>
/// <remarks>
/// Where the real game would wait forever (loading a return save that holds another marker, waiting for an end screen
/// outside the mission), the fake throws <see cref="InvalidOperationException"/> instead, so a test that gets there fails
/// rather than hangs.
/// </remarks>
public sealed class FakeReplayGame : IReplayGame
{
    private readonly Dictionary<string, Queue<Exception>> _failures = [];

    /// <summary>The marker the game holds. Null for none.</summary>
    public Guid? Marker { get; set; }

    /// <summary>The mission being played, or null when the player is in the hub.</summary>
    public Mission? CurrentMission { get; set; }

    /// <summary>The player's inventory and abilities.</summary>
    public PlayerSnapshot Player { get; set; } = TestData.Snapshot();

    /// <summary>True between <see cref="FadeOutAsync"/> and <see cref="FadeInAsync"/>.</summary>
    public bool IsFadedOut { get; private set; }

    /// <summary>
    /// The save slots, by number. A slot that is not here is empty. Put an earlier replay's save in a slot to test a stale
    /// return save.
    /// </summary>
    public Dictionary<int, SavedGame> Slots { get; } = [];

    /// <summary>Every call made, by member name (<c>nameof(IReplayGame.FadeOutAsync)</c>), in order. Failed calls are listed too.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>
    /// Runs at the start of every call, before any failure, with the member's name. Use it to change the game behind the
    /// session's back, for example to branch <see cref="Marker"/> as the item worker would.
    /// </summary>
    public Action<string>? BeforeCall { get; set; }

    /// <summary>What a save holds: its marker, where it is and the player.</summary>
    public sealed record SavedGame(Guid? Marker, Mission? Mission, PlayerSnapshot Player);

    /// <summary>Makes the next call to <paramref name="member"/> throw <paramref name="exception"/> without doing anything.</summary>
    /// <param name="member">The member, such as <c>nameof(IReplayGame.CreateReturnSaveAsync)</c>.</param>
    public void FailNext(string member, Exception exception)
    {
        if (!_failures.TryGetValue(member, out Queue<Exception>? queue))
        {
            queue = new Queue<Exception>();
            _failures[member] = queue;
        }
        queue.Enqueue(exception);
    }

    /// <summary>How many times <paramref name="member"/> was called.</summary>
    public int CallCount(string member) => Calls.Count(c => c == member);

    public Task<Guid?> ReadMarkerAsync() => Run(nameof(ReadMarkerAsync), () => Marker);

    public Task UpdateMarkerGuidAsync(Guid? from, Guid to) =>
        Run(
            nameof(UpdateMarkerGuidAsync),
            () =>
            {
                if (Marker != from)
                {
                    throw new SaveMarkerChangedException(from, Marker);
                }
                Marker = to;
            }
        );

    public Task CreateReturnSaveAsync(Guid returnMarker, int slot) =>
        Run(
            nameof(CreateReturnSaveAsync),
            () =>
            {
                if (Marker != returnMarker)
                {
                    throw new SaveMarkerChangedException(returnMarker, Marker);
                }
                Slots[slot] = new SavedGame(Marker, CurrentMission, Player);
            }
        );

    public Task LoadReturnSaveAsync(Guid returnMarker, int slot, CancellationToken cancellation = default) =>
        Run(
            nameof(LoadReturnSaveAsync),
            () =>
            {
                cancellation.ThrowIfCancellationRequested();
                if (!Slots.TryGetValue(slot, out SavedGame? save))
                {
                    // The real game shows its load error box and the load never starts.
                    throw new ReturnLoadException($"Fake: slot {slot} is empty");
                }
                Marker = save.Marker;
                CurrentMission = save.Mission;
                Player = save.Player;
                if (Marker != returnMarker)
                {
                    throw new InvalidOperationException(
                        $"Fake: slot {slot} holds marker {Log.Short(save.Marker)}, not {Log.Short(returnMarker)}. "
                            + "The real wait would never finish."
                    );
                }
            }
        );

    public Task StartMissionAsync(Mission mission, CancellationToken cancellation = default) =>
        Run(
            nameof(StartMissionAsync),
            () =>
            {
                cancellation.ThrowIfCancellationRequested();
                CurrentMission = mission;
            }
        );

    public Task WaitForMissionEndAsync(Mission mission, CancellationToken cancellation = default) =>
        Run(
            nameof(WaitForMissionEndAsync),
            () =>
            {
                cancellation.ThrowIfCancellationRequested();
                if (CurrentMission != mission)
                {
                    throw new InvalidOperationException(
                        $"Fake: waiting for the end of {mission} while in {CurrentMission?.ToString() ?? "the hub"}. "
                            + "The real wait would never finish."
                    );
                }
            }
        );

    public Task<PlayerSnapshot> ReadPlayerSnapshotAsync() => Run(nameof(ReadPlayerSnapshotAsync), () => Player);

    public Task<IReadOnlyList<string>> ApplyPlayerSnapshotAsync(PlayerSnapshot target) =>
        Run(
            nameof(ApplyPlayerSnapshotAsync),
            () =>
            {
                Player = target;
                return (IReadOnlyList<string>)[];
            }
        );

    public Task FadeOutAsync() => Run(nameof(FadeOutAsync), () => IsFadedOut = true);

    public Task FadeInAsync() => Run(nameof(FadeInAsync), () => IsFadedOut = false);

    // Records the call, runs the hook, then fails if asked to. Failures come back as a faulted task, like a real async
    // method, so a caller that stores the task before awaiting it sees the same thing.
    private Task Run(string member, Action action) =>
        Run(
            member,
            () =>
            {
                action();
                return true;
            }
        );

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
            return Task.FromResult(action());
        }
        catch (Exception exception)
        {
            return Task.FromException<T>(exception);
        }
    }
}
