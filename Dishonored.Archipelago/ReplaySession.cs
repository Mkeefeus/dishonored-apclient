using Dishonored.Modding;
using Dishonored.Modding.Bridge;

namespace Dishonored.Archipelago;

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

        ReplayRecord replayRecord = NewReplayRecord(mission);
        if (!TryAddReplayRecord(replayRecord))
        {
            return false;
        }
        if (!TryCopyHistoryToReturn(currentMarker, replayRecord))
        {
            return false;
        }
        if (!await TrySetReturnMarkerAsync(currentMarker, replayRecord))
        {
            return false;
        }
        if (!await TryCreateReturnSaveAsync(replayRecord))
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

    // Step 1.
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

    // Step 2a.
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

    // Step 2b.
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

    // Step 2c. The first step whose failure leaves something to clean up.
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
}
