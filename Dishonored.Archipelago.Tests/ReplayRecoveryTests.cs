using Dishonored.Modding;

namespace Dishonored.Archipelago.Tests;

/// <summary>The recovery table: one row per marker role and phase, 24 in all.</summary>
public sealed class ReplayRecoveryTests
{
    private static ReplayMarkerMatch Match(MarkerRole role, ReplayPhase phase) =>
        new(
            new ReplayRecord
            {
                Id = Guid.NewGuid(),
                Mission = Mission.Bridge,
                CurrentPhase = phase,
                ReturnSlot = 99,
                ReturnMarker = Guid.NewGuid(),
            },
            role
        );

    [Fact]
    public void A_marker_in_no_replay_needs_nothing()
    {
        Assert.Equal(RecoveryAction.Nothing, ReplayRecovery.DetermineRecoveryAction(null));
    }

    [Theory]
    [InlineData(MarkerRole.Return, ReplayPhase.MissionSelected, RecoveryAction.Abandon)]
    [InlineData(MarkerRole.Return, ReplayPhase.MissionInProgress, RecoveryAction.Abandon)]
    [InlineData(MarkerRole.Return, ReplayPhase.MissionCompleted, RecoveryAction.Copy)]
    [InlineData(MarkerRole.Return, ReplayPhase.ItemsCopying, RecoveryAction.Copy)]
    [InlineData(MarkerRole.Return, ReplayPhase.Completed, RecoveryAction.Nothing)]
    [InlineData(MarkerRole.Return, ReplayPhase.Abandoned, RecoveryAction.Nothing)]
    [InlineData(MarkerRole.Replay, ReplayPhase.MissionSelected, RecoveryAction.Unexpected)]
    [InlineData(MarkerRole.Replay, ReplayPhase.MissionInProgress, RecoveryAction.Resume)]
    [InlineData(MarkerRole.Replay, ReplayPhase.MissionCompleted, RecoveryAction.Resume)]
    [InlineData(MarkerRole.Replay, ReplayPhase.ItemsCopying, RecoveryAction.Resume)]
    [InlineData(MarkerRole.Replay, ReplayPhase.Completed, RecoveryAction.Stale)]
    [InlineData(MarkerRole.Replay, ReplayPhase.Abandoned, RecoveryAction.Resume)]
    [InlineData(MarkerRole.Ending, ReplayPhase.MissionSelected, RecoveryAction.Unexpected)]
    [InlineData(MarkerRole.Ending, ReplayPhase.MissionInProgress, RecoveryAction.LoadReturnPoint)]
    [InlineData(MarkerRole.Ending, ReplayPhase.MissionCompleted, RecoveryAction.LoadReturnPoint)]
    [InlineData(MarkerRole.Ending, ReplayPhase.ItemsCopying, RecoveryAction.LoadReturnPoint)]
    [InlineData(MarkerRole.Ending, ReplayPhase.Completed, RecoveryAction.Stale)]
    [InlineData(MarkerRole.Ending, ReplayPhase.Abandoned, RecoveryAction.LoadReturnPoint)]
    [InlineData(MarkerRole.Finished, ReplayPhase.MissionSelected, RecoveryAction.Unexpected)]
    [InlineData(MarkerRole.Finished, ReplayPhase.MissionInProgress, RecoveryAction.Unexpected)]
    [InlineData(MarkerRole.Finished, ReplayPhase.MissionCompleted, RecoveryAction.Unexpected)]
    [InlineData(MarkerRole.Finished, ReplayPhase.ItemsCopying, RecoveryAction.MarkCompleted)]
    [InlineData(MarkerRole.Finished, ReplayPhase.Completed, RecoveryAction.Nothing)]
    [InlineData(MarkerRole.Finished, ReplayPhase.Abandoned, RecoveryAction.Unexpected)]
    public void Each_role_and_phase_has_its_action(MarkerRole role, ReplayPhase phase, RecoveryAction expected)
    {
        Assert.Equal(expected, ReplayRecovery.DetermineRecoveryAction(Match(role, phase)));
    }

    [Fact]
    public void The_table_covers_every_role_and_phase()
    {
        // Fails when a role or phase is added, as a reminder to add its rows above.
        Assert.Equal(4, Enum.GetValues<MarkerRole>().Length);
        Assert.Equal(6, Enum.GetValues<ReplayPhase>().Length);
    }
}
