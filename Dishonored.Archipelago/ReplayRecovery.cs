namespace Dishonored.Archipelago;

/// <summary>What a replay needs next, given the game's marker and the journal.</summary>
public enum RecoveryAction
{
    /// <summary>The save needs nothing: it is in no replay, or its replay is already settled.</summary>
    Nothing,

    /// <summary>The player is in the mission. Wait for the end screen.</summary>
    Resume,

    /// <summary>The player is at the mission's end. Store the end snapshot if it is missing, then load the return point.</summary>
    LoadReturnPoint,

    /// <summary>The return point is loaded. Run the whole copy.</summary>
    Copy,

    /// <summary>The copy is done, but the journal does not say so yet.</summary>
    MarkCompleted,

    /// <summary>The player is back at the return point without finishing. Copy nothing.</summary>
    Abandon,

    /// <summary>The player is inside a replay that is already finished. Warn and copy nothing.</summary>
    Stale,

    /// <summary>A role and phase that should not occur together. Warn and do nothing.</summary>
    Unexpected,
}

/// <summary>Decides what a replay needs. It changes nothing: the caller carries out the action.</summary>
public static class ReplayRecovery
{
    /// <summary>Decides from the replay that the game's marker belongs to.</summary>
    /// <param name="match">The result of <see cref="ReplayJournal.GetRecordFromMarker"/>, or null if no replay matched.</param>
    public static RecoveryAction DetermineRecoveryAction(ReplayMarkerMatch? match)
    {
        if (match is null)
        {
            return RecoveryAction.Nothing;
        }

        return (match.Role, match.Record.CurrentPhase) switch
        {
            // Failed before mission started, abort the replay
            (MarkerRole.Return, ReplayPhase.MissionSelected) => RecoveryAction.Abandon,
            // Loading a save does not keep items from a replay, the mission must be finished
            (MarkerRole.Return, ReplayPhase.MissionInProgress) => RecoveryAction.Abandon,
            // Failed before copying gained items onto return point, begin copy
            (MarkerRole.Return, ReplayPhase.MissionCompleted) => RecoveryAction.Copy,
            // Failed during copy operation, restart copy
            (MarkerRole.Return, ReplayPhase.ItemsCopying) => RecoveryAction.Copy,
            (MarkerRole.Return, ReplayPhase.Abandoned) => RecoveryAction.Nothing,
            (MarkerRole.Return, ReplayPhase.Completed) => RecoveryAction.Nothing,

            // This pair should never happen
            (MarkerRole.Replay, ReplayPhase.MissionSelected) => RecoveryAction.Unexpected,
            // Save was loaded, client restart, or similar
            (MarkerRole.Replay, ReplayPhase.MissionInProgress) => RecoveryAction.Resume,
            // Loaded a save from the replay after returning, await end screen
            (MarkerRole.Replay, ReplayPhase.MissionCompleted) => RecoveryAction.Resume,
            (MarkerRole.Replay, ReplayPhase.ItemsCopying) => RecoveryAction.Resume,
            // Player left the replay in progress then loaded back in
            (MarkerRole.Replay, ReplayPhase.Abandoned) => RecoveryAction.Resume,
            // Player completed a replay, then loaded a save from inside the replay
            (MarkerRole.Replay, ReplayPhase.Completed) => RecoveryAction.Stale,

            // This pair should never happen
            (MarkerRole.Ending, ReplayPhase.MissionSelected) => RecoveryAction.Unexpected,
            // Client failed to record the end snapshot, read the save and snapshot
            (MarkerRole.Ending, ReplayPhase.MissionInProgress) => RecoveryAction.LoadReturnPoint,
            // Client or game died before loading the return point
            (MarkerRole.Ending, ReplayPhase.MissionCompleted) => RecoveryAction.LoadReturnPoint,
            // A save was made at the end of a mission but was not completed? Attempt to load the return point
            (MarkerRole.Ending, ReplayPhase.ItemsCopying) => RecoveryAction.LoadReturnPoint,
            (MarkerRole.Ending, ReplayPhase.Abandoned) => RecoveryAction.LoadReturnPoint,
            // Player completed a replay, then loaded a save at the end of a replay
            (MarkerRole.Ending, ReplayPhase.Completed) => RecoveryAction.Stale,

            // These pairs should never happen
            (MarkerRole.Finished, ReplayPhase.MissionSelected) => RecoveryAction.Unexpected,
            (MarkerRole.Finished, ReplayPhase.MissionInProgress) => RecoveryAction.Unexpected,
            (MarkerRole.Finished, ReplayPhase.MissionCompleted) => RecoveryAction.Unexpected,
            (MarkerRole.Finished, ReplayPhase.Abandoned) => RecoveryAction.Unexpected,
            // Client died before writing completed
            (MarkerRole.Finished, ReplayPhase.ItemsCopying) => RecoveryAction.MarkCompleted,
            // Replay was finished, no action needed
            (MarkerRole.Finished, ReplayPhase.Completed) => RecoveryAction.Nothing,
            _ => RecoveryAction.Unexpected,
        };
    }
}
