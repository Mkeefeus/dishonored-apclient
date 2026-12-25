using Dishonored.Modding;
using Dishonored.Modding.Bridge;

namespace Dishonored.Archipelago;

/// <summary>
/// The game failed to reload the return save after a failed mission start.
/// Catch it only to show the player its message, then stop; the record is left for recovery.
/// </summary>
public sealed class ReplayStrandedException(string message, Exception inner) : Exception(message, inner);

public class ReplaySession(
    IReplayGame game,
    IReplayJournal journal,
    GrantedPositions positions,
    TimeProvider timeProvider
)
{
    private const int ReturnSaveSlot = 99;

    private const int NumTriesReadPlayerSnapshot = 5;

    private static readonly TimeSpan SnapshotReadRetryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Starts a replay of <paramref name="mission"/> from the bed: makes a return save in slot 99, moves the game to a new
    /// Replay marker, loads the mission and records the player's starting snapshot. Call it only while the player is at
    /// the bed in the hub.
    /// </summary>
    /// <param name="mission">The mission to replay.</param>
    /// <returns>
    /// True when the player is in the mission on the Replay marker. The starting snapshot is recorded if it could be read
    /// and written; if not, a warning is logged and the replay goes on without it. False when the player is still at the
    /// bed, or back at it after a failed mission start; the reason is logged and the player can try again.
    /// </returns>
    /// <exception cref="ReplayStrandedException">
    /// The mission did not start and the return save could not be loaded either, so where the player is cannot be known.
    /// Show the player the exception's message and stop; the record is left for recovery.
    /// </exception>
    public async Task<bool> StartReplayAsync(Mission mission)
    {
        (bool markerRead, Guid? currentMarker) = await TryReadKnownMarkerAsync(mission, LogCouldNotStart);
        if (!markerRead)
        {
            return false;
        }

        ReplayRecord missionSelectedRecord = NewReplayRecord(mission);
        if (!TryAddReplayRecord(missionSelectedRecord))
        {
            return false;
        }
        if (!TryCopyHistoryToReturn(currentMarker, missionSelectedRecord))
        {
            return false;
        }
        if (!await TrySetReturnMarkerAsync(currentMarker, missionSelectedRecord))
        {
            return false;
        }
        if (!await TryCreateReturnSaveAsync(missionSelectedRecord))
        {
            return false;
        }

        Guid replayMarker = Guid.NewGuid();
        ReplayRecord missionInProgressRecord = missionSelectedRecord with
        {
            CurrentPhase = ReplayPhase.MissionInProgress,
            ReplayMarkers = [replayMarker],
        };
        if (!TryMarkMissionInProgress(missionInProgressRecord))
        {
            return false;
        }
        if (!TryCopyHistoryToReplay(missionInProgressRecord))
        {
            return false;
        }
        if (!await TrySetReplayMarkerAsync(missionInProgressRecord))
        {
            return false;
        }
        if (!await TryStartMissionAsync(missionInProgressRecord))
        {
            return false;
        }
        await RecordStartingSnapshotAsync(missionInProgressRecord);

        return true;
    }

    /// <summary>
    /// Records the end of a replay: moves the game to a new Ending marker, then writes the player's ending snapshot and
    /// marks the mission completed. Call it once the mission's end screen has closed, while the player is still in the
    /// mission. It does not load the return save.
    /// </summary>
    /// <remarks>
    /// Safe to call again after a failure: steps that an earlier call finished are not repeated. Ending the mission again
    /// from an earlier save replaces the recorded ending, unless the replay is already completed.
    /// </remarks>
    /// <param name="mission">The mission being replayed. Used only in log messages.</param>
    /// <returns>
    /// True when the ending snapshot is recorded, so the return save can be loaded. False when it is not, or when the
    /// loaded save has no replay to end; the reason is logged. Do not load the return save after false: the items from
    /// the replay would be lost.
    /// </returns>
    public async Task<bool> EndReplayAsync(Mission mission)
    {
        (bool markerRead, Guid? currentMarkerNullable) = await TryReadKnownMarkerAsync(mission, LogCouldNotEnd);
        if (!markerRead)
        {
            return false;
        }
        if (currentMarkerNullable is not Guid currentMarker)
        {
            LogCouldNotEnd(Log.Warning, mission, "The loaded save has no marker, no replay to end.");
            return false;
        }
        ReplayMarkerMatch? replayMarkerMatchNullable = journal.GetRecordFromMarker(currentMarker);
        if (replayMarkerMatchNullable is not ReplayMarkerMatch(ReplayRecord currentRecord, MarkerRole currentRole))
        {
            LogCouldNotEnd(
                Log.Warning,
                mission,
                $"Save marker {Log.Short(currentMarkerNullable)} does not belong to any replay"
            );
            return false;
        }
        RecoveryAction recoveryAction = ReplayRecovery.DetermineRecoveryAction(replayMarkerMatchNullable);
        if (recoveryAction is not (RecoveryAction.Resume or RecoveryAction.LoadReturnPoint))
        {
            LogCouldNotEnd(
                Log.Warning,
                mission,
                $"Nothing to end here (action: {recoveryAction}, marker role: {currentRole}, phase: {currentRecord.CurrentPhase})"
            );
            return false;
        }
        ReplayRecord latestRecord = currentRecord;
        if (recoveryAction is RecoveryAction.Resume)
        {
            Guid endingMarker = Guid.NewGuid();
            latestRecord = currentRecord with
            {
                EndingMarker = endingMarker,
                CurrentPhase = ReplayPhase.MissionInProgress,
                EndingSnapshot = null,
            };
            if (!TryRecordEndingMarker(latestRecord))
            {
                return false;
            }
            if (!TryCopyHistoryToEnding(latestRecord, currentMarker))
            {
                return false;
            }
            if (!await TrySetEndingMarkerAsync(latestRecord, currentMarker))
            {
                return false;
            }
        }
        if (latestRecord.EndingSnapshot is null)
        {
            if (!await TryMarkMissionCompletedAsync(latestRecord))
            {
                return false;
            }
        }
        return true;
    }

    // Async methods cannot have out parameters, so the marker comes back in a tuple. Null is a valid marker (a save with
    // no items), so it cannot double as "failed".
    private async Task<(bool Ok, Guid? Marker)> TryReadKnownMarkerAsync(
        Mission mission,
        Action<Action<string>, Mission, string> logMethod
    )
    {
        Guid? currentMarker;
        try
        {
            currentMarker = await game.ReadMarkerAsync();
        }
        catch (BridgeException ex)
        {
            logMethod(Log.Warning, mission, ex.Message);
            return (false, null);
        }
        if (!positions.Knows(currentMarker))
        {
            logMethod(
                Log.Warning,
                mission,
                $"Save marker {Log.Short(currentMarker)} is not recognized. (Is this from a different seed?)"
            );
            return (false, null);
        }
        return (true, currentMarker);
    }

    // Start Methods
    private static ReplayRecord NewReplayRecord(Mission mission) =>
        new()
        {
            Id = Guid.NewGuid(),
            Mission = mission,
            CurrentPhase = ReplayPhase.MissionSelected,
            ReturnMarker = Guid.NewGuid(),
            ReturnSlot = ReturnSaveSlot,
        };

    private bool TryAddReplayRecord(ReplayRecord replayRecord)
    {
        try
        {
            journal.AddReplayRecord(replayRecord);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            LogCouldNotStart(Log.Warning, replayRecord.Mission, $"Unable to write replay record to disk: {ex.Message}");
            return false;
        }
    }

    private bool TryCopyHistoryToReturn(Guid? currentMarker, ReplayRecord replayRecord)
    {
        try
        {
            positions.CopyBranch(currentMarker, replayRecord.ReturnMarker);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            LogCouldNotStart(Log.Warning, replayRecord.Mission, $"Unable to write item history to disk: {ex.Message}");
            return false;
        }
    }

    private async Task<bool> TrySetReturnMarkerAsync(Guid? currentMarker, ReplayRecord replayRecord)
    {
        try
        {
            await game.UpdateMarkerGuidAsync(currentMarker, replayRecord.ReturnMarker);
            return true;
        }
        catch (BridgeException ex)
        {
            LogCouldNotStart(Log.Warning, replayRecord.Mission, $"Unable to update save marker GUID: {ex.Message}");
            return false;
        }
    }

    private async Task<bool> TryCreateReturnSaveAsync(ReplayRecord replayRecord)
    {
        try
        {
            await game.CreateReturnSaveAsync(replayRecord.ReturnMarker, replayRecord.ReturnSlot);
            return true;
        }
        catch (Exception ex) when (ex is BridgeException or ReturnSaveException)
        {
            LogCouldNotStart(Log.Warning, replayRecord.Mission, $"Unable to create return save: {ex.Message}");
            MarkReplayAsAbandoned(replayRecord);
            return false;
        }
    }

    private bool TryMarkMissionInProgress(ReplayRecord replayRecord)
    {
        try
        {
            journal.UpdateReplayRecord(replayRecord);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            LogCouldNotStart(Log.Warning, replayRecord.Mission, $"Unable to write replay record to disk: {ex.Message}");
            MarkReplayAsAbandoned(replayRecord);
            return false;
        }
    }

    private bool TryCopyHistoryToReplay(ReplayRecord replayRecord)
    {
        try
        {
            _ = positions.CopyBranch(
                replayRecord.ReturnMarker,
                replayRecord.ReplayMarkers[replayRecord.ReplayMarkers.Count - 1]
            );
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            LogCouldNotStart(Log.Warning, replayRecord.Mission, $"Unable to write item history to disk: {ex.Message}");
            MarkReplayAsAbandoned(replayRecord);
            return false;
        }
    }

    private async Task<bool> TrySetReplayMarkerAsync(ReplayRecord replayRecord)
    {
        try
        {
            await game.UpdateMarkerGuidAsync(
                replayRecord.ReturnMarker,
                replayRecord.ReplayMarkers[replayRecord.ReplayMarkers.Count - 1]
            );
            return true;
        }
        catch (BridgeException ex)
        {
            LogCouldNotStart(Log.Warning, replayRecord.Mission, $"Unable to update save marker GUID: {ex.Message}");
            MarkReplayAsAbandoned(replayRecord);
            return false;
        }
    }

    private async Task<bool> TryStartMissionAsync(ReplayRecord replayRecord)
    {
        try
        {
            await game.StartMissionAsync(replayRecord.Mission);
            return true;
        }
        catch (BridgeException ex)
        {
            LogCouldNotStart(Log.Warning, replayRecord.Mission, $"Failed to start mission: {ex.Message}");
            await LoadReturnSaveAsync(replayRecord);
            MarkReplayAsAbandoned(replayRecord);
            return false;
        }
    }

    private async Task RecordStartingSnapshotAsync(ReplayRecord replayRecord)
    {
        PlayerSnapshot? readSnapshotNullable = await GetPlayerSnapshotAsync();
        if (readSnapshotNullable is not PlayerSnapshot playerSnapshot)
        {
            return;
        }
        ReplayRecord missionInProgressWithSnapshotRecord = replayRecord with { StartingSnapshot = playerSnapshot };
        try
        {
            journal.UpdateReplayRecord(missionInProgressWithSnapshotRecord);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Log.Warning($"Replay Session: Unable to write replay record to disk: {ex.Message}");
        }
    }

    // End Methods
    private bool TryRecordEndingMarker(ReplayRecord replayRecord)
    {
        try
        {
            journal.UpdateReplayRecord(replayRecord);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            LogCouldNotEnd(Log.Warning, replayRecord.Mission, $"Unable to write replay record to disk: {ex.Message}");
            return false;
        }
    }

    private bool TryCopyHistoryToEnding(ReplayRecord replayRecord, Guid currentMarker)
    {
        try
        {
            _ = positions.CopyBranch(currentMarker, replayRecord.EndingMarker);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            LogCouldNotEnd(Log.Warning, replayRecord.Mission, $"Unable to write item history to disk: {ex.Message}");
            return false;
        }
    }

    private async Task<bool> TrySetEndingMarkerAsync(ReplayRecord replayRecord, Guid currentMarker)
    {
        try
        {
            await game.UpdateMarkerGuidAsync(currentMarker, replayRecord.EndingMarker!.Value);
            return true;
        }
        catch (BridgeException ex)
        {
            LogCouldNotEnd(Log.Warning, replayRecord.Mission, $"Unable to update save marker GUID: {ex.Message}");
            return false;
        }
    }

    private async Task<bool> TryMarkMissionCompletedAsync(ReplayRecord replayRecord)
    {
        PlayerSnapshot? playerSnapshotNullable = await GetPlayerSnapshotAsync();
        if (playerSnapshotNullable is not PlayerSnapshot playerSnapshot)
        {
            return false;
        }
        ReplayRecord missionCompleteRecord = replayRecord with
        {
            EndingSnapshot = playerSnapshot,
            CurrentPhase = ReplayPhase.MissionCompleted,
        };
        try
        {
            journal.UpdateReplayRecord(missionCompleteRecord);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            LogCouldNotEnd(Log.Warning, replayRecord.Mission, $"Unable to write replay record to disk: {ex.Message}");
            return false;
        }
    }

    // Helpers
    private static void LogCouldNotStart(Action<string> logger, Mission mission, string reason)
    {
        logger($"Replay Session: Could not start replay of {mission}; {reason}");
    }

    private static void LogCouldNotEnd(Action<string> logger, Mission mission, string reason)
    {
        logger($"Replay Session: Could not end replay of {mission}; {reason}");
    }

    private void MarkReplayAsAbandoned(ReplayRecord replayRecord)
    {
        ReplayRecord abandonedRecord = replayRecord with { CurrentPhase = ReplayPhase.Abandoned };
        try
        {
            journal.UpdateReplayRecord(abandonedRecord);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Log.Warning(
                $"Unable to write replay record to disk during abandonment; Mission: {replayRecord.Mission}; ID: {Log.Short(replayRecord.Id)}; Error: {ex.Message}; Record will be marked abandoned later"
            );
        }
    }

    private async Task LoadReturnSaveAsync(ReplayRecord replayRecord)
    {
        try
        {
            await game.LoadReturnSaveAsync(replayRecord.ReturnMarker, replayRecord.ReturnSlot);
        }
        catch (Exception ex) when (ex is ReturnLoadException or BridgeException)
        {
            throw new ReplayStrandedException(
                "Failed to return to the Hound Pits after a failed replay start. Please relaunch the game from the client, and load the latest save",
                ex
            );
        }
    }

    private async Task<PlayerSnapshot?> GetPlayerSnapshotAsync()
    {
        PlayerSnapshot? readSnapshot = null;
        for (int attempt = 1; attempt <= NumTriesReadPlayerSnapshot; attempt++)
        {
            try
            {
                readSnapshot = await game.ReadPlayerSnapshotAsync();
                break;
            }
            catch (BridgeException ex)
            {
                if (attempt == NumTriesReadPlayerSnapshot)
                {
                    Log.Warning($"Replay Session: Unable to read player snapshot: {ex.Message}.");
                    break;
                }
                Log.Warning(
                    $"Replay Session: Unable to read player snapshot: {ex.Message}. Will retry {NumTriesReadPlayerSnapshot - attempt} more time{(NumTriesReadPlayerSnapshot - attempt == 1 ? "" : "s")}"
                );
                await Task.Delay(SnapshotReadRetryDelay, timeProvider);
            }
        }
        if (readSnapshot is null)
        {
            Log.Warning($"Replay Session: Failed to read player snapshot after {NumTriesReadPlayerSnapshot} attempts");
            return null;
        }
        return readSnapshot;
    }
}
