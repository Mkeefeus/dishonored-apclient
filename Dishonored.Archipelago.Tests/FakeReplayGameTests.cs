using Dishonored.Modding;
using Dishonored.Modding.Bridge;

namespace Dishonored.Archipelago.Tests;

/// <summary>Checks that the fake behaves like the game where the session depends on it.</summary>
public sealed class FakeReplayGameTests
{
    private const int Slot = 99;

    private readonly FakeReplayGame _game = new();

    [Fact]
    public async Task The_marker_changes_only_from_the_expected_one()
    {
        Guid a = Guid.NewGuid();
        Guid b = Guid.NewGuid();
        await _game.UpdateMarkerGuidAsync(null, a);

        SaveMarkerChangedException failure = await Assert.ThrowsAsync<SaveMarkerChangedException>(() =>
            _game.UpdateMarkerGuidAsync(b, b)
        );

        Assert.Equal(a, _game.Marker);
        Assert.Equal(b, failure.Expected);
        Assert.Equal(a, failure.Actual);
    }

    [Fact]
    public async Task The_return_save_is_written_only_with_the_return_marker()
    {
        Guid a = Guid.NewGuid();
        _game.Marker = Guid.NewGuid();

        await Assert.ThrowsAsync<SaveMarkerChangedException>(() => _game.CreateReturnSaveAsync(a, Slot));
        Assert.Empty(_game.Slots);

        _game.Marker = a;
        await _game.CreateReturnSaveAsync(a, Slot);
        Assert.Equal(a, _game.Slots[Slot].Marker);
    }

    [Fact]
    public async Task Loading_the_return_save_puts_back_marker_place_and_player()
    {
        Guid a = Guid.NewGuid();
        _game.Marker = a;
        _game.Player = TestData.Snapshot(("Rune", 3));
        await _game.CreateReturnSaveAsync(a, Slot);

        _game.Marker = Guid.NewGuid();
        _game.Player = TestData.Snapshot(("Rune", 9));
        await _game.StartMissionAsync(Mission.Bridge);
        await _game.LoadReturnSaveAsync(a, Slot);

        Assert.Equal(a, _game.Marker);
        Assert.Null(_game.CurrentMission);
        Assert.Equal("Rune×3", TestData.Items(_game.Player));
    }

    [Fact]
    public async Task Loading_an_empty_slot_fails_to_start()
    {
        await Assert.ThrowsAsync<ReturnLoadException>(() => _game.LoadReturnSaveAsync(Guid.NewGuid(), Slot));
    }

    // The real wait for the return marker would never finish, so the fake throws rather than let the test hang.
    [Fact]
    public async Task Loading_a_save_with_another_marker_throws_instead_of_waiting_forever()
    {
        Guid a = Guid.NewGuid();
        _game.Marker = a;
        await _game.CreateReturnSaveAsync(a, Slot);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _game.LoadReturnSaveAsync(Guid.NewGuid(), Slot));
    }

    [Fact]
    public async Task Waiting_for_the_end_works_only_in_that_mission()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _game.WaitForMissionEndAsync(Mission.Bridge));

        await _game.StartMissionAsync(Mission.Bridge);

        await _game.WaitForMissionEndAsync(Mission.Bridge);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _game.WaitForMissionEndAsync(Mission.Boyle));
    }

    [Fact]
    public async Task A_queued_failure_fails_one_call_and_does_nothing()
    {
        _game.FailNext(nameof(IReplayGame.StartMissionAsync), new BridgeException("no load"));

        await Assert.ThrowsAsync<BridgeException>(() => _game.StartMissionAsync(Mission.Bridge));
        Assert.Null(_game.CurrentMission);

        await _game.StartMissionAsync(Mission.Bridge);
        Assert.Equal(Mission.Bridge, _game.CurrentMission);
        Assert.Equal(2, _game.CallCount(nameof(IReplayGame.StartMissionAsync)));
    }

    [Fact]
    public async Task Queued_failures_are_used_in_order()
    {
        BridgeException first = new("first");
        BridgeException second = new("second");
        _game.FailNext(nameof(IReplayGame.ReadPlayerSnapshotAsync), first);
        _game.FailNext(nameof(IReplayGame.ReadPlayerSnapshotAsync), second);

        Assert.Same(first, await Assert.ThrowsAsync<BridgeException>(() => _game.ReadPlayerSnapshotAsync()));
        Assert.Same(second, await Assert.ThrowsAsync<BridgeException>(() => _game.ReadPlayerSnapshotAsync()));
        await _game.ReadPlayerSnapshotAsync();
    }

    // Like a real async method, the call returns a faulted task instead of throwing. Assert.ThrowsAsync accepts either,
    // so only a check on the task itself shows the difference.
    [Fact]
    public void A_failure_comes_back_in_the_task()
    {
        _game.FailNext(nameof(IReplayGame.ReadMarkerAsync), new BridgeException("no answer"));

        Task<Guid?> read = _game.ReadMarkerAsync();

        Assert.True(read.IsFaulted);
        Assert.IsType<BridgeException>(read.Exception!.InnerException);
    }

    [Fact]
    public async Task The_hook_can_move_the_marker_before_a_call()
    {
        Guid a = Guid.NewGuid();
        Guid branched = Guid.NewGuid();
        _game.BeforeCall = member =>
        {
            if (member == nameof(IReplayGame.UpdateMarkerGuidAsync))
            {
                _game.Marker = branched;
            }
        };

        await Assert.ThrowsAsync<SaveMarkerChangedException>(() => _game.UpdateMarkerGuidAsync(null, a));
        Assert.Equal(branched, _game.Marker);
    }

    [Fact]
    public async Task Calls_are_recorded_in_order()
    {
        await _game.FadeOutAsync();
        await _game.StartMissionAsync(Mission.Bridge);
        await _game.FadeInAsync();

        Assert.Equal(
            [nameof(IReplayGame.FadeOutAsync), nameof(IReplayGame.StartMissionAsync), nameof(IReplayGame.FadeInAsync)],
            _game.Calls
        );
        Assert.False(_game.IsFadedOut);
    }
}
