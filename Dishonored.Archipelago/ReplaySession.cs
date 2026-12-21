using Dishonored.Modding;
using Dishonored.Modding.Bridge;

namespace Dishonored.Archipelago;

/// <summary>
/// The game failed to reload the return save after a failed mission start.
/// Catch it only to show the player its message, then stop; the record is left for recovery.
/// </summary>
public sealed class ReplayStrandedException(string message, Exception inner) : Exception(message, inner);

public class ReplaySession(IReplayGame game, ReplayJournal journal, GrantedPositions positions)
{
    private const int ReturnSaveSlot = 99;

    public async Task<bool> StartReplayAsync(Mission mission)
    {
        (bool markerRead, Guid? currentMarker) = await TryReadKnownMarkerAsync(mission);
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

        return false; // TODO
    }

    // Async methods cannot have out parameters, so the marker comes back in a tuple. Null is a valid marker (a save with
    // no items), so it cannot double as "failed".
    private async Task<(bool Ok, Guid? Marker)> TryReadKnownMarkerAsync(Mission mission)
    {
        Guid? currentMarker;
        try
        {
            currentMarker = await game.ReadMarkerAsync();
        }
        catch (BridgeException ex)
        {
            LogCouldNotStart(Log.Warning, mission, ex.Message);
            return (false, null);
        }
        if (!positions.Knows(currentMarker))
        {
            LogCouldNotStart(
                Log.Warning,
                mission,
                $"Save marker {Log.Short(currentMarker)} is not recognized. (Is this from a different seed?)"
            );
            return (false, null);
        }
        return (true, currentMarker);
    }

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
            positions.CopyBranch(replayRecord.ReturnMarker, replayRecord.ReplayMarkers.Last());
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
            await game.UpdateMarkerGuidAsync(replayRecord.ReturnMarker, replayRecord.ReplayMarkers.Last());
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

    private static void LogCouldNotStart(Action<string> logger, Mission mission, string reason)
    {
        logger($"Replay Session: Could not start replay of {mission}; {reason}");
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
}
